// btmod trees (see btmod/trees.h and docs/runtime-trees.md).
//
// Device thread (d3d_queue's worker, or the game thread without it), in the
// draw filter: a fixed-function draw whose stage-0 texture is a classic tree
// texture, set up the way game1127 draws trees (lit, XYZ|NORMAL[|DIFFUSE]|TEX1/2,
// texture times diffuse, alpha tested), is drawn with the tree shaders and the
// state put back. Everything is read from the device right there, so it is the
// state the draw really has. Game thread: /treefx and the settings file.
#include "btmod/trees.h"

#include "btmod/chat.h"
#include "btmod/d3d_queue.h"
#include "btmod/tree_textures.generated.h"
#include "btmod/weather.h"
#include "trees_shader.h"

#include <windows.h>

#include <d3d9.h>
#include <d3dcompiler.h>

#include <algorithm>
#include <atomic>
#include <cctype>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <sstream>
#include <string>
#include <type_traits>

namespace btmod::trees
{
namespace
{
constexpr wchar_t kSettingsFile[] = L"btmod-trees.txt";
constexpr wchar_t kShaderOverride[] = L"btmod-trees.hlsl";
constexpr unsigned kVsCount = 41;
constexpr unsigned kPsCount = 14;

struct Settings
{
    bool enabled{true};
    float wind{1.0f};          // sway of whole trees
    float branches{1.0f};      // branch bob
    float flutter{1.0f};       // leaf flutter
    float storm{1.0f};         // how much a storm adds
    float translucency{1.1f};  // sunlight through leaves
    float shading{1.0f};       // crown lighting (0 = the artwork's flat normals)
    float variety{1.0f};       // colour variety between trees
    // Soft (blended) edges on classic tree leaves, off: blended, the edge texels
    // showed the sky and the leaf texture's black through every leaf and trunk
    // as pale or dark outlines. Key "soft-edges"; the old "smooth" line (every
    // file saved before had "smooth on") is ignored.
    bool smooth{false};
    float snow{1.0f};          // snow settling on the crowns in snowfall
    // Grass sway, off: players found moving grass distracting. Key "grass-sway"; the
    // old "grass" line (every file saved before had "grass 1") is ignored.
    float grass{0.0f};
    int debug{};               // 1 normals, 2 shade, 3 per-tree colour, 4 lighting
};

LogFunction g_log{};
// Written on the game thread, read on the device thread: two copies and an index.
Settings g_settings_copies[2]{};
std::atomic<int> g_settings_index{0};
Settings g_settings;  // game thread's own
std::filesystem::file_time_type g_settings_time{};
std::atomic<bool> g_reload{};
std::atomic<bool> g_disabled{};  // the device can't be read (a pure device)

void LogLine(const std::wstring& text)
{
    if (g_log != nullptr) g_log((L"[trees] " + text).c_str());
}

std::filesystem::path GameFolder()
{
    wchar_t path[MAX_PATH]{};
    if (GetModuleFileNameW(GetModuleHandleW(L"game1127.dll"), path, MAX_PATH) == 0) return {};
    return std::filesystem::path(path).parent_path();
}

void Publish()
{
    const int next = 1 - g_settings_index.load(std::memory_order_relaxed);
    g_settings_copies[next] = g_settings;
    g_settings_index.store(next, std::memory_order_release);
}

bool ParseBool(const std::string& word, bool* value)
{
    if (word == "on" || word == "1" || word == "true" || word == "yes") *value = true;
    else if (word == "off" || word == "0" || word == "false" || word == "no") *value = false;
    else return false;
    return true;
}

bool ApplySetting(Settings& s, const std::string& key, const std::string& value)
{
    const auto number = [&value](float* out, float low, float high) {
        char* end{};
        const float v = std::strtof(value.c_str(), &end);
        if (end == value.c_str()) return false;
        *out = std::clamp(v, low, high);
        return true;
    };
    if (key == "enabled") return ParseBool(value, &s.enabled);
    if (key == "wind") return number(&s.wind, 0.0f, 4.0f);
    if (key == "branches") return number(&s.branches, 0.0f, 4.0f);
    if (key == "flutter") return number(&s.flutter, 0.0f, 4.0f);
    if (key == "storm") return number(&s.storm, 0.0f, 4.0f);
    if (key == "translucency") return number(&s.translucency, 0.0f, 3.0f);
    if (key == "shading") return number(&s.shading, 0.0f, 1.0f);
    if (key == "variety") return number(&s.variety, 0.0f, 3.0f);
    if (key == "soft-edges") return ParseBool(value, &s.smooth);
    if (key == "smooth") return true;  // the old key: ignored, so saved files don't turn it back on
    if (key == "snow") return number(&s.snow, 0.0f, 2.0f);
    if (key == "grass-sway") return number(&s.grass, 0.0f, 3.0f);
    if (key == "grass") return true;  // the old key: ignored, so saved files don't turn it back on
    if (key == "debug") { s.debug = std::clamp(std::atoi(value.c_str()), 0, 4); return true; }
    return false;
}

void LoadSettings()
{
    const std::filesystem::path path = GameFolder() / kSettingsFile;
    std::error_code error;
    const auto time = std::filesystem::last_write_time(path, error);
    if (error || time == g_settings_time) return;
    g_settings_time = time;
    std::ifstream file(path);
    Settings s;
    std::string line;
    while (std::getline(file, line))
    {
        if (line.empty() || line[0] == '#') continue;
        std::istringstream words(line);
        std::string key, value;
        if (words >> key >> value) ApplySetting(s, key, value);
    }
    g_settings = s;
    Publish();
}

void SaveSettings()
{
    const std::filesystem::path path = GameFolder() / kSettingsFile;
    std::ofstream file(path, std::ios::trunc);
    if (!file) return;
    const Settings& s = g_settings;
    file << "# btmod trees. /treefx in game changes these.\n"
         << "enabled " << (s.enabled ? "on" : "off") << "\n"
         << "wind " << s.wind << "\n"
         << "branches " << s.branches << "\n"
         << "flutter " << s.flutter << "\n"
         << "storm " << s.storm << "\n"
         << "translucency " << s.translucency << "\n"
         << "shading " << s.shading << "\n"
         << "variety " << s.variety << "\n"
         << "soft-edges " << (s.smooth ? "on" : "off") << "\n"
         << "snow " << s.snow << "\n"
         << "grass-sway " << s.grass << "\n";
    file.close();
    std::error_code error;
    g_settings_time = std::filesystem::last_write_time(path, error);
}

// ---- device thread ---------------------------------------------------------

int TreeKind(std::uint64_t hash)
{
    const auto* const begin = std::begin(kTreeTextures);
    const auto* const end = std::end(kTreeTextures);
    const auto* const it = std::lower_bound(begin, end, hash, [](const TreeTexture& t, std::uint64_t h) { return t.hash < h; });
    return it != end && it->hash == hash ? it->kind : 0;
}

// The same fingerprint as tree_assets.py: FNV-1a over the rows of the first
// mip no wider than 8 texels (or the last mip).
std::uint64_t TextureFingerprint(IDirect3DTexture9* t)
{
    D3DSURFACE_DESC desc{};
    if (FAILED(t->GetLevelDesc(0, &desc)) || desc.Pool != D3DPOOL_MANAGED) return 0;
    const unsigned block = desc.Format == D3DFMT_DXT1 ? 8 : desc.Format == D3DFMT_DXT3 || desc.Format == D3DFMT_DXT5 ? 16 : 0;
    const bool rgba = desc.Format == D3DFMT_A8R8G8B8 || desc.Format == D3DFMT_X8R8G8B8;
    if (block == 0 && !rgba) return 0;
    const DWORD levels = t->GetLevelCount();
    for (DWORD l = 0; l < levels; ++l)
    {
        D3DSURFACE_DESC ld{};
        t->GetLevelDesc(l, &ld);
        if (ld.Width > 8 && l + 1 < levels) continue;
        D3DLOCKED_RECT r{};
        if (FAILED(t->LockRect(l, &r, nullptr, D3DLOCK_READONLY))) return 0;
        const unsigned rows = block != 0 ? std::max(1u, (ld.Height + 3) / 4) : ld.Height;
        const unsigned row_bytes = block != 0 ? std::max(1u, (ld.Width + 3) / 4) * block : ld.Width * 4;
        std::uint64_t h = 14695981039346656037ULL;
        for (unsigned y = 0; y < rows; ++y)
        {
            const auto* p = static_cast<const BYTE*>(r.pBits) + y * r.Pitch;
            for (unsigned i = 0; i < row_bytes; ++i)
            {
                h ^= p[i];
                h *= 1099511628211ULL;
            }
        }
        t->UnlockRect(l);
        return h;
    }
    return 0;
}

bool Inverse(const D3DMATRIX& m, D3DMATRIX& out)
{
    const float* a = &m._11;
    float inv[16];
    inv[0] = a[5] * a[10] * a[15] - a[5] * a[11] * a[14] - a[9] * a[6] * a[15] + a[9] * a[7] * a[14] + a[13] * a[6] * a[11] - a[13] * a[7] * a[10];
    inv[4] = -a[4] * a[10] * a[15] + a[4] * a[11] * a[14] + a[8] * a[6] * a[15] - a[8] * a[7] * a[14] - a[12] * a[6] * a[11] + a[12] * a[7] * a[10];
    inv[8] = a[4] * a[9] * a[15] - a[4] * a[11] * a[13] - a[8] * a[5] * a[15] + a[8] * a[7] * a[13] + a[12] * a[5] * a[11] - a[12] * a[7] * a[9];
    inv[12] = -a[4] * a[9] * a[14] + a[4] * a[10] * a[13] + a[8] * a[5] * a[14] - a[8] * a[6] * a[13] - a[12] * a[5] * a[10] + a[12] * a[6] * a[9];
    inv[1] = -a[1] * a[10] * a[15] + a[1] * a[11] * a[14] + a[9] * a[2] * a[15] - a[9] * a[3] * a[14] - a[13] * a[2] * a[11] + a[13] * a[3] * a[10];
    inv[5] = a[0] * a[10] * a[15] - a[0] * a[11] * a[14] - a[8] * a[2] * a[15] + a[8] * a[3] * a[14] + a[12] * a[2] * a[11] - a[12] * a[3] * a[10];
    inv[9] = -a[0] * a[9] * a[15] + a[0] * a[11] * a[13] + a[8] * a[1] * a[15] - a[8] * a[3] * a[13] - a[12] * a[1] * a[11] + a[12] * a[3] * a[9];
    inv[13] = a[0] * a[9] * a[14] - a[0] * a[10] * a[13] - a[8] * a[1] * a[14] + a[8] * a[2] * a[13] + a[12] * a[1] * a[10] - a[12] * a[2] * a[9];
    inv[2] = a[1] * a[6] * a[15] - a[1] * a[7] * a[14] - a[5] * a[2] * a[15] + a[5] * a[3] * a[14] + a[13] * a[2] * a[7] - a[13] * a[3] * a[6];
    inv[6] = -a[0] * a[6] * a[15] + a[0] * a[7] * a[14] + a[4] * a[2] * a[15] - a[4] * a[3] * a[14] - a[12] * a[2] * a[7] + a[12] * a[3] * a[6];
    inv[10] = a[0] * a[5] * a[15] - a[0] * a[7] * a[13] - a[4] * a[1] * a[15] + a[4] * a[3] * a[13] + a[12] * a[1] * a[7] - a[12] * a[3] * a[5];
    inv[14] = -a[0] * a[5] * a[14] + a[0] * a[6] * a[13] + a[4] * a[1] * a[14] - a[4] * a[2] * a[13] - a[12] * a[1] * a[6] + a[12] * a[2] * a[5];
    inv[3] = -a[1] * a[6] * a[11] + a[1] * a[7] * a[10] + a[5] * a[2] * a[11] - a[5] * a[3] * a[10] - a[9] * a[2] * a[7] + a[9] * a[3] * a[6];
    inv[7] = a[0] * a[6] * a[11] - a[0] * a[7] * a[10] - a[4] * a[2] * a[11] + a[4] * a[3] * a[10] + a[8] * a[2] * a[7] - a[8] * a[3] * a[6];
    inv[11] = -a[0] * a[5] * a[11] + a[0] * a[7] * a[9] + a[4] * a[1] * a[11] - a[4] * a[3] * a[9] - a[8] * a[1] * a[7] + a[8] * a[3] * a[5];
    inv[15] = a[0] * a[5] * a[10] - a[0] * a[6] * a[9] - a[4] * a[1] * a[10] + a[4] * a[2] * a[9] + a[8] * a[1] * a[6] - a[8] * a[2] * a[5];
    const float det = a[0] * inv[0] + a[1] * inv[4] + a[2] * inv[8] + a[3] * inv[12];
    if (std::fabs(det) < 1e-20f) return false;
    float* o = &out._11;
    for (int i = 0; i < 16; ++i) o[i] = inv[i] / det;
    return true;
}

D3DMATRIX Multiply(const D3DMATRIX& a, const D3DMATRIX& b)
{
    D3DMATRIX r{};
    for (int i = 0; i < 4; ++i)
        for (int j = 0; j < 4; ++j)
        {
            float v = 0;
            for (int k = 0; k < 4; ++k) v += a.m[i][k] * b.m[k][j];
            r.m[i][j] = v;
        }
    return r;
}

float AsFloat(DWORD v)
{
    float f;
    std::memcpy(&f, &v, 4);
    return f;
}

void Colour(float* out, DWORD c)
{
    out[0] = ((c >> 16) & 255) / 255.0f;
    out[1] = ((c >> 8) & 255) / 255.0f;
    out[2] = (c & 255) / 255.0f;
}

template <class T>
void Drop(T*& p)
{
    if (p != nullptr) p->Release();
    p = nullptr;
}

struct Stats
{
    std::atomic<std::uint32_t> drawn{}, skipped{}, unbounded{}, checks{}, leaves{}, leaf_fallback{}, offscreen_leaves{}, depth_only_leaves{}, parts{}, grass{};
    std::atomic<std::uint32_t> reasons[8]{};  // layout, stage 0, stage 1, unlit, blend, alpha test, clip plane, other
};
Stats g_stats;
// Debug copy of the last bark draw's c39 (ambient), c31 (light 0), c32 (colour 0).
float g_last_bark[12]{};
// /treefx probe: the next alpha-tested draws are logged once per texture (device thread).
std::atomic<int> g_probe{};

// All of this belongs to the device thread.
struct Renderer
{
    IDirect3DDevice9* device{};
    IDirect3DVertexShader9* vs[4]{};  // [vertex colour + 2 * second uv set]
    IDirect3DPixelShader9* ps{};
    IDirect3DVertexShader9* bark_vs[4]{};  // fixed-function vertex stage + wind [colour + 2 * second uv]
    IDirect3DVertexShader9* grass_vs{};    // the same for the grass batches (vertex colour, one uv)
    bool tried{};
    std::uint32_t frame{};
    LARGE_INTEGER start{}, frequency{};

