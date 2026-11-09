#include "btmod/stability.h"

#include "btmod/d3d_queue.h"
#include "btmod/game1127_symbols.generated.h"
#include "btmod/patch.h"

#include <windows.h>

#include <d3d9.h>
#include <emmintrin.h>

#include <algorithm>
#include <atomic>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <map>
#include <string>
#include <vector>

namespace btmod::stability
{
namespace
{
namespace sym = btmod::game1127::sym;

// The receive path has no length check. A frame is copied, in turn, into
// 0x10477b8 (0x810 bytes, 3 of them header), the packet record at 0x9d9eca
// (0x806 bytes) and a 2060 byte stack buffer in the caller, so the smallest of
// them sets the limit. Longer frames overwrote return addresses with packet
// bytes: stack cookie failures at 0x42825d and jumps to garbage addresses.
constexpr std::uint32_t kMaxPayload = 0x806;
constexpr std::uint32_t kStackBuffer = 2060;
constexpr std::uint32_t kRingSize = 0x20000;
constexpr std::uint32_t kRingMask = kRingSize - 1;

LogFunction g_log{};
void* g_frame_read{};
void* g_packet_read{};
void* g_udp_frame_read{};
void* g_hide_controls{};
void* g_present{};
std::atomic<std::uint32_t> g_udp_dropped{};
std::uint32_t g_udp_reported{};

void LogLine(const std::wstring& text)
{
    if (g_log != nullptr) g_log(text.c_str());
}

std::filesystem::path GameDirectory()
{
    wchar_t path[MAX_PATH]{};
    GetModuleFileNameW(GetModuleHandleW(L"game1127.dll"), path, MAX_PATH);
    return std::filesystem::path(path).parent_path();
}

struct Settings
{
    bool packet_guard{true};
    bool esc_guard{true};
    bool perf{false};
    int fps_cap{1000};  // 0: keep the client's own 125
    bool sse_math{true};
    bool geometry_fastpath{true};
    bool crowd_lod{true};
    bool lod_visible{false};
    bool bound_defer{true};
    bool d3d_thread{true};
    int crowd_cap{0};
    int impostor_distance{0};
    int impostor_refresh{4};
};

bool g_fast_geometry_hook{true};
bool g_wants_queue{true};
bool g_owns_present{};

Settings LoadSettings()
{
    Settings settings;
    std::ifstream file(GameDirectory() / L"btmod-stability.txt");
    std::string name, value;
    while (file >> name >> value)
    {
        const bool on = value == "on";
        if (name == "packet-guard") settings.packet_guard = on;
        else if (name == "esc-guard") settings.esc_guard = on;
        else if (name == "perf") settings.perf = on;
        else if (name == "sse-math") settings.sse_math = on;
        else if (name == "geometry-fastpath") settings.geometry_fastpath = on;
        else if (name == "crowd-lod") settings.crowd_lod = on;
        else if (name == "lod-visible") settings.lod_visible = on;
        else if (name == "bound-defer") settings.bound_defer = on;
        else if (name == "d3d-thread") settings.d3d_thread = on;
        else if (name == "crowd-cap") settings.crowd_cap = std::atoi(value.c_str());
        else if (name == "impostor-dist") settings.impostor_distance = std::atoi(value.c_str());
        else if (name == "impostor-refresh") settings.impostor_refresh = std::atoi(value.c_str());
        else if (name == "fps-cap") settings.fps_cap = std::atoi(value.c_str());
    }
    return settings;
}

void ReportDroppedFrame(std::uint32_t length, std::uint32_t opcode)
{
    wchar_t text[96]{};
    swprintf_s(text, L"dropped oversized TCP frame: %u bytes, opcode 0x%02X", length, opcode);
    LogLine(text);
}

// Takes frames longer than the client can hold off the receive ring whole, so
// the stream stays aligned (each frame is decrypted on its own).
int __cdecl FrameReadHook()
{
    using FrameRead = int(__cdecl*)();
    auto* const write_index = reinterpret_cast<volatile std::uint32_t*>(game::Address(sym::PacketRingWrite.va));
    auto* const read_index = reinterpret_cast<volatile std::uint32_t*>(game::Address(sym::PacketRingRead.va));
    auto* const consumed = reinterpret_cast<volatile std::uint32_t*>(game::Address(sym::PacketBytesConsumed.va));
    const auto* const ring = reinterpret_cast<const std::uint8_t*>(game::Address(sym::PacketRing.va));

    for (;;)
    {
        const std::uint32_t read = *read_index;
        const std::uint32_t available = (*write_index - read) & kRingMask;
        if (available < 2) break;
        const std::uint32_t length =
            (static_cast<std::uint32_t>(ring[read]) << 8) | ring[(read + 1) & kRingMask];
        if (length <= kMaxPayload) break;
        const std::uint32_t frame = length + 3;
        if (available < frame) return 0;  // wait for the rest, then drop it whole
        ReportDroppedFrame(length, ring[(read + 2) & kRingMask]);
        *read_index = (read + frame) & kRingMask;
        *consumed = *consumed + frame;
    }
    return reinterpret_cast<FrameRead>(g_frame_read)();
}

// Handlers walk counted lists and strings without checking the packet's end
// and can run off the stack (0x41df95). Zeros past the end stop those walks.
int __cdecl PacketReadHook(void* buffer, std::uint32_t* opcode, std::uint32_t* length,
    std::uint32_t* session, std::uint32_t* sequence)
{
    using PacketRead = int(__cdecl*)(void*, std::uint32_t*, std::uint32_t*, std::uint32_t*, std::uint32_t*);
    const int result = reinterpret_cast<PacketRead>(g_packet_read)(buffer, opcode, length, session, sequence);
    if (result != 0 && *length < kStackBuffer)
        std::memset(static_cast<std::uint8_t*>(buffer) + *length, 0, kStackBuffer - *length);
    return result;
}

void __cdecl CountUdpDrop()
{
    g_udp_dropped.fetch_add(1, std::memory_order_relaxed);
}

// UdpFrameRead: EAX datagram, [esp+4] offset. Returning 0 ends the datagram.
__declspec(naked) void UdpFrameStub()
{
    __asm
    {
        push ecx
        push edx
        mov ecx, dword ptr [esp + 0Ch]
        movzx edx, byte ptr [eax + ecx]
        shl edx, 8
        movzx ecx, byte ptr [eax + ecx + 1]
        or edx, ecx
        cmp edx, 806h  // kMaxPayload
        pop edx
        pop ecx
        ja drop
        jmp dword ptr [g_udp_frame_read]
    drop:
        call CountUdpDrop
        xor eax, eax
        ret
    }
}

// HideControls: ESI window. Esc at a pregame screen reaches it with the window
// pointer from [edi+0xC] still null (0x5b5f0f, reading 0xBC).
__declspec(naked) void HideControlsStub()
{
    __asm
    {
        test esi, esi
        jz skip
        jmp dword ptr [g_hide_controls]
    skip:
        ret
    }
}

// __alldiv stand-in at the world loop's frame time: game timers count down whole
// milliseconds, so the dropped remainder would slow them more the higher the
// frame rate. Carrying it keeps them exact.
std::uint32_t g_tick_carry{};

std::int64_t __stdcall FrameTimeDivide(std::uint32_t ticks_low, std::int32_t ticks_high, std::uint32_t, std::int32_t)
{
    const std::int64_t ticks = (static_cast<std::int64_t>(ticks_high) << 32) + ticks_low + g_tick_carry;
    g_tick_carry = static_cast<std::uint32_t>(ticks % 10);
    return ticks / 10;
}

// The scene graph update spends about a sixth of the frame in these small x87
// routines. Same results, packed SSE. A vector or last matrix row is built from
// three floats so nothing past the end of a caller's array is ever read.
float g_bound_epsilon{};
void* g_node_update_world{};
void* g_replaced_originals[4]{};  // unused: these functions are replaced whole

inline __m128 Load3(const float* v)
{
    return _mm_set_ps(0.0f, v[2], v[1], v[0]);
}

inline float Dot3(__m128 row, __m128 vector)
{
    const __m128 product = _mm_mul_ps(row, vector);
    const __m128 sum = _mm_add_ss(_mm_add_ss(product, _mm_shuffle_ps(product, product, 1)),
        _mm_shuffle_ps(product, product, 2));
    return _mm_cvtss_f32(sum);
}

void __fastcall BoundMergeSse(float* self, void*, const float* other)
{
    const float dx = self[0] - other[0];
    const float dy = self[1] - other[1];
    const float dz = self[2] - other[2];
    const float distance_squared = dx * dx + dy * dy + dz * dz;
    const float radius_difference = other[3] - self[3];
    const bool contained = distance_squared <= radius_difference * radius_difference;
    if (radius_difference < 0.0f)
    {
        if (contained) return;
    }
    else if (contained)
    {
        self[0] = other[0];
        self[1] = other[1];
        self[2] = other[2];
        self[3] = other[3];
        return;
    }
    const float distance = _mm_cvtss_f32(_mm_sqrt_ss(_mm_set_ss(distance_squared)));
    if (g_bound_epsilon < distance)
    {
        const float scale = (distance - radius_difference) / (distance + distance);
        self[0] = dx * scale + other[0];
        self[1] = dy * scale + other[1];
        self[2] = dz * scale + other[2];
    }
    self[3] = (distance + self[3] + other[3]) * 0.5f;
}

float* __fastcall MatrixMulVectorSse(const float* matrix, void*, float* out, const float* vector)
{
    const __m128 v = Load3(vector);
    const float x = Dot3(Load3(matrix), v);
    const float y = Dot3(Load3(matrix + 3), v);
    const float z = Dot3(Load3(matrix + 6), v);
    out[0] = x;
    out[1] = y;
    out[2] = z;
    return out;
}

float* __fastcall BoundTransformSse(float* self, void*, const float* bound, const float* transform)
{
    const __m128 v = Load3(bound);
    const float scale = transform[12];
    const float radius = bound[3] * scale;
    const float x = Dot3(Load3(transform), v) * scale + transform[9];
    const float y = Dot3(Load3(transform + 3), v) * scale + transform[10];
    const float z = Dot3(Load3(transform + 6), v) * scale + transform[11];
    self[0] = x;
    self[1] = y;
    self[2] = z;
    self[3] = radius;
    return self;
}

float* __fastcall TransformMulSse(const float* self, void*, float* out, const float* other)
{
    const __m128 row0 = Load3(other);
    const __m128 row1 = Load3(other + 3);
    const __m128 row2 = Load3(other + 6);
    const __m128 translation = Load3(other + 9);
    float result[13];
    for (int i = 0; i < 3; ++i)
    {
        const float* const a = self + i * 3;
        const __m128 row = _mm_add_ps(_mm_add_ps(_mm_mul_ps(_mm_set1_ps(a[0]), row0),
            _mm_mul_ps(_mm_set1_ps(a[1]), row1)), _mm_mul_ps(_mm_set1_ps(a[2]), row2));
        _mm_store_ss(&result[i * 3], row);
        _mm_store_ss(&result[i * 3 + 1], _mm_shuffle_ps(row, row, 1));
        _mm_store_ss(&result[i * 3 + 2], _mm_shuffle_ps(row, row, 2));
        result[9 + i] = Dot3(Load3(a), translation) * self[12] + self[9 + i];
    }
    result[12] = other[12] * self[12];
    std::memcpy(out, result, sizeof(result));
    return out;
}

void __fastcall NodeUpdateWorldSse(std::uint8_t* self)
{
    const auto* const parent = *reinterpret_cast<std::uint8_t**>(self + 0x24);
    if (parent == nullptr)
    {
        reinterpret_cast<void(__fastcall*)(std::uint8_t*)>(g_node_update_world)(self);
        return;
    }
    const auto* const local = reinterpret_cast<const float*>(self + 0x38);
    const auto* const parent_rotation = reinterpret_cast<const float*>(parent + 0x6C);
    auto* const world = reinterpret_cast<float*>(self + 0x6C);
    const float parent_scale = *reinterpret_cast<const float*>(parent + 0x9C);
    const float scale = local[12] * parent_scale;

    const __m128 row0 = Load3(local);
    const __m128 row1 = Load3(local + 3);
    const __m128 row2 = Load3(local + 6);
    const __m128 translation = Load3(local + 9);
    for (int i = 0; i < 3; ++i)
    {
        const float* const p = parent_rotation + i * 3;
        const __m128 row = _mm_add_ps(_mm_add_ps(_mm_mul_ps(_mm_set1_ps(p[0]), row0),
            _mm_mul_ps(_mm_set1_ps(p[1]), row1)), _mm_mul_ps(_mm_set1_ps(p[2]), row2));
        _mm_store_ss(&world[i * 3], row);
        _mm_store_ss(&world[i * 3 + 1], _mm_shuffle_ps(row, row, 1));
        _mm_store_ss(&world[i * 3 + 2], _mm_shuffle_ps(row, row, 2));
        world[9 + i] = Dot3(Load3(p), translation) * parent_scale + parent_rotation[9 + i];
    }
    world[12] = scale;

    void* const notified = *reinterpret_cast<void**>(self + 0xB0);
    if (notified != nullptr)
    {
        using Notify = void(__fastcall*)(void*);
        reinterpret_cast<Notify>((*reinterpret_cast<void***>(notified))[0x38 / sizeof(void*)])(notified);
    }
}

// Each object update ends by re-merging its parent's bounds from every child.
// Figures share a parent, so a crowd of N costs N * N merges per frame. Inside
// the object loop that work is put off for nodes with many children and done
// once per node at the end, giving the same bounds before anything draws.
constexpr std::uint32_t kDeferMinChildren = 24;
constexpr int kMaxDeferredNodes = 32;

struct DeferredNode
{
    void* node{};
    std::uintptr_t vtable{};
};

void* g_object_loop{};
void* g_node_update_upward{};
bool g_bounds_deferring{};
DeferredNode g_deferred_nodes[kMaxDeferredNodes]{};
int g_deferred_count{};
std::uint32_t g_upward_deferred{};

using NodeUpward = void(__fastcall*)(void*);

void __fastcall NodeUpdateUpwardHook(std::uint8_t* self)
{
    if (g_bounds_deferring && *reinterpret_cast<const std::uint32_t*>(self + 0xC0) >= kDeferMinChildren)
    {
        for (int i = 0; i < g_deferred_count; ++i)
        {
            if (g_deferred_nodes[i].node == self)
            {
                ++g_upward_deferred;
                return;
            }
        }
        if (g_deferred_count < kMaxDeferredNodes)
        {
            g_deferred_nodes[g_deferred_count++] = {self, *reinterpret_cast<const std::uintptr_t*>(self)};
            ++g_upward_deferred;
            return;
        }
    }
    reinterpret_cast<NodeUpward>(g_node_update_upward)(self);
}

void ReapplyHiddenFigures();

void __cdecl ObjectLoopHook(int world_state)
{
    g_bounds_deferring = true;
    reinterpret_cast<void(__cdecl*)(int)>(g_object_loop)(world_state);
    g_bounds_deferring = false;
    ReapplyHiddenFigures();
    for (int i = 0; i < g_deferred_count; ++i)
    {
        // Skip a node that was torn down during the loop.
        const DeferredNode& deferred = g_deferred_nodes[i];
        if (ReadOr<std::uintptr_t>(reinterpret_cast<std::uintptr_t>(deferred.node), 0) == deferred.vtable)
            reinterpret_cast<NodeUpward>(g_node_update_upward)(deferred.node);
    }
    g_deferred_count = 0;
}

// Crowd LOD. Updating every figure's skeleton every frame is about half the
// frame with 200+ NPCs. With many figures around, far ones update every 2nd to
// 4th frame, staggered by figure index. Skipped time is carried to the next
// update, so animations stay in step and only move less often.
constexpr int kMaxFigures = 0x5DC;
constexpr std::uint32_t kCrowdLodMinFigures = 40;
constexpr std::uint32_t kSkipTableSize = 2048;

// When each figure next updates. The position update runs before the animation
// call in the object loop, so both paths read the schedule rather than a
// per-frame decision.
struct SkipEntry
{
    const void* root{};
    std::uint32_t index{};
    std::uint32_t interval{1};
};

void* g_figure_advance{};
void* g_figure_update{};
float g_pending_seconds[kMaxFigures]{};
const void* g_seen_root[kMaxFigures]{};
SkipEntry g_skip_table[kSkipTableSize]{};
std::uint32_t g_last_stamp{};
std::uint32_t g_frame_number{};
std::uint32_t g_figures_this_frame{};
std::uint32_t g_figures_last_frame{};
int g_player_figure{};
float g_player_position[3]{};
bool g_have_player{};
std::uint32_t g_lod_advanced{};
std::uint32_t g_lod_skipped{};
std::uint32_t g_lod_updates{};
std::uint32_t g_lod_blocked{};
std::uint32_t g_lod_placed{};
std::uint32_t g_lod_place_skipped{};
int g_frame_count{};
int g_figure_object[kMaxFigures]{};
int g_figure_interval[kMaxFigures]{};
void* g_place_figure{};
constexpr int kCrowdedNear = 250;
constexpr int kOffscreenInterval = 8;
constexpr float kOffscreenMinDistanceSquared = 150.0f * 150.0f;
bool g_offscreen_lod{true};
bool g_crowd_lod_active{};
int g_live_near{};
int g_rate_factor{1};
// Skipping updates for figures in view buys frame rate in big crowds, but their
// animation and movement visibly step, even at a few frames' interval. Off by default.
bool g_lod_visible{};
float g_smoothed_frame_ms{16.0f};
// Distance tiers for the client's own LOD, 0 while there is no crowd.
int g_native_near{};
int g_native_mid{};
int g_native_far{};

const void* const* FigureRoots()
{
    return reinterpret_cast<const void* const*>(game::Address(sym::FigureRoots.va));
}

SkipEntry& SkipSlot(const void* root)
{
    // Nodes come from pools at regular spacing, so mix high bits in as well.
    const std::uintptr_t value = reinterpret_cast<std::uintptr_t>(root);
    return g_skip_table[((value >> 4) ^ (value >> 11) ^ (value >> 19)) & (kSkipTableSize - 1)];
}

void ReadPlayer()
{
    g_have_player = false;
    const std::uintptr_t state = ReadOr<std::uintptr_t>(game::Address(sym::WorldState.va), 0);
    if (state == 0) return;
    const int index = ReadOr<int>(state + 100, -1);
    if (index < 0) return;
    using ObjectByIndex = std::uint8_t*(__fastcall*)(int);
    const std::uint8_t* const object =
        reinterpret_cast<ObjectByIndex>(game::Address(sym::ObjectByIndex.va))(index);
    if (object == nullptr) return;
    const int figure = *reinterpret_cast<const std::int16_t*>(object + 0x1764);
    if (figure <= 0 || figure >= kMaxFigures) return;
    const auto* const root = static_cast<const std::uint8_t*>(FigureRoots()[figure]);
    if (root == nullptr) return;
    std::memcpy(g_player_position, root + 0x90, sizeof(g_player_position));
    g_player_figure = figure;
    g_have_player = true;
}

constexpr std::uint32_t kCrowdCapPeriod = 15;
void ApplyCrowdCap();

// The client runs its per-figure game logic at the same 2/3/4 frame intervals
// these hooks scale up. Keeping the two equal stops it working on poses that
// will not be shown.
bool g_native_intervals_patched{};
int g_applied_factor{1};

void ApplyNativeIntervals(int factor)
{
    if (!g_native_intervals_patched || factor == g_applied_factor) return;
    g_applied_factor = factor;
    const auto put = [](const CodeSymbol& symbol, int base, int scale) {
        const auto value = static_cast<std::uint8_t>(base * scale);
        WriteBytes(game::Address(symbol.va) + 1, &value, 1);
    };
    put(sym::NativeLodIntervalNear, 2, factor);
    put(sym::NativeLodIntervalMid, 3, factor);
    put(sym::NativeLodIntervalFar, 4, factor);
}

void BeginFigureFrame()
{
    const std::uint32_t stamp = ReadOr<std::uint32_t>(game::Address(sym::FrameStamp.va), 0);
    if (stamp == g_last_stamp) return;
    g_last_stamp = stamp;
    g_figures_last_frame = g_figures_this_frame;
    g_figures_this_frame = 0;
    ++g_frame_number;
    g_frame_count = ReadOr<int>(game::Address(sym::FrameCounter.va), 0);
    // Far animation keeps a steady rate as the frame rate climbs.
    const int frame_ms = ReadOr<std::int32_t>(game::Address(sym::FrameMs.va), 16);
    g_smoothed_frame_ms += (static_cast<float>(frame_ms) - g_smoothed_frame_ms) * 0.05f;
    g_rate_factor = g_smoothed_frame_ms < 6.5f ? 3 : g_smoothed_frame_ms < 13.0f ? 2 : 1;
    const bool visible_lod = g_lod_visible && g_figures_last_frame >= kCrowdLodMinFigures;
    ApplyNativeIntervals(visible_lod ? g_rate_factor : 1);
    ReadPlayer();
    if (g_frame_number % kCrowdCapPeriod == 0) ApplyCrowdCap();
    if (visible_lod)
    {
        const int crowded_near = g_live_near > 0 ? g_live_near : kCrowdedNear;
        g_native_near = g_figures_last_frame > 120 ? crowded_near : 500;
        g_native_mid = g_native_near * 2;
        g_native_far = g_native_near * 4;
    }
    else
    {
        g_native_near = g_native_mid = g_native_far = 0;
    }
}

// The client's own stagger, so its LOD and these hooks skip the same frames.
bool SkipNow(int object_index, int interval)
{
    return interval > 1 && (g_frame_count % interval) != (object_index % interval);
}

// Well outside any field of view the client can be set to: 75 degrees off the
// camera's axis, so a figure at the edge of the screen still counts as seen.
bool OutOfView(const float* position)
{
    const float* const camera = d3d_queue::Camera();
    if (camera == nullptr) return false;
    const float x = position[0] - camera[0];
    const float y = position[1] - camera[1];
    const float z = position[2] - camera[2];
    const float along = x * camera[3] + y * camera[4] + z * camera[5];
    return along < 0.0f || along * along < 0.067f * (x * x + y * y + z * z);
}

// Optional: past `crowd-cap` figures, the farthest stop being drawn at all. A
// figure on screen costs a fixed amount of the game thread's frame, so this is
// the one setting that buys frame rate in proportion to how much is hidden.
constexpr std::uint32_t kCullFlag = 1;
constexpr int kCullFlagOffset = 0x20;
int g_crowd_cap{};
void* g_hidden_roots[kMaxFigures]{};
std::vector<std::pair<float, int>> g_cap_order;

inline std::uint32_t& FigureFlags(const void* root)
{
    return *reinterpret_cast<std::uint32_t*>(static_cast<std::uint8_t*>(const_cast<void*>(root)) + kCullFlagOffset);
}

// Shows figures hidden here, unless the slot now holds some other node.
void ShowHiddenFigures()
{
    const void* const* const roots = FigureRoots();
    for (int i = 1; i < kMaxFigures; ++i)
    {
        if (g_hidden_roots[i] == nullptr) continue;
        if (roots[i] == g_hidden_roots[i]) FigureFlags(roots[i]) &= ~kCullFlag;
        g_hidden_roots[i] = nullptr;
    }
}

// The object loop rewrites a figure's flags, so this runs after it, before drawing.
void ReapplyHiddenFigures()
{
    if (g_crowd_cap <= 0) return;
    const void* const* const roots = FigureRoots();
    for (int i = 1; i < kMaxFigures; ++i)
        if (g_hidden_roots[i] != nullptr && roots[i] == g_hidden_roots[i]) FigureFlags(roots[i]) |= kCullFlag;
}

void ApplyCrowdCap()
{
    ShowHiddenFigures();
    if (g_crowd_cap <= 0 || !g_have_player) return;
    const void* const* const roots = FigureRoots();
    g_cap_order.clear();
    for (int i = 1; i < kMaxFigures; ++i)
    {
        const void* const root = roots[i];
        if (root == nullptr || i == g_player_figure || (FigureFlags(root) & kCullFlag) != 0) continue;
        const auto* const position = reinterpret_cast<const float*>(static_cast<const std::uint8_t*>(root) + 0x90);
        const float dx = position[0] - g_player_position[0];
        const float dy = position[1] - g_player_position[1];
        const float dz = position[2] - g_player_position[2];
        g_cap_order.emplace_back(dx * dx + dy * dy + dz * dz, i);
    }
    if (static_cast<int>(g_cap_order.size()) <= g_crowd_cap) return;
    std::nth_element(g_cap_order.begin(), g_cap_order.begin() + g_crowd_cap, g_cap_order.end());
    for (std::size_t i = static_cast<std::size_t>(g_crowd_cap); i < g_cap_order.size(); ++i)
    {
        const int figure = g_cap_order[i].second;
        g_hidden_roots[figure] = const_cast<void*>(roots[figure]);
        FigureFlags(roots[figure]) |= kCullFlag;
    }
}

// How many frames apart this figure's skeleton updates.
int FigureInterval(int index, const void* root)
{
    if (!g_have_player || index == g_player_figure || g_figures_last_frame < kCrowdLodMinFigures) return 1;
    if (g_hidden_roots[index] == root) return kOffscreenInterval;
    const auto* const position = reinterpret_cast<const float*>(static_cast<const std::uint8_t*>(root) + 0x90);
    const float dx = position[0] - g_player_position[0];
    const float dy = position[1] - g_player_position[1];
    const float dz = position[2] - g_player_position[2];
    const float distance_squared = dx * dx + dy * dy + dz * dz;
    if (!g_lod_visible)
        return g_offscreen_lod && distance_squared > kOffscreenMinDistanceSquared && OutOfView(position) ? kOffscreenInterval : 1;
    const float near_distance = static_cast<float>(g_native_near);
    const float near_squared = near_distance * near_distance;
    // Multiples of the client's own 2/3/4, so these frames are a subset of its.
    const int tier = distance_squared < near_squared ? 1
        : distance_squared < near_squared * 4.0f ? 2
        : distance_squared < near_squared * 16.0f ? 3 : 4;
    if (g_offscreen_lod && distance_squared > kOffscreenMinDistanceSquared && OutOfView(position))
        return tier == 1 ? kOffscreenInterval : tier * g_rate_factor * 2;
    return tier == 1 ? 1 : tier * g_rate_factor;
}

// False: skip this figure this frame, its time is kept for the next update.
int __cdecl ShouldAdvanceFigure(int index, float* seconds)
{
    if (index <= 0 || index >= kMaxFigures) return 1;
    BeginFigureFrame();
    const void* const root = FigureRoots()[index];
    if (root == nullptr) return 1;
    ++g_figures_this_frame;
    if (g_seen_root[index] != root)
    {
        g_seen_root[index] = root;
        g_pending_seconds[index] = 0.0f;
    }
    const int interval = FigureInterval(index, root);
    SkipEntry& slot = SkipSlot(root);
    slot.root = root;
    slot.index = static_cast<std::uint32_t>(index);
    slot.interval = static_cast<std::uint32_t>(interval);
    g_figure_interval[index] = interval;
    if (!SkipNow(g_figure_object[index], interval))
    {
        *seconds += g_pending_seconds[index];
        g_pending_seconds[index] = 0.0f;
        ++g_lod_advanced;
        return 1;
    }
    g_pending_seconds[index] += *seconds;
    ++g_lod_skipped;
    return 0;
}

// The call site: EAX figure index, one float on the stack, caller cleans.
__declspec(naked) void FigureAdvanceStub()
{
    __asm
    {
        push eax
        lea edx, [esp + 8]
        push edx
        push eax
        call ShouldAdvanceFigure
        add esp, 8
        mov ecx, eax
        pop eax
        test ecx, ecx
        jz skip
        jmp dword ptr [g_figure_advance]
    skip:
        ret
    }
}

void __cdecl NoteObject(const std::uint8_t* object, int object_index)
{
    BeginFigureFrame();
    const int figure = *reinterpret_cast<const std::int16_t*>(object + 0x1764);
    if (figure > 0 && figure < kMaxFigures) g_figure_object[figure] = object_index;
}

// Inside FUN_0042d398, with the tiers in EBX/EAX/ECX and the object in EDI.
// Its fps tests run from highest to lowest, so only the weakest tier ever
// applied, and that starts at 4500 units: a crowd nearby never used this LOD.
__declspec(naked) void NativeLodStub()
{
    __asm
    {
        pushad
        push dword ptr [ebp + 8]
        push edi
        call NoteObject
        add esp, 8
        popad
        cmp dword ptr [g_native_near], 0
        je keep
        mov ebx, dword ptr [g_native_near]
        mov eax, dword ptr [g_native_mid]
        mov ecx, dword ptr [g_native_far]
    keep:
        cmp byte ptr [edi + 0C46h], 0
        ret
    }
}

int __cdecl ShouldPlaceFigure(int object_index)
{
    using ObjectByIndex = std::uint8_t*(__fastcall*)(int);
    BeginFigureFrame();
    const std::uint8_t* const object =
        reinterpret_cast<ObjectByIndex>(game::Address(sym::ObjectByIndex.va))(object_index);
    if (object == nullptr) return 1;
    const int figure = *reinterpret_cast<const std::int16_t*>(object + 0x1764);
    if (figure <= 0 || figure >= kMaxFigures) return 1;
    const void* const root = FigureRoots()[figure];
    if (root == nullptr) return 1;
    if (g_seen_root[figure] == root && SkipNow(object_index, g_figure_interval[figure]))
    {
        ++g_lod_place_skipped;
        return 0;
    }
    ++g_lod_placed;
    return 1;
}

// PlaceFigure's entry: object index first on the stack, caller cleans.
__declspec(naked) void PlaceFigureStub()
{
    __asm
    {
        mov eax, dword ptr [esp + 4]
        push eax
        call ShouldPlaceFigure
        add esp, 4
        test eax, eax
        jz skip
        jmp dword ptr [g_place_figure]
    skip:
        ret
    }
}

void __fastcall FigureUpdateHook(std::uint8_t* self, void*, float time, int force)
{
    BeginFigureFrame();
    const SkipEntry& slot = SkipSlot(self);
    // +0xED asks for an update whatever the animation is doing.
    if (slot.root == self && SkipNow(g_figure_object[slot.index], static_cast<int>(slot.interval)) &&
        time == 0.0f && self[0xED] == 0)
    {
        ++g_lod_blocked;
        return;
    }
    ++g_lod_updates;
    reinterpret_cast<void(__fastcall*)(std::uint8_t*, void*, float, int)>(g_figure_update)(self, nullptr, time, force);
}

// Direct3D call counts for btmod-perf.log; only hooked when perf is on.
struct D3dCounts
{
    std::uint32_t draws{};
    std::uint32_t draw_triangles{};
    std::uint32_t vs_constants{};
    std::uint32_t transforms{};
    std::uint32_t render_states{};
    std::uint32_t render_targets{};
    std::uint32_t vertex_shaders{};
    std::uint32_t streams{};
    std::uint32_t offscreen_draws{};
    std::uint32_t offscreen_triangles{};
};

bool g_offscreen_target{};
bool g_reported_device{};

D3dCounts g_d3d{};
void* g_d3d_draw{};
void* g_d3d_vs_constants{};
void* g_d3d_transform{};
void* g_d3d_render_state{};
void* g_d3d_render_target{};
void* g_d3d_vertex_shader{};
void* g_d3d_stream{};

HRESULT __stdcall CountDraw(IDirect3DDevice9* device, D3DPRIMITIVETYPE type, INT base, UINT min, UINT count, UINT start, UINT primitives)
{
    ++g_d3d.draws;
    g_d3d.draw_triangles += primitives;
    if (g_offscreen_target)
    {
        ++g_d3d.offscreen_draws;
        g_d3d.offscreen_triangles += primitives;
    }
    return reinterpret_cast<HRESULT(__stdcall*)(IDirect3DDevice9*, D3DPRIMITIVETYPE, INT, UINT, UINT, UINT, UINT)>(g_d3d_draw)(device, type, base, min, count, start, primitives);
}

HRESULT __stdcall CountVsConstants(IDirect3DDevice9* device, UINT start, const float* data, UINT count)
{
    g_d3d.vs_constants += count;
    return reinterpret_cast<HRESULT(__stdcall*)(IDirect3DDevice9*, UINT, const float*, UINT)>(g_d3d_vs_constants)(device, start, data, count);
}

HRESULT __stdcall CountTransform(IDirect3DDevice9* device, D3DTRANSFORMSTATETYPE state, const D3DMATRIX* matrix)
{
    ++g_d3d.transforms;
    return reinterpret_cast<HRESULT(__stdcall*)(IDirect3DDevice9*, D3DTRANSFORMSTATETYPE, const D3DMATRIX*)>(g_d3d_transform)(device, state, matrix);
}

HRESULT __stdcall CountRenderState(IDirect3DDevice9* device, D3DRENDERSTATETYPE state, DWORD value)
{
    ++g_d3d.render_states;
    return reinterpret_cast<HRESULT(__stdcall*)(IDirect3DDevice9*, D3DRENDERSTATETYPE, DWORD)>(g_d3d_render_state)(device, state, value);
}

HRESULT __stdcall CountRenderTarget(IDirect3DDevice9* device, DWORD index, IDirect3DSurface9* surface)
{
    ++g_d3d.render_targets;
    if (index == 0 && surface != nullptr)
    {
        D3DSURFACE_DESC description{};
        g_offscreen_target = SUCCEEDED(surface->GetDesc(&description)) && description.Width <= 2048 && description.Height <= 2048;
    }
    return reinterpret_cast<HRESULT(__stdcall*)(IDirect3DDevice9*, DWORD, IDirect3DSurface9*)>(g_d3d_render_target)(device, index, surface);
}

HRESULT __stdcall CountVertexShader(IDirect3DDevice9* device, IDirect3DVertexShader9* shader)
{
    ++g_d3d.vertex_shaders;
    return reinterpret_cast<HRESULT(__stdcall*)(IDirect3DDevice9*, IDirect3DVertexShader9*)>(g_d3d_vertex_shader)(device, shader);
}

HRESULT __stdcall CountStream(IDirect3DDevice9* device, UINT stream, IDirect3DVertexBuffer9* buffer, UINT offset, UINT stride)
{
    ++g_d3d.streams;
    return reinterpret_cast<HRESULT(__stdcall*)(IDirect3DDevice9*, UINT, IDirect3DVertexBuffer9*, UINT, UINT)>(g_d3d_stream)(device, stream, buffer, offset, stride);
}

// Frame-time statistics, one line per window, in btmod-perf.log.
class FrameStats
{
public:
    void OnFrame()
    {
        LARGE_INTEGER now;
        QueryPerformanceCounter(&now);
        if (last_ != 0)
        {
            samples_.push_back(static_cast<float>((now.QuadPart - last_) * 1000.0 / frequency_));
            total_ms_ += samples_.back();
            game_ms_ += ReadOr<std::int32_t>(game::Address(sym::FrameMs.va), 0);
        }
        else
        {
            LARGE_INTEGER frequency;
            QueryPerformanceFrequency(&frequency);
            frequency_ = static_cast<double>(frequency.QuadPart);
        }
        last_ = now.QuadPart;
        if (total_ms_ >= kWindowMs) Flush();
    }

private:
    static constexpr double kWindowMs = 5000.0;