    // Every textured fixed-function draw asks: room for the zone's whole set.
    static constexpr unsigned kSets = 8192;
    static constexpr int kWays = 4;
    struct TextureEntry
    {
        IDirect3DBaseTexture9* texture;
        UINT width, height;
        D3DFORMAT format;
        DWORD levels;
        int kind;
        std::uint32_t checked;
        std::uint32_t seen;  // last verified against the device
    };
    TextureEntry textures[kSets][kWays]{};
    struct BoundsEntry
    {
        const void* key;
        UINT offset, count, stride;
        float mn[3], mx[3];
        bool flat, ok;
        std::uint32_t checked;
    };
    BoundsEntry bounds[kSets][2]{};

    static unsigned SetOf(const void* p, UINT extra = 0)
    {
        auto v = reinterpret_cast<std::uintptr_t>(p);
        v ^= v >> 11;
        v ^= extra * 2654435761u;
        return static_cast<unsigned>((v >> 4) ^ (v >> 15)) % kSets;
    }

    void Forget()
    {
        std::memset(textures, 0, sizeof(textures));
        std::memset(bounds, 0, sizeof(bounds));
    }

    void Free()
    {
        for (auto*& v : vs) Drop(v);
        Drop(ps);
        for (auto*& b : bark_vs) Drop(b);
        Drop(grass_vs);
        // IsLeafShader keeps shader objects in its classification cache. The
        // cache must own those references; otherwise a destroyed shader can
        // leave a dangling address which Direct3D later reuses for a different
        // shader, changing the classification of only some draws.
        for (auto& e : shaders_) Drop(e.shader);
        std::memset(shaders_, 0, sizeof(shaders_));
    }

    template <class Shader>
    Shader* Compile(const std::string& source, const D3D_SHADER_MACRO* macros, const char* profile)
    {
        static const HMODULE compiler = LoadLibraryW(L"d3dcompiler_47.dll");
        static const auto compile = compiler != nullptr ? reinterpret_cast<pD3DCompile>(GetProcAddress(compiler, "D3DCompile")) : nullptr;
        if (compile == nullptr) return nullptr;
        // The default optimisation level: level 3 took ~7 s per tree shader on
        // the device thread (the game stalls, the server calls it link dead),
        // the default ~0.1 s, and the driver optimises the code again anyway.
        ID3DBlob* code{};
        ID3DBlob* errors{};
        Shader* shader{};
        HRESULT hr = compile(source.data(), source.size(), "btmod-trees.hlsl", macros, nullptr, "main", profile, 0, 0, &code, &errors);
        if (SUCCEEDED(hr))
        {
            const auto* words = static_cast<const DWORD*>(code->GetBufferPointer());
            if constexpr (std::is_same_v<Shader, IDirect3DVertexShader9>) hr = device->CreateVertexShader(words, &shader);
            else hr = device->CreatePixelShader(words, &shader);
            if (FAILED(hr)) shader = nullptr;
        }
        if (shader == nullptr)
        {
            std::string message = std::string("shader ") + profile + " unavailable";
            if (errors != nullptr) message += std::string(": ") + static_cast<const char*>(errors->GetBufferPointer());
            LogLine(std::wstring(message.begin(), message.end()));
        }
        Drop(code);
        Drop(errors);
        return shader;
    }

    bool Build()
    {
        std::string source = kTreeShader;
        std::ifstream file(GameFolder() / kShaderOverride, std::ios::binary);
        if (file)
        {
            source.assign(std::istreambuf_iterator<char>(file), {});
            LogLine(L"using btmod-trees.hlsl from the game folder");
        }
        IDirect3DVertexShader9* v[4]{};
        for (int i = 0; i < 4; ++i)
        {
            const D3D_SHADER_MACRO macros[] = {{"TREE_VS", "1"}, {(i & 1) != 0 ? "VERTEX_COLOUR" : "PLAIN_VERTEX", "1"},
                {(i & 2) != 0 ? "SECOND_UV" : "ONE_UV", "1"}, {nullptr, nullptr}};
            v[i] = Compile<IDirect3DVertexShader9>(source, macros, "vs_3_0");
        }
        const D3D_SHADER_MACRO pmacros[] = {{"TREE_PS", "1"}, {nullptr, nullptr}};
        IDirect3DPixelShader9* p = Compile<IDirect3DPixelShader9>(source, pmacros, "ps_3_0");
        if (v[0] == nullptr || v[1] == nullptr || v[2] == nullptr || v[3] == nullptr || p == nullptr)
        {
            for (auto*& x : v) Drop(x);
            Drop(p);
            return false;
        }
        Free();
        for (int i = 0; i < 4; ++i) vs[i] = v[i];
        ps = p;
        for (int i = 0; i < 4; ++i)
        {
            const D3D_SHADER_MACRO macros[] = {{"BARK_VS", "1"}, {(i & 1) != 0 ? "VERTEX_COLOUR" : "PLAIN_VERTEX", "1"},
                {(i & 2) != 0 ? "SECOND_UV" : "ONE_UV", "1"}, {nullptr, nullptr}};
            bark_vs[i] = Compile<IDirect3DVertexShader9>(source, macros, "vs_2_0");
        }
        {
            const D3D_SHADER_MACRO macros[] = {{"BARK_VS", "1"}, {"GRASS", "1"}, {"VERTEX_COLOUR", "1"}, {"ONE_UV", "1"}, {nullptr, nullptr}};
            grass_vs = Compile<IDirect3DVertexShader9>(source, macros, "vs_2_0");
        }
        return true;
    }

    bool Ready(IDirect3DDevice9* d)
    {
        if (d != device)
        {
            // A new device (or the first): shaders belong to the old one.
            Free();
            Forget();
            device = d;
            tried = false;
        }
        if (g_reload.exchange(false))
        {
            tried = false;
            Forget();
        }
        if (!tried)
        {
            tried = true;
            QueryPerformanceFrequency(&frequency);
            if (start.QuadPart == 0) QueryPerformanceCounter(&start);
            LARGE_INTEGER before{}, after{};
            QueryPerformanceCounter(&before);
            const bool ok = Build();
            QueryPerformanceCounter(&after);
            wchar_t line[96];
            swprintf_s(line, ok ? L"tree shaders ready (%.0f ms)" : L"tree shaders unavailable: original trees kept (%.0f ms)",
                1000.0 * static_cast<double>(after.QuadPart - before.QuadPart) / static_cast<double>(frequency.QuadPart));
            LogLine(line);
        }
        return ps != nullptr;
    }

    int Classify(IDirect3DBaseTexture9* base)
    {
        if (base == nullptr) return 0;
        // Every textured fixed-function draw comes here: a texture seen in
        // the last second is answered from the cache without asking the device.
        {
            auto* const set = textures[SetOf(base)];
            for (int w = 0; w < kWays; ++w)
                if (set[w].texture == base && frame - set[w].seen < 20) return set[w].kind;
        }
        if (base->GetType() != D3DRTYPE_TEXTURE) return 0;
        auto* const t = static_cast<IDirect3DTexture9*>(base);
        D3DSURFACE_DESC desc{};
        if (FAILED(t->GetLevelDesc(0, &desc))) return 0;
        const DWORD levels = t->GetLevelCount();
        auto* const set = textures[SetOf(base)];
        int oldest = 0;
        for (int w = 0; w < kWays; ++w)
        {
            TextureEntry* const e = &set[w];
            if (e->checked < set[oldest].checked) oldest = w;
            if (e->texture != base) continue;
            // Addresses come back for new textures: recheck when the shape differs, and now and then.
            if (e->width == desc.Width && e->height == desc.Height && e->format == desc.Format && e->levels == levels && frame - e->checked < 1200)
            {
                e->seen = frame;
                return e->kind;
            }
            *e = {base, desc.Width, desc.Height, desc.Format, levels, TreeKind(TextureFingerprint(t)), frame, frame};
            ++g_stats.checks;
            return e->kind;
        }
        auto& slot = set[oldest];
        slot = {base, desc.Width, desc.Height, desc.Format, levels, TreeKind(TextureFingerprint(t)), frame, frame};
        ++g_stats.checks;
        return slot.kind;
    }

    static UINT VertexCount(D3DPRIMITIVETYPE type, UINT prims)
    {
        switch (type)
        {
        case D3DPT_TRIANGLELIST: return prims * 3;
        case D3DPT_TRIANGLESTRIP:
        case D3DPT_TRIANGLEFAN: return prims + 2;
        default: return 0;
        }
    }

    // Object-space bounds of the vertices the draw uses, and whether all normals are the same.
    const BoundsEntry* Bounds(const d3d_queue::DrawCall& call, UINT stride)
    {
        IDirect3DVertexBuffer9* vb{};
        UINT offset = 0, vb_stride = 0;
        if (FAILED(device->GetStreamSource(0, &vb, &offset, &vb_stride)) || vb == nullptr) return nullptr;
        const void* const key = vb;
        if (vb_stride != stride)
        {
            vb->Release();
            return nullptr;
        }
        const UINT first = call.indexed ? static_cast<UINT>(call.base + static_cast<INT>(call.minimum)) : call.start;
        const UINT count = call.indexed ? call.vertices : VertexCount(call.type, call.count);
        if (count == 0 || count > 65536)
        {
            vb->Release();
            return nullptr;
        }
        const UINT byte_offset = offset + first * stride;
        auto* const set = bounds[SetOf(key, byte_offset ^ (count << 16))];
        for (int w = 0; w < 2; ++w)
        {
            const auto& b = set[w];
            if (b.key == key && b.offset == byte_offset && b.count == count && b.stride == stride && frame - b.checked < 600)
            {
                vb->Release();
                return b.ok ? &b : nullptr;
            }
        }
        BoundsEntry e{key, byte_offset, count, stride, {1e30f, 1e30f, 1e30f}, {-1e30f, -1e30f, -1e30f}, true, false, frame};
        D3DVERTEXBUFFER_DESC vd{};
        vb->GetDesc(&vd);
        void* data{};
        if (vd.Pool != D3DPOOL_DEFAULT && vd.Size >= byte_offset + count * stride &&
            SUCCEEDED(vb->Lock(byte_offset, count * stride, &data, D3DLOCK_READONLY)) && data != nullptr)
        {
            const auto* const bytes = static_cast<const BYTE*>(data);
            float n0[3];
            std::memcpy(n0, bytes + 12, 12);
            for (UINT v = 0; v < count; ++v)
            {
                const auto* const f = reinterpret_cast<const float*>(bytes + v * stride);
                for (int k = 0; k < 3; ++k)
                {
                    if (!std::isfinite(f[k])) continue;
                    e.mn[k] = std::min(e.mn[k], f[k]);
                    e.mx[k] = std::max(e.mx[k], f[k]);
                }
                if (std::fabs(f[3] - n0[0]) + std::fabs(f[4] - n0[1]) + std::fabs(f[5] - n0[2]) > 0.02f) e.flat = false;
            }
            vb->Unlock();
            e.ok = e.mx[0] >= e.mn[0] && e.mx[1] >= e.mn[1] && e.mx[2] >= e.mn[2];
        }
        vb->Release();
        auto& slot = set[set[0].checked <= set[1].checked ? 0 : 1];
        slot = e;
        return e.ok ? &slot : nullptr;
    }

    D3DMATRIX inv_vp_{};
    // The game's lights, from d3d_queue (GetLight does not answer here).
    struct LightView
    {
        const D3DLIGHT9* lights;
        const BOOL* on;
        int count;
    };
    static LightView Lights()
    {
        LightView v{};
        v.count = d3d_queue::DeviceLights(&v.lights, &v.on);
        return v;
    }
    std::uint32_t sun_frame_{};
    std::uint32_t wet_frame_{};
    float wet_{};
    float snow_{};
    bool sun_ok_{};
    float sun_[3]{};
    IDirect3DBaseTexture9* probed_[512]{};
    int probed_count_{};

    void Probe(IDirect3DDevice9* d, IDirect3DBaseTexture9* texture, IDirect3DVertexShader9* vs_now, const d3d_queue::DrawCall& call)
    {
        const bool shader = vs_now != nullptr;
        DWORD test = 0;
        d->GetRenderState(D3DRS_ALPHATESTENABLE, &test);
        DWORD lit = 0;
        d->GetRenderState(D3DRS_LIGHTING, &lit);
        D3DMATRIX v{};
        d->GetTransform(D3DTS_VIEW, &v);
        // Lit or alpha-tested world draws only (not the interface).
        if ((test == 0 && lit == 0) || v._41 * v._41 + v._42 * v._42 + v._43 * v._43 < 2500.0f) return;
        DWORD blend = 0;
        d->GetRenderState(D3DRS_ALPHABLENDENABLE, &blend);
        for (int i = 0; i < probed_count_; ++i)
            if (probed_[i] == texture) return;
        if (probed_count_ >= 512) return;
        probed_[probed_count_++] = texture;
        if (g_probe.fetch_sub(1) <= 1) probed_count_ = 0;
        std::uint64_t hash = 0;
        D3DSURFACE_DESC desc{};
        if (texture->GetType() == D3DRTYPE_TEXTURE)
        {
            static_cast<IDirect3DTexture9*>(texture)->GetLevelDesc(0, &desc);
            hash = TextureFingerprint(static_cast<IDirect3DTexture9*>(texture));
        }
        DWORD fvf = 0, src = 0, dst = 0, ref = 0, clip = 0, lighting = 0, op0 = 0;
        d->GetFVF(&fvf);
        d->GetRenderState(D3DRS_SRCBLEND, &src);
        d->GetRenderState(D3DRS_DESTBLEND, &dst);
        d->GetRenderState(D3DRS_ALPHAREF, &ref);
        d->GetRenderState(D3DRS_CLIPPLANEENABLE, &clip);
        d->GetRenderState(D3DRS_LIGHTING, &lighting);
        d->GetTextureStageState(0, D3DTSS_COLOROP, &op0);
        if (shader)
        {
            // The game's own vertex shader: its code and constants, for working out its inputs.
            UINT size = 0;
            vs_now->GetFunction(nullptr, &size);
            std::string code(size, ' ');
            vs_now->GetFunction(code.data(), &size);
            std::uint64_t vh = 14695981039346656037ULL;
            for (char c : code) { vh ^= static_cast<unsigned char>(c); vh *= 1099511628211ULL; }
            wchar_t name[64];
            swprintf_s(name, L"btmod-trees-vs-%016llx.bin", vh);
            const std::filesystem::path path = GameFolder() / name;
            if (!std::filesystem::exists(path))
            {
                std::ofstream out(path, std::ios::binary);
                out.write(code.data(), static_cast<std::streamsize>(code.size()));
                float constants[64][4]{};
                d->GetVertexShaderConstantF(0, &constants[0][0], 64);
                out.close();
                std::ofstream text(path.wstring() + L".txt");
                for (int r = 0; r < 64; ++r)
                    text << "c" << r << " " << constants[r][0] << " " << constants[r][1] << " " << constants[r][2] << " " << constants[r][3] << "\n";
                D3DMATRIX w{}, pr{};
                d->GetTransform(D3DTS_WORLDMATRIX(0), &w);
                d->GetTransform(D3DTS_PROJECTION, &pr);
                const D3DMATRIX* ms[3] = {&w, &v, &pr};
                const char* mn[3] = {"world", "view", "proj"};
                for (int m = 0; m < 3; ++m)
                {
                    text << mn[m];
                    for (int i = 0; i < 16; ++i) text << " " << (&ms[m]->_11)[i];
                    text << "\n";
                }
                IDirect3DVertexDeclaration9* decl{};
                d->GetVertexDeclaration(&decl);
                if (decl != nullptr)
                {
                    D3DVERTEXELEMENT9 el[MAXD3DDECLLENGTH + 1]{};
                    UINT n = 0;
                    decl->GetDeclaration(el, &n);
                    for (UINT i = 0; i < n; ++i)
                        text << "decl s" << el[i].Stream << " off " << el[i].Offset << " type " << int(el[i].Type) << " usage " << int(el[i].Usage) << " idx " << int(el[i].UsageIndex) << "\n";
                    decl->Release();
                }
                IDirect3DVertexBuffer9* vb{};
                UINT off = 0, stride = 0;
                d->GetStreamSource(0, &vb, &off, &stride);
                text << "stream0 stride " << stride << "\n";
                if (vb != nullptr) vb->Release();
            }
        }
        DWORD spec = 0, cv = 0, dsrc = 0, asrc = 0, esrc = 0, op1 = 0, a1 = 0, a2 = 0, norm = 0;
        d->GetRenderState(D3DRS_SPECULARENABLE, &spec);
        d->GetRenderState(D3DRS_COLORVERTEX, &cv);
        d->GetRenderState(D3DRS_DIFFUSEMATERIALSOURCE, &dsrc);
        d->GetRenderState(D3DRS_AMBIENTMATERIALSOURCE, &asrc);
        d->GetRenderState(D3DRS_EMISSIVEMATERIALSOURCE, &esrc);
        d->GetRenderState(D3DRS_NORMALIZENORMALS, &norm);
        d->GetTextureStageState(1, D3DTSS_COLOROP, &op1);
        d->GetTextureStageState(0, D3DTSS_COLORARG1, &a1);
        d->GetTextureStageState(0, D3DTSS_COLORARG2, &a2);
        D3DMATERIAL9 m{};
        d->GetMaterial(&m);
        DWORD amb = 0;
        d->GetRenderState(D3DRS_AMBIENT, &amb);
        D3DMATRIX pw{};
        d->GetTransform(D3DTS_WORLDMATRIX(0), &pw);
        DWORD zw = 0;
        d->GetRenderState(D3DRS_ZWRITEENABLE, &zw);
        UINT pstride = 0, poff = 0;
        IDirect3DVertexBuffer9* pvb{};
        d->GetStreamSource(0, &pvb, &poff, &pstride);
        D3DVERTEXBUFFER_DESC pvd{};
        if (pvb != nullptr)
        {
            pvb->GetDesc(&pvd);
            pvb->Release();
        }
        wchar_t extra[200];
        swprintf_s(extra, L" | %s prims %u verts %u zw %u world s%.2f t%.0f,%.0f,%.0f vb pool %u usage %x stride %u",
            call.indexed ? L"ix" : L"nx", call.count, call.vertices, zw, std::sqrt(pw._11 * pw._11 + pw._12 * pw._12 + pw._13 * pw._13),
            pw._41, pw._42, pw._43, static_cast<unsigned>(pvd.Pool), static_cast<unsigned>(pvd.Usage), pstride);
        wchar_t line[600];
        swprintf_s(line, L"probe %016llx kind %d %ux%u fmt %u pool %u vs %d fvf %x test %u ref %u blend %u %u/%u clip %x lit %u op0 %u(%u,%u) op1 %u spec %u cv %u src d%u a%u e%u norm %u amb %08x mat d%.2f,%.2f,%.2f a%.2f,%.2f,%.2f e%.2f,%.2f,%.2f",
            hash, TreeKind(hash), desc.Width, desc.Height, static_cast<unsigned>(desc.Format), static_cast<unsigned>(desc.Pool),
            shader ? 1 : 0, fvf, test, ref, blend, src, dst, clip, lighting, op0, a1, a2, op1, spec, cv, dsrc, asrc, esrc, norm, amb,
            m.Diffuse.r, m.Diffuse.g, m.Diffuse.b, m.Ambient.r, m.Ambient.g, m.Ambient.b, m.Emissive.r, m.Emissive.g, m.Emissive.b);
        wcscat_s(line, extra);
        LogLine(line);
    }