    float Percentile(double fraction) const
    {
        return samples_[static_cast<std::size_t>(fraction * static_cast<double>(samples_.size() - 1))];
    }

    void Flush()
    {
        std::sort(samples_.begin(), samples_.end());
        char line[900]{};
        const d3d_queue::Counters queue = d3d_queue::TakeCounters();
        g_d3d.draws += queue.draws;
        g_d3d.draw_triangles += queue.triangles;
        sprintf_s(line, "pid=%lu live=%d syncs=%u waited=%u frames=%zu fps=%.1f p50=%.2f p95=%.2f p99=%.2f max=%.2f clock=%.4f advanced=%u skipped=%u updates=%u blocked=%u deferred=%u draws=%u tris=%u vsc=%u tf=%u rs=%u rt=%u vs=%u ss=%u offdraws=%u offtris=%u placed=%u noplace=%u\n",
            GetCurrentProcessId(), d3d_queue::Enabled() ? 1 : 0, queue.syncs, queue.waited_syncs, samples_.size(), samples_.size() * 1000.0 / total_ms_,
            Percentile(0.50), Percentile(0.95), Percentile(0.99), samples_.back(), game_ms_ / total_ms_,
            g_lod_advanced, g_lod_skipped, g_lod_updates, g_lod_blocked, g_upward_deferred,
            g_d3d.draws, g_d3d.draw_triangles, g_d3d.vs_constants, g_d3d.transforms, g_d3d.render_states,
            g_d3d.render_targets, g_d3d.vertex_shaders, g_d3d.streams, g_d3d.offscreen_draws, g_d3d.offscreen_triangles, g_lod_placed, g_lod_place_skipped);
        g_lod_placed = g_lod_place_skipped = 0;
        g_d3d = {};
        g_lod_advanced = g_lod_skipped = g_lod_updates = g_lod_blocked = g_upward_deferred = 0;
        std::ofstream(GameDirectory() / L"btmod-perf.log", std::ios::app) << line;
        samples_.clear();
        total_ms_ = 0.0;
        game_ms_ = 0.0;
        ApplyLiveSwitches();
    }