    // The game's vertex shaders by pointer: whether each is the Atlantis
    // (SpeedTree) leaf shader. vs_1_1 billboards: c0-c3 world*view*projection,
    // c4[] corner offsets, c71-c74 light and fog, c76[] cluster offset and scale.
    static constexpr std::uint64_t kLeafShader = 0x2c1040a04a9d4db5ULL;
    struct ShaderEntry
    {
        IDirect3DVertexShader9* shader;
        bool leaf;
    };
    ShaderEntry shaders_[64]{};
    int shader_next_{};

    bool IsLeafShader(IDirect3DVertexShader9* shader)
    {
        for (const auto& e : shaders_)
            if (e.shader == shader) return e.leaf;
        UINT size = 0;
        bool leaf = false;
        if (SUCCEEDED(shader->GetFunction(nullptr, &size)) && size > 0 && size < 65536)
        {
            std::string code(size, ' ');
            if (SUCCEEDED(shader->GetFunction(code.data(), &size)))
            {
                std::uint64_t h = 14695981039346656037ULL;
                for (char c : code)
                {
                    h ^= static_cast<unsigned char>(c);
                    h *= 1099511628211ULL;
                }
                leaf = h == kLeafShader;
            }
        }
        ShaderEntry& slot = shaders_[shader_next_];
        Drop(slot.shader);
        shader->AddRef();
        slot = {shader, leaf};
        shader_next_ = (shader_next_ + 1) % 64;
        return leaf;
    }

    // Atlantis trees seen lately (by their leaf draws), by world matrix: every
    // part drawn with that tree's own matrix (its fronds) bends with it. Only
    // leaf draws register: a classic tree can share its matrix with other
    // things (a cloak bent with the trees). A part drawn as a known tree's
    // keeps it known: the game skips a crown on some frames (big trees whose
    // crown is above the view), and their trunks flashed between the bark
    // shader and the game's own look about once a second.
    // The draw-distance patch can keep up to 32,768 class-1 tree instances
    // resident. The old 4096-set/two-way cache was sized for the near scene;
    // at Very Far/Extreme Far several trees could collide and evict one
    // another between the leaf and fixed-function-part draws. That made the
    // part fall back to the game's material for a frame. Keep a fixed,
    // allocation-free open-address table with enough capacity for the whole
    // expanded tree pool.
    static constexpr unsigned kInstanceCount = 65536;
    static constexpr unsigned kInstanceMask = kInstanceCount - 1;
    static constexpr unsigned kInstanceProbe = 64;
    struct Instance
    {
        std::uint64_t key;
        std::uint32_t seen;  // frame (50 ms steps)
    };
    Instance instances_[kInstanceCount]{};

    static unsigned InstanceSlot(std::uint64_t key)
    {
        key ^= key >> 32;
        key ^= key >> 16;
        return static_cast<unsigned>(key) & kInstanceMask;
    }

    // By position only: a tree's trunk and its leaves can come with different
    // scales (birches).
    static std::uint64_t WorldKey(const D3DMATRIX& w)
    {
        std::uint64_t h = 14695981039346656037ULL;
        const auto* bytes = reinterpret_cast<const unsigned char*>(&w._41);
        for (int i = 0; i < 12; ++i)
        {
            h ^= bytes[i];
            h *= 1099511628211ULL;
        }
        return h | 1;
    }
    void NoteTree(const D3DMATRIX& w)
    {
        const std::uint64_t key = WorldKey(w);
        const unsigned first = InstanceSlot(key);
        Instance* oldest = nullptr;
        for (unsigned probe = 0; probe < kInstanceProbe; ++probe)
        {
            Instance& slot = instances_[(first + probe) & kInstanceMask];
            if (slot.key == key)
            {
                slot.seen = frame;
                return;
            }
            if (slot.key == 0)
            {
                slot = {key, frame};
                return;
            }
            if (oldest == nullptr || frame - slot.seen > frame - oldest->seen) oldest = &slot;
        }
        // At the table's expected maximum load this is practically unreachable;
        // if a pathological scene exceeds the probe window, evict the stalest
        // entry rather than making the draw fall back unpredictably.
        if (oldest != nullptr) *oldest = {key, frame};
    }
    // A tree seen in the last 10 s (trees stay put; a trunk that comes back
    // into view keeps the bark shader with its crown still above the view);
    // a part drawn with its matrix refreshes it.
    bool KnownTree(const D3DMATRIX& w)
    {
        const std::uint64_t key = WorldKey(w);
        const unsigned first = InstanceSlot(key);
        for (unsigned probe = 0; probe < kInstanceProbe; ++probe)
        {
            Instance& e = instances_[(first + probe) & kInstanceMask];
            if (e.key == key && frame - e.seen < 200)
            {
                e.seen = frame;
                return true;
            }
        }
        return false;
    }

    // Wind for both shaders: c14 (y sway, z speed, w flutter), c15 (direction, gusts), c30 (y branch bob, z storm).
    static void Wind(const Settings& s, bool leaves, bool branch_bob, float* c14, float* c15, float* c30)
    {
        float storm = 0, angle = 0.6f, rain = 0, snow = 0;
        weather::WindNow(&storm, &angle, &rain, &snow);
        storm = std::clamp(storm * s.storm, 0.0f, 1.5f);
        // A storm (blizzards included) bends trees hard: about 5x the calm
        // lean at full strength, with deep lulls and strong gusts. Only the
        // amounts follow the storm; the speed is fixed (c14.z, the time scale
        // of every sway, gust front, branch bob and flutter in the shaders).
        // (Calm lean 0.012 -> 0.008, storm 6x -> 5x, branch bob 2.5 -> 1.8:
        // players found the trees swaying too much. Speed 1 -> 0.7 on
        // 2026-11-25: they moved too fast, most of all in blizzards.)
        const float hard = std::pow(std::min(storm, 1.5f), 1.2f);
        c14[1] = 0.008f * s.wind * (1.0f + 4.0f * hard);
        c14[2] = 0.7f;
        c14[3] = leaves ? 1.5f * s.flutter * (1.0f + 2.0f * storm) : 0.0f;
        c15[0] = std::cos(angle);
        c15[1] = std::sin(angle);
        c15[2] = 0;
        c15[3] = 0.75f + 0.75f * std::min(storm, 1.0f);
        c30[1] = leaves && branch_bob ? 1.8f * s.branches * (1.0f + 2.5f * storm) : 0.0f;
        c30[2] = std::min(storm, 1.0f);
    }

    // How wet the trees are and how much snow lies on them: follow the rain
    // and the snow, eased (wet a while after rain; snow settles over ~30 s
    // and melts over ~2 min).
    void Weather()
    {
        if (frame == wet_frame_) return;
        float storm = 0, angle = 0, rain = 0, snow = 0;
        weather::WindNow(&storm, &angle, &rain, &snow);
        const float steps = static_cast<float>(std::min<std::uint32_t>(frame - wet_frame_, 200));
        wet_frame_ = frame;
        const float wet_target = std::clamp(rain * 1.3f, 0.0f, 1.0f);
        wet_ += (wet_target - wet_) * std::min(1.0f, (wet_target > wet_ ? 0.01f : 0.0008f) * steps);
        const float snow_target = std::clamp(snow * 1.2f, 0.0f, 1.0f);
        snow_ += (snow_target - snow_) * std::min(1.0f, (snow_target > snow_ ? 0.0017f : 0.0004f) * steps);
        if (weather::InDungeon()) wet_ = snow_ = 0.0f;  // no weather in dungeons
        if (weather::SnowOff()) snow_ = 0.0f;           // snow off: bare at once
    }
    float Wetness()
    {
        Weather();
        return wet_;
    }
    float SnowCover()
    {
        Weather();
        return snow_;
    }

    float Seconds() const
    {
        LARGE_INTEGER now{};
        QueryPerformanceCounter(&now);
        return static_cast<float>(std::fmod(static_cast<double>(now.QuadPart - start.QuadPart) / static_cast<double>(frequency.QuadPart), 3600.0));
    }

    // The original Atlantis leaf shader is already a stable billboard shader.
    // Keep it completely intact and add only a uniform world-space translation
    // to its WVP. This preserves the client's exact vertex table lookup,
    // texture LOD, alpha test and depth behavior; unlike replacing the shader,
    // it cannot create a second silhouette or a second camera-facing basis.
    static float LeafRandom(const D3DMATRIX& world)
    {
        const float x = world._41 * 0.001f;
        const float y = world._42 * 0.001f;
        const float n = std::sin(x * 12.9898f + y * 78.233f) * 43758.5453f;
        return n - std::floor(n);
    }

    static void LeafWindOffset(const D3DMATRIX& world, float seconds, const float* c14, const float* c15, const float* c30, float* offset)
    {
        // Match TreeWind() in trees_shader.h for the leaf anchor used by the
        // previous path: one rigid crown offset per draw, with branch bob off
        // so overlapping alpha-tested cards never reorder against each other.
        const float random = LeafRandom(world);
        const float phase = random * 6.28318530718f;
        const float t = seconds * c14[2];
        constexpr float height = 700.0f;
        const float wave = std::sin((world._41 * c15[0] + world._42 * c15[1]) * 0.0021f - t * 1.3f + phase * 0.3f);
        const float front = std::clamp(wave * 0.5f + 0.5f, 0.0f, 1.0f);
        const float gust = std::max(1.0f + (0.35f + 1.1f * front * front - 1.0f) * c15[3], 0.05f);
        const float sway = gust * (0.78f + 0.22f * std::sin(t * 0.9f + phase)) +
            (0.12f + 0.3f * c30[2]) * std::sin(t * 1.7f + phase * 1.7f);
        const float bend = std::clamp(c14[1] * 0.7f * 0.7f * 1000.0f * sway, -0.27f * height, 0.27f * height);
        offset[0] = c15[0] * bend;
        offset[1] = c15[1] * bend;
        offset[2] = bend * bend / (height * 2.0f);

        const float flutter = std::sin(t * 3.6f + phase) * c14[3] * 0.5f * gust;
        offset[0] += c15[0] * flutter;
        offset[1] += c15[1] * flutter;
        offset[2] -= 0.6f * flutter;
    }

    // An Atlantis tree's leaf cards keep the game's shader; only its WVP
    // translation is adjusted for wind.
    bool DrawLeaves(IDirect3DDevice9* d, const d3d_queue::DrawCall& call, IDirect3DVertexShader9* game_vs, const Settings& s)
    {
        (void)game_vs;
        D3DMATRIX world{}, view{}, projection{};
        d->GetTransform(D3DTS_WORLDMATRIX(0), &world);
        d->GetTransform(D3DTS_VIEW, &view);
        d->GetTransform(D3DTS_PROJECTION, &projection);
        // The Atlantis shader's c0-c3 are the per-draw WVP. They are more
        // authoritative than the device's transform state for far/LOD leaf
        // draws, which can update the shader constants without changing the
        // fixed-function transforms.
        float game_wvp[16]{};
        if (FAILED(d->GetVertexShaderConstantF(0, game_wvp, 4))) return false;
        const D3DMATRIX vp = Multiply(view, projection);
        float original_wvp[16]{};
        std::memcpy(original_wvp, game_wvp, sizeof(original_wvp));
        NoteTree(world);
        float c14[4]{}, c15[4]{}, c30[4]{};
        Wind(s, true, false, c14, c15, c30);
        const float seconds = Seconds();
        float offset[3]{};
        LeafWindOffset(world, seconds, c14, c15, c30, offset);
        // game_wvp is stored in the same column-register layout used by the
        // client's vs_1_1 m4x4 instruction. Add the clip-space wind vector to
        // the fourth component of c0-c3, which translates every original
        // billboard vertex without changing its shape or indices.
        const float clip[4] = {
            offset[0] * vp._11 + offset[1] * vp._21 + offset[2] * vp._31,
            offset[0] * vp._12 + offset[1] * vp._22 + offset[2] * vp._32,
            offset[0] * vp._13 + offset[1] * vp._23 + offset[2] * vp._33,
            offset[0] * vp._14 + offset[1] * vp._24 + offset[2] * vp._34,
        };
        for (int output = 0; output < 4; ++output) game_wvp[output * 4 + 3] += clip[output];

        d3d_queue::SetExternalDraw(true);
        d->SetVertexShaderConstantF(0, game_wvp, 4);
        d3d_queue::SetExternalDraw(false);
        d3d_queue::DrawUnfiltered(d, call);
        d3d_queue::SetExternalDraw(true);
        d->SetVertexShaderConstantF(0, original_wvp, 4);
        d3d_queue::SetExternalDraw(false);
        ++g_stats.leaves;
        return true;
    }

    // The grass: game1127 draws a block of ground's blades as one batch of
    // cards: fixed-function, vertex colours, one uv, alpha tested and blended,
    // an unrotated, unscaled matrix at the block, quads (vertices = 2 x
    // triangles). Drawn with the bark's fixed-function vertex stage plus a
    // sway of the blade tops; the game's pixel stages stay.
    bool DrawGrass(IDirect3DDevice9* d, const d3d_queue::DrawCall& call, const D3DMATRIX& world, const Settings& s)
    {
        if (grass_vs == nullptr || s.grass <= 0 || !call.indexed || call.type != D3DPT_TRIANGLELIST || call.count < 40 ||
            call.vertices != call.count * 2)
            return false;
        if (world._11 != 1 || world._22 != 1 || world._33 != 1 || world._12 != 0 || world._13 != 0 || world._21 != 0 || world._23 != 0 ||
            world._31 != 0 || world._32 != 0)
            return false;
        DWORD fvf = 0, test = 0, blend = 0, src = 0, dst = 0, lighting = 0, op1 = 0;
        d->GetFVF(&fvf);
        if (fvf != (D3DFVF_XYZ | D3DFVF_NORMAL | D3DFVF_DIFFUSE | D3DFVF_TEX1)) return false;
        d->GetRenderState(D3DRS_ALPHATESTENABLE, &test);
        d->GetRenderState(D3DRS_ALPHABLENDENABLE, &blend);
        d->GetRenderState(D3DRS_SRCBLEND, &src);
        d->GetRenderState(D3DRS_DESTBLEND, &dst);
        d->GetRenderState(D3DRS_LIGHTING, &lighting);
        d->GetTextureStageState(1, D3DTSS_COLOROP, &op1);
        if (test == 0 || blend == 0 || src != D3DBLEND_SRCALPHA || dst != D3DBLEND_INVSRCALPHA || op1 != D3DTOP_DISABLE) return false;
        DWORD clip_mask = 0;
        d->GetRenderState(D3DRS_CLIPPLANEENABLE, &clip_mask);
        clip_mask &= 0x3F;

        D3DMATRIX view{}, projection{};
        d->GetTransform(D3DTS_VIEW, &view);
        d->GetTransform(D3DTS_PROJECTION, &projection);
        if (std::fabs(projection._34) < 0.5f) return false;
        const D3DMATRIX vp = Multiply(view, projection);
        D3DMATRIX inv_view{};
        if (!Inverse(view, inv_view)) return false;
        float vc[kVsCount][4]{};
        std::memcpy(vc[0], &world, 64);
        std::memcpy(vc[4], &vp, 64);
        vc[8][0] = inv_view._41;
        vc[8][1] = inv_view._42;
        vc[8][2] = inv_view._43;
        vc[8][3] = Seconds();
        vc[9][2] = -1.0f;
        const auto rs = [d](D3DRENDERSTATETYPE state) {
            DWORD v = 0;
            d->GetRenderState(state, &v);
            return v;
        };
        const DWORD fog_table = rs(D3DRS_FOGTABLEMODE);
        vc[13][0] = AsFloat(rs(D3DRS_FOGSTART));
        vc[13][1] = AsFloat(rs(D3DRS_FOGEND));
        vc[13][2] = AsFloat(rs(D3DRS_FOGDENSITY));
        vc[13][3] = rs(D3DRS_FOGENABLE) != 0 ? static_cast<float>(fog_table != 0 ? fog_table : rs(D3DRS_FOGVERTEXMODE)) : 0.0f;
        float c14[4]{}, c15[4]{}, c30[4]{};
        Wind(s, false, false, c14, c15, c30);
        vc[14][0] = rs(D3DRS_RANGEFOGENABLE) != 0 && fog_table == 0 ? 1.0f : 0.0f;
        const float storm = c30[2];
        vc[14][1] = 6.0f * s.grass * (1.0f + 2.5f * storm);  // units of sway at the blade tops
        vc[14][2] = 1.0f;
        std::memcpy(vc[15], c15, 16);
        D3DMATERIAL9 material{};
        d->GetMaterial(&material);
        const bool colour_vertex = rs(D3DRS_COLORVERTEX) != 0;
        vc[16][0] = colour_vertex && rs(D3DRS_DIFFUSEMATERIALSOURCE) == D3DMCS_COLOR1 ? 1.0f : 0.0f;
        std::memcpy(vc[17], &material.Diffuse, 16);
        const bool colour_ambient = colour_vertex && rs(D3DRS_AMBIENTMATERIALSOURCE) == D3DMCS_COLOR1;
        float global[3];
        Colour(global, rs(D3DRS_AMBIENT));
        // As for the bark: the lights the game uses do not show here; the same
        // measured lift is added (only when lighting is on).
        const float level = (0.299f * global[0] + 0.587f * global[1] + 0.114f * global[2]) / 0.47f;
        for (int k = 0; k < 3; ++k)
            vc[39][k] = lighting != 0 ? (&material.Emissive.r)[k] + global[k] * (colour_ambient ? 1.0f : (&material.Ambient.r)[k]) +
                    0.11f * std::clamp(level, 0.0f, 1.5f)
                                     : 1.0f;
        vc[39][3] = rs(D3DRS_NORMALIZENORMALS) != 0 ? 1.0f : 0.0f;
        vc[40][0] = lighting != 0 && colour_ambient ? 1.0f : 0.0f;
        vc[30][3] = 1.0f - 0.25f * Wetness();
        if (s.debug == 3) vc[39][0] = 3.0f;  // debug: grass shows red

        float saved[kVsCount][4]{};
        if (FAILED(d->GetVertexShaderConstantF(0, &saved[0][0], kVsCount))) return false;
        float world_planes[6][4]{};
        D3DMATRIX inv_vp{};
        if (clip_mask != 0 && !Inverse(vp, inv_vp)) return false;
        d3d_queue::SetExternalDraw(true);
        for (DWORD i = 0; i < 6; ++i)
        {
            if ((clip_mask & (1u << i)) == 0) continue;
            d->GetClipPlane(i, world_planes[i]);
            const float* const w = world_planes[i];
            float c[4];
            for (int r = 0; r < 4; ++r) c[r] = inv_vp.m[r][0] * w[0] + inv_vp.m[r][1] * w[1] + inv_vp.m[r][2] * w[2] + inv_vp.m[r][3] * w[3];
            d->SetClipPlane(i, c);
        }
        d->SetVertexShaderConstantF(0, &vc[0][0], kVsCount);
        d->SetVertexShader(grass_vs);
        d3d_queue::SetExternalDraw(false);
        d3d_queue::DrawUnfiltered(d, call);
        d3d_queue::SetExternalDraw(true);
        d->SetVertexShader(nullptr);
        d->SetVertexShaderConstantF(0, &saved[0][0], kVsCount);
        for (DWORD i = 0; i < 6; ++i)
            if ((clip_mask & (1u << i)) != 0) d->SetClipPlane(i, world_planes[i]);
        d3d_queue::SetExternalDraw(false);
        ++g_stats.grass;
        return true;
    }

    void Skip(int reason)
    {
        ++g_stats.skipped;
        ++g_stats.reasons[reason];
    }

    // The weather queue adds a raw depth-only copy after the original draw.
    // Atlantis leaves are replaced in the colour draw and move with wind, but
    // the raw copy would otherwise use the game's static leaf shader. That
    // leaves two different alpha-tested silhouettes in the depth buffer and
    // is what makes only some cards pop as the wind changes their overlap.
    // Draw the same replacement in the depth copy so weather still receives
    // leaf depth and both passes use identical positions.
    bool DrawRawDepthLeaves(IDirect3DDevice9* d, const d3d_queue::DrawCall& call)
    {
        DWORD colour_write = 0xF, zwrite = FALSE, alpha_test = FALSE;
        d->GetRenderState(D3DRS_COLORWRITEENABLE, &colour_write);
        d->GetRenderState(D3DRS_ZWRITEENABLE, &zwrite);
        d->GetRenderState(D3DRS_ALPHATESTENABLE, &alpha_test);
        if ((colour_write & 0x7u) != 0 || zwrite != TRUE || alpha_test != TRUE) return false;
        IDirect3DBaseTexture9* texture{};
        d->GetTexture(0, &texture);
        if (texture == nullptr) return false;
        texture->Release();
        IDirect3DVertexShader9* shader{};
        if (FAILED(d->GetVertexShader(&shader)) || shader == nullptr) return false;
        const bool leaf = IsLeafShader(shader);
        if (!leaf)
        {
            shader->Release();
            return false;
        }
        const Settings& s = g_settings_copies[g_settings_index.load(std::memory_order_acquire)];
        const bool done = s.enabled && !g_disabled.load(std::memory_order_relaxed) && Ready(d) && DrawLeaves(d, call, shader, s);
        shader->Release();
        return done;
    }