    // A benchmark can flip features between windows, in the same scene.
    static void ApplyLiveSwitches()
    {
        std::ifstream file(GameDirectory() / L"btmod-live.txt");
        std::string name, value;
        while (file >> name >> value)
        {
            if (name == "d3d-thread") d3d_queue::SetEnabled(value == "on");
            else if (name == "lod-near") g_live_near = std::atoi(value.c_str());
            else if (name == "lod-visible") g_lod_visible = value == "on";
            else if (name == "offscreen-lod") g_offscreen_lod = value == "on";
            else if (name == "crowd-cap") g_crowd_cap = std::atoi(value.c_str());
            else if (name == "impostor-dist") d3d_queue::SetImpostors(std::atoi(value.c_str()), -1);
            else if (name == "impostor-refresh") d3d_queue::SetImpostors(-1, std::atoi(value.c_str()));
        }
    }

    std::vector<float> samples_;
    double total_ms_{};
    double game_ms_{};
    double frequency_{1.0};
    std::int64_t last_{};
};

FrameStats g_frame_stats;

HRESULT __stdcall PresentHook(IDirect3DDevice9* device, const RECT* source, const RECT* destination,
    HWND window, const RGNDATA* dirty)
{
    using Present = HRESULT(__stdcall*)(IDirect3DDevice9*, const RECT*, const RECT*, HWND, const RGNDATA*);
    d3d_queue::BeforePresent(device);
    const HRESULT result = reinterpret_cast<Present>(g_present)(device, source, destination, window, dirty);
    g_frame_stats.OnFrame();
    if (!g_reported_device)
    {
        g_reported_device = true;
        D3DDEVICE_CREATION_PARAMETERS parameters{};
        device->GetCreationParameters(&parameters);
        D3DCAPS9 caps{};
        device->GetDeviceCaps(&caps);
        wchar_t text[160]{};
        swprintf_s(text, L"[stability] device flags 0x%X, software vp now %d, vs %X, max constants %u",
            parameters.BehaviorFlags, device->GetSoftwareVertexProcessing(), caps.VertexShaderVersion, caps.MaxVertexShaderConst);
        LogLine(text);
    }
    const std::uint32_t dropped = g_udp_dropped.load(std::memory_order_relaxed);
    if (dropped != g_udp_reported)
    {
        g_udp_reported = dropped;
        LogLine(L"dropped oversized UDP frames: " + std::to_wstring(dropped));
    }
    return result;
}
}  // namespace

namespace
{
// Perf only: where a fault happened, for runs that exit without a crash report.
LONG CALLBACK LogFault(EXCEPTION_POINTERS* info)
{
    if (info->ExceptionRecord->ExceptionCode != EXCEPTION_ACCESS_VIOLATION) return EXCEPTION_CONTINUE_SEARCH;
    static std::atomic<int> reported{};
    if (reported.fetch_add(1) >= 3) return EXCEPTION_CONTINUE_SEARCH;
    char line[1024]{};
    int used = sprintf_s(line, "fault pid=%lu thread=%lu eip=%08lx addr=%08lx stack:", GetCurrentProcessId(), GetCurrentThreadId(),
        info->ContextRecord->Eip, static_cast<unsigned long>(info->ExceptionRecord->ExceptionInformation[1]));
    const auto* const stack = reinterpret_cast<const std::uint32_t*>(info->ContextRecord->Esp);
    for (int i = 0; i < 48; ++i) used += sprintf_s(line + used, sizeof(line) - used, " %08x", stack[i]);
    std::ofstream(GameDirectory() / L"btmod-faults.log", std::ios::app) << line << "\n";
    return EXCEPTION_CONTINUE_SEARCH;
}
}  // namespace

int FigureUpdateState(int index)
{
    if (!g_crowd_lod_active || index <= 0 || index >= kMaxFigures || g_seen_root[index] == nullptr ||
        g_figures_last_frame < kCrowdLodMinFigures) return -1;
    return SkipNow(g_figure_object[index], g_figure_interval[index]) ? 0 : 1;
}

int PlayerFigure()
{
    return g_have_player ? g_player_figure : 0;
}

bool WantsD3dQueue()
{
    return g_wants_queue;
}

bool OwnsPresent()
{
    return g_owns_present;
}

bool FastGeometryHook()
{
    return g_fast_geometry_hook;
}

bool Install(LogFunction log, void** device_vtable)
{
    g_log = log;
    const Settings settings = LoadSettings();
    g_fast_geometry_hook = settings.geometry_fastpath;
    g_wants_queue = settings.d3d_thread && device_vtable != nullptr;
    g_owns_present = settings.perf && device_vtable != nullptr;
    g_crowd_cap = settings.crowd_cap;
    d3d_queue::SetImpostors(settings.impostor_distance, settings.impostor_refresh);
    bool ok = true;

    if (settings.packet_guard)
    {
        static Patcher patcher("stability-packets", log);
        patcher.Hook(sym::PacketFrameRead, &FrameReadHook, &g_frame_read);
        patcher.Hook(sym::PacketRead, &PacketReadHook, &g_packet_read);
        patcher.Hook(sym::UdpFrameRead, &UdpFrameStub, &g_udp_frame_read);
        ok = patcher.Commit() && ok;
    }
    if (settings.esc_guard)
    {
        static Patcher patcher("stability-esc", log);
        patcher.Hook(sym::HideControls, &HideControlsStub, &g_hide_controls);
        ok = patcher.Commit() && ok;
    }
    if (settings.bound_defer)
    {
        static Patcher patcher("stability-bounds", log);
        patcher.Hook(sym::ObjectLoop, &ObjectLoopHook, &g_object_loop);
        patcher.Hook(sym::NodeUpdateUpward, &NodeUpdateUpwardHook, &g_node_update_upward);
        ok = patcher.Commit() && ok;
    }
    g_crowd_lod_active = settings.crowd_lod;
    g_lod_visible = settings.lod_visible;
    if (settings.crowd_lod)
    {
        g_figure_advance = reinterpret_cast<void*>(game::Address(sym::FigureAdvanceCall.target));
        static Patcher patcher("stability-crowd", log);
        patcher.RedirectCall(sym::FigureAdvanceCall, reinterpret_cast<const void*>(&FigureAdvanceStub));
        patcher.Hook(sym::FigureUpdate, &FigureUpdateHook, &g_figure_update);
        patcher.CallFrom(sym::NativeLodThresholds, reinterpret_cast<const void*>(&NativeLodStub));
        patcher.Hook(sym::PlaceFigure, &PlaceFigureStub, &g_place_figure);
        patcher.Write(sym::NativeLodIntervalNear, {0x6A, 0x02});
        patcher.Write(sym::NativeLodIntervalMid, {0x6A, 0x03});
        patcher.Write(sym::NativeLodIntervalFar, {0x6A, 0x04});
        g_native_intervals_patched = patcher.Commit();
        ok = g_native_intervals_patched && ok;
    }
    if (settings.sse_math)
    {
        g_bound_epsilon = ReadOr<float>(game::Address(sym::BoundEpsilon.va), 1e-6f);
        static Patcher patcher("stability-sse", log);
        patcher.Hook(sym::BoundMerge, &BoundMergeSse, &g_replaced_originals[0]);
        patcher.Hook(sym::BoundTransform, &BoundTransformSse, &g_replaced_originals[1]);
        patcher.Hook(sym::NodeUpdateWorld, &NodeUpdateWorldSse, &g_node_update_world);
        patcher.Hook(sym::MatrixMulVector, &MatrixMulVectorSse, &g_replaced_originals[2]);
        patcher.Hook(sym::TransformMul, &TransformMulSse, &g_replaced_originals[3]);
        ok = patcher.Commit() && ok;
    }
    if (settings.fps_cap > 0)
    {
        static Patcher patcher("stability-fps", log);
        patcher.Write(sym::WorldFrameFloor, {0x83, 0xF9, 0x01});
        patcher.RedirectCall(sym::WorldFrameDivide, reinterpret_cast<const void*>(&FrameTimeDivide));
        if (patcher.Commit())
        {
            const std::uint32_t rate = static_cast<std::uint32_t>(settings.fps_cap);
            ok = WriteBytes(game::Address(sym::FrameRate.va), &rate, sizeof(rate)) && ok;
        }
        else
        {
            ok = false;
        }
    }
    if (settings.perf && device_vtable != nullptr)
    {
        AddVectoredExceptionHandler(1, &LogFault);
        static Patcher patcher("stability-perf", log);
        patcher.HookExternal("IDirect3DDevice9::Present", device_vtable[17], &PresentHook, &g_present);
        if (!settings.d3d_thread)
        {
            patcher.HookExternal("IDirect3DDevice9::DrawIndexedPrimitive", device_vtable[82], &CountDraw, &g_d3d_draw);
            patcher.HookExternal("IDirect3DDevice9::SetVertexShaderConstantF", device_vtable[94], &CountVsConstants, &g_d3d_vs_constants);
            patcher.HookExternal("IDirect3DDevice9::SetTransform", device_vtable[44], &CountTransform, &g_d3d_transform);
            patcher.HookExternal("IDirect3DDevice9::SetRenderState", device_vtable[57], &CountRenderState, &g_d3d_render_state);
            patcher.HookExternal("IDirect3DDevice9::SetRenderTarget", device_vtable[37], &CountRenderTarget, &g_d3d_render_target);
            patcher.HookExternal("IDirect3DDevice9::SetVertexShader", device_vtable[92], &CountVertexShader, &g_d3d_vertex_shader);
            patcher.HookExternal("IDirect3DDevice9::SetStreamSource", device_vtable[100], &CountStream, &g_d3d_stream);
        }
        ok = patcher.Commit() && ok;
    }
    LogLine(std::wstring(L"[stability] packet-guard ") + (settings.packet_guard ? L"on" : L"off") +
        L", esc-guard " + (settings.esc_guard ? L"on" : L"off") + L", perf " + (settings.perf ? L"on" : L"off") +
        L", fps-cap " + std::to_wstring(settings.fps_cap) + L", sse-math " + (settings.sse_math ? L"on" : L"off"));
    return ok;
}
}  // namespace btmod::stability