    bool Draw(IDirect3DDevice9* d, const d3d_queue::DrawCall& call)
    {
        const Settings& s = g_settings_copies[g_settings_index.load(std::memory_order_acquire)];
        if (!s.enabled || g_disabled.load(std::memory_order_relaxed)) return false;
        // Cache ages in 50 ms steps (600 = 30 s).
        frame = static_cast<std::uint32_t>(GetTickCount64() / 50);
        if (call.type != D3DPT_TRIANGLELIST && call.type != D3DPT_TRIANGLESTRIP && call.type != D3DPT_TRIANGLEFAN) return false;
        // Fixed-function draws only: cheapest test first.
        IDirect3DVertexShader9* game_vs{};
        if (FAILED(d->GetVertexShader(&game_vs)))
        {
            g_disabled = true;
            LogLine(L"the device can't be read back (pure device?): trees off");
            return false;
        }
        IDirect3DBaseTexture9* texture{};
        d->GetTexture(0, &texture);
        DWORD color_write = 0x7;
        d->GetRenderState(D3DRS_COLORWRITEENABLE, &color_write);
        const bool color_pass = (color_write & 0x7u) != 0;
        if (g_probe.load(std::memory_order_relaxed) > 0 && texture != nullptr) Probe(d, texture, game_vs, call);
        if (game_vs != nullptr)
        {
            bool done = false;
            const bool leaf_shader = texture != nullptr && IsLeafShader(game_vs);
            if (leaf_shader && !color_pass) ++g_stats.depth_only_leaves;
            // A primary-target leaf depth pass must use the same moving
            // geometry as the visible pass. Leaving the game's static leaf
            // shader here creates a second silhouette in depth; only the
            // cards that overlap that silhouette then pop as wind moves.
            if (leaf_shader && Ready(d))
            {
                done = DrawLeaves(d, call, game_vs, s);
                if (!done) ++g_stats.leaf_fallback;
            }
            game_vs->Release();
            if (texture != nullptr) texture->Release();
            return done;
        }
        // Fixed-function tree parts also need the replacement in a primary
        // depth-only pass. A static depth silhouette followed by a moving
        // colour silhouette has the same pop-through failure as Atlantis
        // leaves. The custom shaders preserve the current colour-write state.
        // The fixed-function tree path can also be seen by reflection,
        // shadow, and other off-screen passes. Keep those passes on the
        // game's original material just like the Atlantis leaf path above.
        // GetTexture added a reference: drop it on every way out. This return
        // runs ~2000 times a second outdoors, and each kept texture outlived
        // the game's own release (memory kept across zones; a default-pool one
        // would also make the logout Reset fail).
        if (!d3d_queue::DeviceOnPrimaryTarget())
        {
            if (texture != nullptr) texture->Release();
            return false;
        }
        if (texture == nullptr) return false;
        if (d != device || !tried) Ready(d);
        int kind = Classify(texture);
        texture->Release();
        bool part = false;
        if (kind == 0)
        {
            // Not a known tree texture: still a tree if drawn with a tree's own matrix.
            D3DMATRIX w{};
            d->GetTransform(D3DTS_WORLDMATRIX(0), &w);
            if (!KnownTree(w)) return Ready(d) && DrawGrass(d, call, w, s);
            // Lit as bark: the leaf material's card fade thinned birch stems away.
            kind = 2;
            part = true;
        }
        if (!Ready(d)) return false;

        DWORD fvf = 0;
        d->GetFVF(&fvf);
        const bool colour = (fvf & D3DFVF_DIFFUSE) != 0;
        const DWORD tex_count = (fvf & D3DFVF_TEXCOUNT_MASK) >> D3DFVF_TEXCOUNT_SHIFT;
        const bool layout_ok = (fvf & ~(D3DFVF_DIFFUSE | D3DFVF_TEXCOUNT_MASK)) == (D3DFVF_XYZ | D3DFVF_NORMAL) && (tex_count == 1 || tex_count == 2);
        DWORD s0[8]{}, s1[8]{};
        const D3DTEXTURESTAGESTATETYPE kStage[8] = {D3DTSS_COLOROP, D3DTSS_COLORARG1, D3DTSS_COLORARG2, D3DTSS_ALPHAOP,
            D3DTSS_ALPHAARG1, D3DTSS_ALPHAARG2, D3DTSS_TEXCOORDINDEX, D3DTSS_TEXTURETRANSFORMFLAGS};
        for (int i = 0; i < 8; ++i)
        {
            d->GetTextureStageState(0, kStage[i], &s0[i]);
            d->GetTextureStageState(1, kStage[i], &s1[i]);
        }
        // A detail map on stage 1: its texture times the stage-0 result, alpha passed through.
        float detail_scale = 0, detail_alpha = 0;
        if (s1[0] != D3DTOP_DISABLE)
        {
            const bool args = (s1[1] == D3DTA_TEXTURE && s1[2] == D3DTA_CURRENT) || (s1[2] == D3DTA_TEXTURE && s1[1] == D3DTA_CURRENT);
            const bool alpha_pass = s1[3] == D3DTOP_DISABLE || (s1[3] == D3DTOP_SELECTARG1 && s1[4] == D3DTA_CURRENT) ||
                (s1[3] == D3DTOP_SELECTARG2 && s1[5] == D3DTA_CURRENT);
            const bool alpha_args = (s1[4] == D3DTA_TEXTURE && s1[5] == D3DTA_CURRENT) || (s1[5] == D3DTA_TEXTURE && s1[4] == D3DTA_CURRENT);
            detail_alpha = !alpha_pass && alpha_args
                ? (s1[3] == D3DTOP_MODULATE ? 1.f : s1[3] == D3DTOP_MODULATE2X ? 2.f : s1[3] == D3DTOP_MODULATE4X ? 4.f : 0.f)
                : 0.f;
            IDirect3DBaseTexture9* detail{};
            d->GetTexture(1, &detail);
            const bool detail_2d = detail != nullptr && detail->GetType() == D3DRTYPE_TEXTURE;
            if (detail != nullptr) detail->Release();
            detail_scale = s1[0] == D3DTOP_MODULATE ? 1.f : s1[0] == D3DTOP_MODULATE2X ? 2.f : s1[0] == D3DTOP_MODULATE4X ? 4.f : 0.f;
            if (!args || (!alpha_pass && detail_alpha == 0) || !detail_2d || s1[7] != 0 || (s1[6] & 0xffff0000) != 0 || (s1[6] & 0xffff) >= tex_count)
                detail_scale = 0;
            DWORD s2op = D3DTOP_DISABLE;
            d->GetTextureStageState(2, D3DTSS_COLOROP, &s2op);
            if (detail_scale == 0 || s2op != D3DTOP_DISABLE)
            {
                Skip(2);
                return false;
            }
        }
        const auto texture_times_diffuse = [](DWORD op, DWORD a, DWORD b) {
            return op == D3DTOP_MODULATE && ((a == D3DTA_TEXTURE && (b == D3DTA_DIFFUSE || b == D3DTA_CURRENT)) ||
                                               (b == D3DTA_TEXTURE && (a == D3DTA_DIFFUSE || a == D3DTA_CURRENT)));
        };
        const bool alpha_ok = texture_times_diffuse(s0[3], s0[4], s0[5]) || (s0[3] == D3DTOP_SELECTARG1 && s0[4] == D3DTA_TEXTURE);

        const auto rs = [d](D3DRENDERSTATETYPE state) {
            DWORD v = 0;
            d->GetRenderState(state, &v);
            return v;
        };
        const DWORD lighting = rs(D3DRS_LIGHTING), blend_on = rs(D3DRS_ALPHABLENDENABLE), src = rs(D3DRS_SRCBLEND), dst = rs(D3DRS_DESTBLEND);
        const DWORD alpha_test = rs(D3DRS_ALPHATESTENABLE), alpha_ref = rs(D3DRS_ALPHAREF), alpha_func = rs(D3DRS_ALPHAFUNC);
        const bool opaque_blend = src == D3DBLEND_ONE && dst == D3DBLEND_ZERO;  // game1127's trees: blending on, but opaque
        const bool blend = blend_on != 0 && !opaque_blend;
        D3DMATRIX world{}, view{}, projection{};
        d->GetTransform(D3DTS_WORLDMATRIX(0), &world);
        d->GetTransform(D3DTS_VIEW, &view);
        d->GetTransform(D3DTS_PROJECTION, &projection);
        int reason = -1;
        // A placed tree always has its own matrix; the game's skinned figures
        // (cloaks) come with the identity and can share a texture's fingerprint.
        const bool identity = world._11 == 1 && world._22 == 1 && world._33 == 1 && world._41 == 0 && world._42 == 0 && world._43 == 0 &&
            world._12 == 0 && world._13 == 0 && world._21 == 0 && world._23 == 0 && world._31 == 0 && world._32 == 0;
        if (identity) reason = 7;
        else if (!layout_ok) reason = 0;
        else if (!texture_times_diffuse(s0[0], s0[1], s0[2]) || !alpha_ok || (s0[6] & 0xffff0000) != 0 || (s0[6] & 0xffff) != 0 || s0[7] != 0) reason = 1;
        else if (lighting == 0) reason = 3;
        else if (blend && (src != D3DBLEND_SRCALPHA || dst != D3DBLEND_INVSRCALPHA)) reason = 4;
        else if (alpha_test != 0 && alpha_func != D3DCMP_GREATEREQUAL && alpha_func != D3DCMP_GREATER) reason = 5;
        else if (rs(D3DRS_VERTEXBLEND) != 0 || rs(D3DRS_INDEXEDVERTEXBLENDENABLE) != 0 || std::fabs(projection._34) < 0.5f) reason = 7;
        if (reason >= 0)
        {
            Skip(reason);
            return false;
        }
        const UINT stride = 24 + (colour ? 4 : 0) + 8 * tex_count;
        const BoundsEntry* const b = Bounds(call, stride);
        if (b == nullptr)
        {
            ++g_stats.unbounded;
            return false;
        }

        D3DMATRIX inv_world{}, inv_view{};
        if (!Inverse(world, inv_world) || !Inverse(view, inv_view)) return false;
        const D3DMATRIX vp = Multiply(view, projection);
        float vc[kVsCount][4]{}, pc[kPsCount][4]{};
        std::memcpy(vc[0], &world, 64);
        std::memcpy(vc[4], &vp, 64);
        const float seconds = Seconds();
        vc[8][0] = inv_view._41;
        vc[8][1] = inv_view._42;
        vc[8][2] = inv_view._43;
        vc[8][3] = seconds;
        // The game's world: up is -z.
        const float up[3] = {0.0f, 0.0f, -1.0f};
        std::memcpy(vc[9], up, 12);
        // World up in object space, normalised.
        float ou[3] = {up[0] * inv_world._11 + up[1] * inv_world._21 + up[2] * inv_world._31,
            up[0] * inv_world._12 + up[1] * inv_world._22 + up[2] * inv_world._32,
            up[0] * inv_world._13 + up[1] * inv_world._23 + up[2] * inv_world._33};
        const float ol = std::sqrt(ou[0] * ou[0] + ou[1] * ou[1] + ou[2] * ou[2]);
        if (ol < 1e-6f) return false;
        for (float& v : ou) v /= ol;
        // Extent along up from the box corners; horizontal radius from the box half-size across up.
        float lo = 1e30f, hi = -1e30f;
        for (int c = 0; c < 8; ++c)
        {
            const float p[3] = {(c & 1) != 0 ? b->mx[0] : b->mn[0], (c & 2) != 0 ? b->mx[1] : b->mn[1], (c & 4) != 0 ? b->mx[2] : b->mn[2]};
            const float h = p[0] * ou[0] + p[1] * ou[1] + p[2] * ou[2];
            lo = std::min(lo, h);
            hi = std::max(hi, h);
        }
        const float height = std::max(hi - lo, 1.0f);
        const float half[3] = {(b->mx[0] - b->mn[0]) * 0.5f, (b->mx[1] - b->mn[1]) * 0.5f, (b->mx[2] - b->mn[2]) * 0.5f};
        float across = 0;
        for (int k = 0; k < 3; ++k) across += half[k] * std::sqrt(std::max(0.0f, 1 - ou[k] * ou[k]));
        across *= 0.5f;
        const bool leaves = kind == 1;
        const float crown_shape = 1.0f;
        float centre[3];
        for (int k = 0; k < 3; ++k) centre[k] = (b->mn[k] + b->mx[k]) * 0.5f;
        const float centre_along = centre[0] * ou[0] + centre[1] * ou[1] + centre[2] * ou[2];
        const float target_along = lo + height * (leaves ? 0.62f * crown_shape + 0.5f * (1 - crown_shape) : 0.5f);
        for (int k = 0; k < 3; ++k) centre[k] += ou[k] * (target_along - centre_along);
        const bool card = b->count <= 24;
        std::memcpy(vc[10], ou, 12);
        vc[10][3] = card ? 1.0f : 0.0f;
        std::memcpy(vc[11], centre, 12);
        vc[11][3] = std::max(across * 0.95f, 1.0f);
        vc[12][0] = std::max(height * (leaves ? 0.42f * crown_shape + 0.5f * (1 - crown_shape) : 0.5f), 1.0f);
        vc[12][1] = lo;
        vc[12][2] = height;
        vc[12][3] = static_cast<float>(kind);
        const DWORD fog_on = rs(D3DRS_FOGENABLE), fog_table = rs(D3DRS_FOGTABLEMODE);
        const DWORD mode = fog_table != 0 ? fog_table : rs(D3DRS_FOGVERTEXMODE);
        vc[13][0] = AsFloat(rs(D3DRS_FOGSTART));
        vc[13][1] = AsFloat(rs(D3DRS_FOGEND));
        vc[13][2] = AsFloat(rs(D3DRS_FOGDENSITY));
        vc[13][3] = fog_on != 0 ? static_cast<float>(mode) : 0.0f;
        // Wind: a breeze always, a storm bends the trees much harder. Atlantis
        // cards use their separate rigid-offset path; classic geometry keeps
        // its height-dependent motion in TREE_VS.
        Wind(s, leaves, true, vc[14], vc[15], vc[30]);
        vc[14][0] = rs(D3DRS_RANGEFOGENABLE) != 0 && fog_table == 0 ? 1.0f : 0.0f;
        D3DMATERIAL9 material{};
        d->GetMaterial(&material);
        const bool colour_vertex = colour && rs(D3DRS_COLORVERTEX) != 0;
        vc[16][0] = colour_vertex && rs(D3DRS_DIFFUSEMATERIALSOURCE) == D3DMCS_COLOR1 ? 1.0f : 0.0f;
        vc[16][1] = b->flat ? 1.0f : 0.0f;
        std::memcpy(vc[17], &material.Diffuse, 16);
        // Lights: the first directional is the sun, other directionals add to the
        // ambient, up to four point or spot lights are lit per vertex.
        float sun[3]{}, sun_colour[3]{}, ambient[3];
        bool has_sun = false;
        unsigned points = 0;
        Colour(ambient, rs(D3DRS_AMBIENT));
        const bool colour_ambient = colour_vertex && rs(D3DRS_AMBIENTMATERIALSOURCE) == D3DMCS_COLOR1;
        const float* const mat_ambient = colour_ambient ? &material.Diffuse.r : &material.Ambient.r;
        float light_ambient[3]{}, ff_ambient[3]{};
        unsigned directionals = 0;
        const LightView lv = Lights();
        for (int i = 0; i < lv.count; ++i)
        {
            if (!lv.on[i]) continue;
            const D3DLIGHT9& l = lv.lights[i];
            light_ambient[0] += l.Ambient.r;
            light_ambient[1] += l.Ambient.g;
            light_ambient[2] += l.Ambient.b;
            ff_ambient[0] += l.Ambient.r;
            ff_ambient[1] += l.Ambient.g;
            ff_ambient[2] += l.Ambient.b;
            if (l.Type == D3DLIGHT_DIRECTIONAL)
            {
                const float x = -l.Direction.x, y = -l.Direction.y, z = -l.Direction.z, len = std::sqrt(x * x + y * y + z * z);
                if (len < 1e-5f) continue;
                if (directionals < 4)
                {
                    // The fixed-function direction is not normalised by the runtime either.
                    float* const dl = vc[31 + directionals * 2];
                    dl[0] = x / len;
                    dl[1] = y / len;
                    dl[2] = z / len;
                    dl[4] = l.Diffuse.r;
                    dl[5] = l.Diffuse.g;
                    dl[6] = l.Diffuse.b;
                    ++directionals;
                }
                if (!has_sun)
                {
                    has_sun = true;
                    sun[0] = x / len;
                    sun[1] = y / len;
                    sun[2] = z / len;
                    sun_colour[0] = l.Diffuse.r;
                    sun_colour[1] = l.Diffuse.g;
                    sun_colour[2] = l.Diffuse.b;
                }
                else
                {
                    light_ambient[0] += l.Diffuse.r * 0.5f;
                    light_ambient[1] += l.Diffuse.g * 0.5f;
                    light_ambient[2] += l.Diffuse.b * 0.5f;
                }
            }
            else if (points < 4)
            {
                float* const lp = vc[18 + points * 3];
                lp[0] = l.Position.x;
                lp[1] = l.Position.y;
                lp[2] = l.Position.z;
                lp[3] = l.Range;
                lp[4] = l.Diffuse.r;
                lp[5] = l.Diffuse.g;
                lp[6] = l.Diffuse.b;
                lp[7] = 1;
                lp[8] = l.Attenuation0;
                lp[9] = l.Attenuation1;
                lp[10] = l.Attenuation2;
                ++points;
            }
        }
        {
            // The fixed-function ambient term for the bark (TREE_VS).
            float global[3];
            Colour(global, rs(D3DRS_AMBIENT));
            for (int k = 0; k < 3; ++k)
                vc[39][k] = (&material.Emissive.r)[k] + (global[k] + ff_ambient[k]) * (colour_ambient ? 1.0f : (&material.Ambient.r)[k]);
            vc[39][3] = rs(D3DRS_NORMALIZENORMALS) != 0 ? 1.0f : 0.0f;
            if (directionals == 0 && points == 0)
            {
                // The game's lights never pass through d3d_queue and GetLight
                // does not answer, yet its trunks get about 0.11 more white
                // light than emissive + ambient (measured against the original
                // in Mag Mell at noon: oak and birch within 2-5 %).
                // Scaled with the scene's ambient level (0.47 there), so night stays dark.
                const float level = (0.299f * global[0] + 0.587f * global[1] + 0.114f * global[2]) / 0.47f;
                for (int k = 0; k < 3; ++k) vc[39][k] += 0.11f * std::clamp(level, 0.0f, 1.5f);
            }
            vc[40][0] = colour_ambient ? 1.0f : 0.0f;
        }
        for (int k = 0; k < 3; ++k) ambient[k] = (ambient[k] + light_ambient[k]) * (colour_ambient ? 1.0f : mat_ambient[k]);
        vc[30][0] = detail_scale > 0 ? static_cast<float>(s1[6] & 0xffff) : 0.0f;

        std::memcpy(pc[0], sun, 12);
        pc[0][3] = has_sun ? 1.0f : 0.0f;
        std::memcpy(pc[1], sun_colour, 12);
        pc[1][3] = s.translucency;
        std::memcpy(pc[2], ambient, 12);
        pc[2][3] = 0.45f;  // wrap
        std::memcpy(pc[3], &material.Emissive, 12);
        pc[3][3] = 0.3f * s.shading;  // crown occlusion
        pc[4][0] = vc[8][0];
        pc[4][1] = vc[8][1];
        pc[4][2] = vc[8][2];
        pc[4][3] = seconds;
        std::memcpy(pc[5], up, 12);
        pc[5][3] = static_cast<float>(kind);
        Colour(pc[6], rs(D3DRS_FOGCOLOR));
        pc[6][3] = fog_on != 0 ? 1.0f : 0.0f;
        D3DSURFACE_DESC td{};
        {
            IDirect3DBaseTexture9* t{};
            d->GetTexture(0, &t);
            if (t != nullptr)
            {
                static_cast<IDirect3DTexture9*>(t)->GetLevelDesc(0, &td);
                t->Release();
            }
        }
        // Soft edges for alpha-tested leaves: blended at the edge, opaque inside.
        const bool smooth = alpha_test != 0 && s.smooth && (blend || opaque_blend || blend_on == 0);
        pc[7][0] = static_cast<float>(std::max(td.Width, 1u));
        pc[7][1] = static_cast<float>(std::max(td.Height, 1u));
        pc[7][2] = smooth ? 1.0f : 0.0f;
        pc[7][3] = alpha_test != 0 ? (alpha_ref & 255) / 255.0f : 0.0f;
        pc[8][0] = 0.18f * s.variety;
        pc[8][1] = 0.1f * s.variety;
        pc[8][2] = 0.12f * s.variety;
        pc[8][3] = 0.6f * s.shading;  // leaf relief
        pc[9][0] = 1.08f;
        pc[9][1] = 1.05f;
        pc[9][2] = 0.3f;
        pc[9][3] = card ? 0.4f : 0.24f;
        pc[10][0] = card ? 1.0f : 0.0f;
        pc[10][1] = b->flat ? 1.0f : 0.0f;
        pc[10][2] = s.shading;
        pc[10][3] = static_cast<float>(s.debug);
        pc[11][0] = 1.02f;
        pc[11][1] = 1.04f;
        pc[11][2] = 1.12f;
        pc[11][3] = 0.7f;  // ground bounce
        pc[12][0] = 0.05f;
        pc[12][1] = 1.0f;
        pc[12][2] = 0.22f;
        pc[12][3] = 1.0f;
        pc[13][0] = detail_scale;
        pc[13][1] = detail_alpha;
        pc[13][2] = Wetness();
        // Normals scaled by the world matrix and not renormalised light far brighter.
        pc[13][3] = rs(D3DRS_NORMALIZENORMALS) != 0 ? 1.0f : std::max(1.0f, std::sqrt(world._11 * world._11 + world._12 * world._12 + world._13 * world._13));

        // User clip planes: the game's are in world space, a vertex shader's in
        // clip space (game1127 keeps one on for the world's draws).
        const DWORD clip_mask = rs(D3DRS_CLIPPLANEENABLE) & 0x3F;
        float world_planes[6][4]{};
        if (clip_mask != 0)
        {
            D3DMATRIX inv_vp{};
            if (!Inverse(vp, inv_vp))
            {
                Skip(6);
                return false;
            }
            for (DWORD i = 0; i < 6; ++i)
            {
                if ((clip_mask & (1u << i)) == 0) continue;
                d->GetClipPlane(i, world_planes[i]);
            }
            inv_vp_ = inv_vp;
        }
        float saved_vs[kVsCount][4]{}, saved_ps[kPsCount][4]{};
        if (FAILED(d->GetVertexShaderConstantF(0, &saved_vs[0][0], kVsCount))) return false;
        IDirect3DVertexShader9* const bark = !leaves ? bark_vs[(colour ? 1 : 0) + (tex_count == 2 ? 2 : 0)] : nullptr;
        if (bark != nullptr)
        {
            // The game's own pixel stages, fog, blending and alpha test stay.
            vc[30][3] = 1.0f - 0.38f * pc[13][2];  // darker when wet
            std::memcpy(g_last_bark, vc[39], 16);
            std::memcpy(g_last_bark + 4, vc[31], 16);
            std::memcpy(g_last_bark + 8, vc[32], 16);
            for (DWORD i = 0; i < 6; ++i)
            {
                if ((clip_mask & (1u << i)) == 0) continue;
                const float* const w = world_planes[i];
                float c[4];
                for (int r = 0; r < 4; ++r) c[r] = inv_vp_.m[r][0] * w[0] + inv_vp_.m[r][1] * w[1] + inv_vp_.m[r][2] * w[2] + inv_vp_.m[r][3] * w[3];
                d3d_queue::SetExternalDraw(true);
                d->SetClipPlane(i, c);
                d3d_queue::SetExternalDraw(false);
            }
            d3d_queue::SetExternalDraw(true);
            d->SetVertexShaderConstantF(0, &vc[0][0], kVsCount);
            d->SetVertexShader(bark);
            d3d_queue::SetExternalDraw(false);
            d3d_queue::DrawUnfiltered(d, call);
            d3d_queue::SetExternalDraw(true);
            d->SetVertexShader(nullptr);
            d->SetVertexShaderConstantF(0, &saved_vs[0][0], kVsCount);
            for (DWORD i = 0; i < 6; ++i)
                if ((clip_mask & (1u << i)) != 0) d->SetClipPlane(i, world_planes[i]);
            d3d_queue::SetExternalDraw(false);
            ++g_stats.drawn;
            if (part) ++g_stats.parts;
            return true;
        }
        if (FAILED(d->GetPixelShaderConstantF(0, &saved_ps[0][0], kPsCount))) return false;
        IDirect3DPixelShader9* game_ps{};
        d->GetPixelShader(&game_ps);

        d3d_queue::SetExternalDraw(true);
        d->SetVertexShaderConstantF(0, &vc[0][0], kVsCount);
        d->SetPixelShaderConstantF(0, &pc[0][0], kPsCount);
        d->SetVertexShader(vs[(colour ? 1 : 0) + (tex_count == 2 ? 2 : 0)]);
        d->SetPixelShader(ps);
        d->SetRenderState(D3DRS_FOGENABLE, FALSE);
        for (DWORD i = 0; i < 6; ++i)
        {
            if ((clip_mask & (1u << i)) == 0) continue;
            const float* const w = world_planes[i];
            float c[4];
            // p_clip = inverse(VP) * p_world (column), so p_clip . x_clip = p_world . x_world.
            for (int r = 0; r < 4; ++r) c[r] = inv_vp_.m[r][0] * w[0] + inv_vp_.m[r][1] * w[1] + inv_vp_.m[r][2] * w[2] + inv_vp_.m[r][3] * w[3];
            d->SetClipPlane(i, c);
        }
        if (smooth)
        {
            // The test drops only clear pixels; the shader draws the anti-aliased threshold.
            d->SetRenderState(D3DRS_ALPHAREF, 8);
            if (!blend)
            {
                d->SetRenderState(D3DRS_ALPHABLENDENABLE, TRUE);
                d->SetRenderState(D3DRS_SRCBLEND, D3DBLEND_SRCALPHA);
                d->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA);
            }
        }
        d3d_queue::SetExternalDraw(false);
        d3d_queue::DrawUnfiltered(d, call);
        d3d_queue::SetExternalDraw(true);
        d->SetVertexShader(nullptr);
        d->SetPixelShader(game_ps);
        d->SetVertexShaderConstantF(0, &saved_vs[0][0], kVsCount);
        d->SetPixelShaderConstantF(0, &saved_ps[0][0], kPsCount);
        d->SetRenderState(D3DRS_FOGENABLE, fog_on);
        for (DWORD i = 0; i < 6; ++i)
            if ((clip_mask & (1u << i)) != 0) d->SetClipPlane(i, world_planes[i]);
        if (smooth)
        {
            d->SetRenderState(D3DRS_ALPHAREF, alpha_ref);
            if (!blend)
            {
                d->SetRenderState(D3DRS_ALPHABLENDENABLE, blend_on);
                d->SetRenderState(D3DRS_SRCBLEND, src);
                d->SetRenderState(D3DRS_DESTBLEND, dst);
            }
        }
        d3d_queue::SetExternalDraw(false);
        if (game_ps != nullptr) game_ps->Release();
        ++g_stats.drawn;
        if (part) ++g_stats.parts;
        return true;
    }
};

Renderer* g_renderer{};

bool Filter(IDirect3DDevice9* device, const d3d_queue::DrawCall& call)
{
    return g_renderer->Draw(device, call);
}

bool FilterRawDraw(IDirect3DDevice9* device, const d3d_queue::DrawCall& call)
{
    return g_renderer != nullptr && g_renderer->DrawRawDepthLeaves(device, call);
}

void Status()
{
    const Settings& s = g_settings;
    char line[400];
    std::snprintf(line, sizeof(line),
        "Trees %s: wind %.1f, branches %.1f, flutter %.1f, storm %.1f, translucency %.1f, shading %.1f, variety %.1f, soft edges %s. "
        "Drawn %u (%u parts by matrix), Atlantis leaf draws %u (fallback %u, offscreen %u, depth-only %u), grass draws %u, kept original %u (layout %u, stages %u/%u, unlit %u, blend %u, test %u, reflection %u, other %u), unbounded %u, textures checked %u.",
        s.enabled ? "on" : "off", s.wind, s.branches, s.flutter, s.storm, s.translucency, s.shading, s.variety, s.smooth ? "on" : "off",
        g_stats.drawn.load(), g_stats.parts.load(), g_stats.leaves.load(), g_stats.leaf_fallback.load(), g_stats.offscreen_leaves.load(), g_stats.depth_only_leaves.load(), g_stats.grass.load(), g_stats.skipped.load(), g_stats.reasons[0].load(), g_stats.reasons[1].load(), g_stats.reasons[2].load(),
        g_stats.reasons[3].load(), g_stats.reasons[4].load(), g_stats.reasons[5].load(), g_stats.reasons[6].load(), g_stats.reasons[7].load(),
        g_stats.unbounded.load(), g_stats.checks.load());
    chat::Print(line);
    // Debug: the lights d3d_queue saw and the last bark draw's light constants.
    const D3DLIGHT9* lights{};
    const BOOL* on{};
    const int n = d3d_queue::DeviceLights(&lights, &on);
    std::string text = "Lights:";
    for (int i = 0; i < n; ++i)
    {
        if (lights[i].Type == 0 && !on[i]) continue;
        char part[160];
        std::snprintf(part, sizeof(part), " %d%s t%d d%.2f,%.2f,%.2f a%.2f,%.2f,%.2f dir%.2f,%.2f,%.2f", i, on[i] ? "on" : "off", static_cast<int>(lights[i].Type),
            lights[i].Diffuse.r, lights[i].Diffuse.g, lights[i].Diffuse.b, lights[i].Ambient.r, lights[i].Ambient.g, lights[i].Ambient.b,
            lights[i].Direction.x, lights[i].Direction.y, lights[i].Direction.z);
        text += part;
    }
    char bark[200];
    std::snprintf(bark, sizeof(bark), " | bark amb %.2f,%.2f,%.2f dir0 %.2f,%.2f,%.2f col %.2f,%.2f,%.2f", g_last_bark[0], g_last_bark[1], g_last_bark[2],
        g_last_bark[4], g_last_bark[5], g_last_bark[6], g_last_bark[8], g_last_bark[9], g_last_bark[10]);
    chat::Print(text + bark);
}

void Command(const std::string& arguments)
{
    std::istringstream words(arguments);
    std::string first, second;
    words >> first >> second;
    for (char& c : first) c = static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
    for (char& c : second) c = static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
    if (first.empty() || first == "status")
    {
        Status();
        return;
    }
    if (first == "probe")
    {
        g_probe = 120;
        chat::Print("Logging the next 120 blended or alpha-tested textures to btmod.log.");
        return;
    }
    if (first == "reload")
    {
        g_reload = true;
        chat::Print("Tree shaders reload on the next tree drawn.");
        return;
    }
    bool ok = false;
    bool save = true;
    if (first == "on" || first == "off") ok = ApplySetting(g_settings, "enabled", first);
    else if (first == "try" && !second.empty())
    {
        // /treefx try <key> <value>: not saved.
        std::string value;
        words >> value;
        ok = ApplySetting(g_settings, second, value);
        save = false;
    }
    else if (!second.empty()) ok = ApplySetting(g_settings, first, second);
    if (!ok)
    {
        chat::Print("Usage: /treefx [on|off|status|reload], /treefx <wind|branches|flutter|storm|variety> <0..4>, "
                    "/treefx <translucency> <0..3>, /treefx shading <0..1>, /treefx soft-edges <on|off>, /treefx try <key> <value>");
        return;
    }
    Publish();
    if (save) SaveSettings();
    Status();
}

}  // namespace

bool Install(LogFunction log)
{
    g_log = log;
    LoadSettings();
    if (!std::filesystem::exists(GameFolder() / kSettingsFile)) SaveSettings();
    Publish();
    static Renderer renderer;
    g_renderer = &renderer;
    d3d_queue::SetDrawFilter(&Filter);
    d3d_queue::SetRawDrawFilter(&FilterRawDraw);
    chat::Install(log);
    chat::RegisterCommand("treefx", &Command);
    LogLine(g_settings.enabled ? L"installed (on)" : L"installed (off in btmod-trees.txt)");
    return true;
}
}  // namespace btmod::trees
