#include "btmod/stability.h"
#include "btmod/probe.h"

#include "btmod/d3d_queue.h"
#include "btmod/game1127_symbols.generated.h"
#include "btmod/patch.h"

#include <windows.h>

#include <d3d9.h>
#include <emmintrin.h>

#include <algorithm>
#include <cmath>
#include <atomic>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <map>
#include <string>
#include <unordered_map>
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
void* g_packet_pump{};
void* g_net_timer{};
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
    bool linkdead_guard{true};
    bool esc_guard{true};
    bool perf{false};
    int fps_cap{1000};  // 0: keep the client's own 125
    bool sse_math{true};
    bool geometry_fastpath{true};
    bool crowd_lod{true};
    bool lod_visible{false};
    bool bound_defer{true};
    bool place_defer{true};
    int figure_threads{-1};
    bool bone_palettes{true};
    bool props_skip{false};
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
        else if (name == "linkdead-guard") settings.linkdead_guard = on;
        else if (name == "esc-guard") settings.esc_guard = on;
        else if (name == "perf") settings.perf = on;
        else if (name == "sse-math") settings.sse_math = on;
        else if (name == "geometry-fastpath") settings.geometry_fastpath = on;
        else if (name == "crowd-lod") settings.crowd_lod = on;
        else if (name == "lod-visible") settings.lod_visible = on;
        else if (name == "bound-defer") settings.bound_defer = on;
        else if (name == "place-defer") settings.place_defer = on;
        else if (name == "figure-threads") settings.figure_threads = std::atoi(value.c_str());
        else if (name == "bone-palettes") settings.bone_palettes = on;
        else if (name == "props-skip") settings.props_skip = on;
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

// Link-dead watchdog. Timer 10 (every 5 s) calls the client link-dead when the
// last frame it took off the receive ring (0x10477a0) is 15 s old. That clock
// also runs while the client itself is not reading: a long frame (shader
// compiles, a suspended or swapped-out process, a slow disk right after world
// entry) leaves the server's packets waiting in the socket, the first message
// pump after it dispatches WM_TIMER before the ring is drained, and the client
// leaves the world: it sends 0xAC, stops sending positions (0xA9) but keeps
// pinging, so the server drops it for "Position update timeout". Only time the
// client spent pumping counts here: a gap between pumps longer than kPumpStall
// moves the last-frame tick forward by that gap.
constexpr DWORD kPumpStall = 1000;
DWORD g_pump_done{};        // GetTickCount when PacketPump last returned
DWORD g_stall_logged{};

int __cdecl PacketPumpHook()
{
    const int result = reinterpret_cast<sym::PacketPumpFn>(g_packet_pump)();
    g_pump_done = GetTickCount();
    return result;
}

void __cdecl NetTimerHook(int timer_id)
{
    if (timer_id == 10 && g_pump_done != 0)
    {
        const DWORD now = GetTickCount();
        const DWORD gap = now - g_pump_done;
        auto* const last_packet = reinterpret_cast<volatile DWORD*>(game::Address(sym::LastPacketTick.va));
        const DWORD last = *last_packet;
        if (gap > kPumpStall && last != 0)
        {
            const DWORD moved = static_cast<std::int32_t>(now - (last + gap)) < 0 ? now : last + gap;
            *last_packet = moved;
            g_pump_done = now;  // this stretch is accounted for
            if (now - last > 14999 && now - g_stall_logged > 60000)
            {
                g_stall_logged = now;
                wchar_t text[160]{};
                swprintf_s(text, L"[stability] link-dead check held: no packets read for %lu ms, %lu ms of it a client stall",
                    static_cast<unsigned long>(now - last), static_cast<unsigned long>(gap));
                LogLine(text);
            }
        }
    }
    reinterpret_cast<sym::NetTimerFn>(g_net_timer)(timer_id);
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
void* g_replaced_originals[4]{};
void* g_replaced_pixels{};
void* g_replaced_lookup{};  // unused: these functions are replaced whole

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

// Set on the game thread and the workers while figure jobs run in parallel.
thread_local bool t_parallel{};
thread_local std::vector<void*>* t_notified{};
// Once one listener of a figure job waits for the game thread, the rest of
// that job's listeners wait too: a child's centre reads its parent's.
thread_local bool t_listeners_deferred{};
// Nodes a figure job's world update reached: a change means something was
// attached or removed under the figure.
thread_local std::uint32_t t_job_nodes{};

// Every figure node's world-change listener is one class (method 0x6f7810):
// its world centre is the parent's world rotation times its local centre plus
// the parent listener's world centre. The game reads the parent listener
// through a counted pointer, which races between threads, so workers do the
// same sums here without the count. Listeners with a bounding volume
// (+0x2C) or another class still go to the game thread.
thread_local std::vector<std::uint8_t*>* t_listener_samples{};
bool g_check_listeners{};  // perf runs: compare a sample with the game's own code
std::uint32_t g_listener_checked{};
std::uint32_t g_replay_listeners{};
std::uint32_t g_replay_controllers{};
std::uint32_t g_replay_upward{};
std::uint32_t g_listener_bad{};
std::uintptr_t g_listener_method{};
const std::uint8_t* g_listener_enabled{};

bool ListenerUpdateInline(std::uint8_t* listener)
{
    if ((*reinterpret_cast<std::uintptr_t* const*>(listener))[0x38 / sizeof(void*)] != g_listener_method ||
        *reinterpret_cast<void**>(listener + 0x2C) != nullptr) return false;
    if (*g_listener_enabled != 0)
    {
        const float* const local = reinterpret_cast<const float*>(listener + 0x10);
        float* const world = reinterpret_cast<float*>(listener + 0x1C);
        const std::uint8_t* const target = *reinterpret_cast<std::uint8_t* const*>(listener + 0xC);
        const std::uint8_t* const parent = *reinterpret_cast<std::uint8_t* const*>(target + 0x24);
        const std::uint8_t* const parent_listener = parent != nullptr ? *reinterpret_cast<std::uint8_t* const*>(parent + 0xB0) : nullptr;
        if (parent_listener == nullptr)
        {
            world[0] = local[0];
            world[1] = local[1];
            world[2] = local[2];
        }
        else
        {
            const float* const r = reinterpret_cast<const float*>(parent + 0x6C);
            const float* const base = reinterpret_cast<const float*>(parent_listener + 0x1C);
            const float x = r[0] * local[0] + r[1] * local[1] + r[2] * local[2];
            const float y = r[3] * local[0] + r[4] * local[1] + r[5] * local[2];
            const float z = r[6] * local[0] + r[7] * local[1] + r[8] * local[2];
            world[0] = x + base[0];
            world[1] = y + base[1];
            world[2] = z + base[2];
        }
    }
    listener[0x48] = 1;
    listener[0x49] = 1;
    if (g_check_listeners && t_listener_samples->size() < 32) t_listener_samples->push_back(listener);
    return true;
}

void __fastcall NodeUpdateWorldSse(std::uint8_t* self)
{
    ++t_job_nodes;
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
    if (notified != nullptr && t_parallel &&
        (t_listeners_deferred || !ListenerUpdateInline(static_cast<std::uint8_t*>(notified))))
    {
        t_listeners_deferred = true;
        // The node's world-change listener can be any class; one takes and
        // drops a reference on shared objects. Run it on the game thread.
        t_notified->push_back(notified);
    }
    else if (notified != nullptr && !t_parallel)
    {
        using Notify = void(__fastcall*)(void*);
        reinterpret_cast<Notify>((*reinterpret_cast<void***>(notified))[0x38 / sizeof(void*)])(notified);
    }
}

// CPU skinning (NiSkinInstance deform, 0x66e030) for meshes the renderer does
// not skin on the GPU. The game accumulates every bone's weighted vertices
// straight into the locked vertex buffer in x87 math, re-reading that buffer
// once per influencing bone. Here the same sums run in SSE over cached memory
// and the buffer is written once.
struct Transform
{
    float r[9];
    float t[3];
    float s;
};

Transform Compose(const Transform& a, const Transform& b)
{
    Transform out;
    for (int i = 0; i < 3; ++i)
    {
        for (int j = 0; j < 3; ++j)
            out.r[i * 3 + j] = a.r[i * 3] * b.r[j] + a.r[i * 3 + 1] * b.r[3 + j] + a.r[i * 3 + 2] * b.r[6 + j];
        out.t[i] = (a.r[i * 3] * b.t[0] + a.r[i * 3 + 1] * b.t[1] + a.r[i * 3 + 2] * b.t[2]) * a.s + a.t[i];
    }
    out.s = a.s * b.s;
    return out;
}

Transform Invert(const Transform& a)
{
    Transform out;
    for (int i = 0; i < 3; ++i)
        for (int j = 0; j < 3; ++j) out.r[i * 3 + j] = a.r[j * 3 + i];
    out.s = 1.0f / a.s;
    for (int i = 0; i < 3; ++i)
        out.t[i] = -(out.r[i * 3] * a.t[0] + out.r[i * 3 + 1] * a.t[1] + out.r[i * 3 + 2] * a.t[2]) * out.s;
    return out;
}

bool g_sse_skin{true};
bool g_sse_skin_patched{};
void* g_software_skin{};
std::uint32_t g_skin_calls{};

using SoftwareSkin = void(__fastcall*)(std::uint8_t*, void*, const float*, const float*, int, float*, float*, float*, float*, int);

void __fastcall SoftwareSkinSse(std::uint8_t* skin, void*, const float* positions, const float* normals, int count,
    float* out_positions, float* out_normals, float* out_binormals, float* out_tangents, int stride)
{
    if (!g_sse_skin || count <= 0 || count > 0xFFFF)
    {
        probe::Scope probe_scope(probe::kSoftwareSkin);
        reinterpret_cast<SoftwareSkin>(g_software_skin)(skin, nullptr, positions, normals, count, out_positions,
            out_normals, out_binormals, out_tangents, stride);
        return;
    }
    ++g_skin_calls;
    probe::Scope probe_scope(probe::kSoftwareSkin);
    const std::uint8_t* const data = *reinterpret_cast<std::uint8_t* const*>(skin + 0xC);
    const std::uint32_t bones = *reinterpret_cast<const std::uint32_t*>(data + 0x44);
    const std::uint8_t* const bone_data = *reinterpret_cast<std::uint8_t* const*>(data + 0x48);
    std::uint8_t* const* const bone_nodes = *reinterpret_cast<std::uint8_t* const* const*>(skin + 0x14);
    const std::uint8_t* const root = *reinterpret_cast<std::uint8_t* const*>(skin + 0x10);
    const int streams = normals == nullptr || out_normals == nullptr ? 1 : (out_binormals != nullptr && out_tangents != nullptr ? 4 : 2);

    const float* const zero_point = reinterpret_cast<const float*>(game::Address(sym::ZeroPoint.va));
    const __m128 start = stride == 12 ? _mm_setzero_ps() : Load3(zero_point);
    thread_local std::vector<__m128> scratch;
    scratch.assign(static_cast<std::size_t>(count) * streams, start);
    __m128* const acc = scratch.data();

    const Transform world_to_skin = Compose(*reinterpret_cast<const Transform*>(data + 0x10),
        Invert(*reinterpret_cast<const Transform*>(root + 0x6C)));
    const float* const sources[4] = {positions, normals, normals != nullptr ? normals + count * 3 : nullptr,
        normals != nullptr ? normals + count * 6 : nullptr};
    for (std::uint32_t b = 0; b < bones; ++b)
    {
        const std::uint8_t* const bone = bone_data + b * 0x4C;
        const Transform m = Compose(Compose(world_to_skin, *reinterpret_cast<const Transform*>(bone_nodes[b] + 0x6C)),
            *reinterpret_cast<const Transform*>(bone));
        const __m128 c0 = _mm_set_ps(0.0f, m.r[6], m.r[3], m.r[0]);
        const __m128 c1 = _mm_set_ps(0.0f, m.r[7], m.r[4], m.r[1]);
        const __m128 c2 = _mm_set_ps(0.0f, m.r[8], m.r[5], m.r[2]);
        const __m128 scale = _mm_set1_ps(m.s);
        const __m128 s0 = _mm_mul_ps(c0, scale);
        const __m128 s1 = _mm_mul_ps(c1, scale);
        const __m128 s2 = _mm_mul_ps(c2, scale);
        const __m128 t = Load3(m.t);
        const std::uint8_t* const weights = *reinterpret_cast<std::uint8_t* const*>(bone + 0x44);
        const std::uint32_t n = *reinterpret_cast<const std::uint16_t*>(bone + 0x48);
        for (std::uint32_t i = 0; i < n; ++i)
        {
            const std::uint32_t index = *reinterpret_cast<const std::uint16_t*>(weights + i * 8);
            if (index >= static_cast<std::uint32_t>(count)) continue;
            const __m128 w = _mm_set1_ps(*reinterpret_cast<const float*>(weights + i * 8 + 4));
            const float* const v = sources[0] + index * 3;
            const __m128 p = _mm_add_ps(_mm_add_ps(_mm_mul_ps(s0, _mm_set1_ps(v[0])), _mm_mul_ps(s1, _mm_set1_ps(v[1]))),
                _mm_add_ps(_mm_mul_ps(s2, _mm_set1_ps(v[2])), t));
            __m128* const slot = acc + static_cast<std::size_t>(index) * streams;
            slot[0] = _mm_add_ps(slot[0], _mm_mul_ps(p, w));
            for (int k = 1; k < streams; ++k)
            {
                const float* const d = sources[k] + index * 3;
                const __m128 r = _mm_add_ps(_mm_add_ps(_mm_mul_ps(c0, _mm_set1_ps(d[0])), _mm_mul_ps(c1, _mm_set1_ps(d[1]))),
                    _mm_mul_ps(c2, _mm_set1_ps(d[2])));
                slot[k] = _mm_add_ps(slot[k], _mm_mul_ps(r, w));
            }
        }
    }

    float* const outputs[4] = {out_positions, out_normals, out_binormals, out_tangents};
    for (int k = 0; k < streams; ++k)
    {
        auto* out = reinterpret_cast<std::uint8_t*>(outputs[k]);
        for (int i = 0; i < count; ++i, out += stride)
        {
            __m128 value = acc[static_cast<std::size_t>(i) * streams + k];
            if (k > 0)
            {
                const __m128 squared = _mm_mul_ps(value, value);
                const float length2 = _mm_cvtss_f32(_mm_add_ss(_mm_add_ss(squared, _mm_shuffle_ps(squared, squared, 1)),
                    _mm_shuffle_ps(squared, squared, 2)));
                value = length2 == 0.0f ? _mm_setzero_ps() : _mm_mul_ps(value, _mm_set1_ps(1.0f / std::sqrt(length2)));
            }
            alignas(16) float lanes[4];
            _mm_store_ps(lanes, value);
            std::memcpy(out, lanes, 12);
        }
    }
}

// Object lookups (0x435df4). The object table is scanned in full several
// times a frame, about 90,000 lookups, and each decodes its slot's holder
// through four virtual calls. A holder decodes to the same object for as long
// as its encoded word and its four decoder objects stay the same, so the
// answer is kept per slot and checked against those five words.
constexpr int kObjectSlots = 2000;

struct ObjectSlot
{
    const std::uint32_t* holder;
    std::uint32_t word;
    std::uint32_t decoders[4];
    std::uint32_t object;
};

bool g_object_cache{true};
DWORD g_game_thread{};  // set by the object loop: the cache is the game thread's alone
bool g_check_objects{};
std::uint32_t g_object_checks{};
std::uint32_t g_object_bad{};
ObjectSlot g_object_slots[kObjectSlots]{};

inline bool SlotMatches(const ObjectSlot& slot, const std::uint32_t* holder)
{
    return slot.holder == holder && slot.word == holder[4] && slot.decoders[0] == holder[3] &&
        slot.decoders[1] == holder[2] && slot.decoders[2] == holder[1] && slot.decoders[3] == holder[5];
}

std::uint32_t __fastcall LookupObject(const std::uint32_t* table, int index)
{
    const auto* const slots = reinterpret_cast<const std::uint32_t* const*>(static_cast<std::uintptr_t>(*table ^ 0x2E2Du));
    const std::uint32_t* const holder = slots[index];
    if (holder == nullptr) return 0;
    using Decode = std::uint32_t(__stdcall*)(const std::uint32_t*);
    const auto decode = reinterpret_cast<Decode>(reinterpret_cast<void* const*>(static_cast<std::uintptr_t>(holder[0]))[1]);
    if (!g_object_cache || index < 0 || index >= kObjectSlots || __readfsdword(0x24) != g_game_thread) return decode(holder);
    ObjectSlot& slot = g_object_slots[index];
    if (SlotMatches(slot, holder))
    {
        if (g_check_objects && g_object_checks < 200000)
        {
            ++g_object_checks;
            if (decode(holder) != slot.object) ++g_object_bad;
        }
        return slot.object;
    }
    slot = {holder, holder[4], {holder[3], holder[2], holder[1], holder[5]}, decode(holder)};
    return slot.object;
}

// ESI = &masked table, ECX = index; the game's version leaves the table word
// as it found it, this one only reads it.
__declspec(naked) void ObjectLookupStub()
{
    __asm
    {
        push edx
        mov edx, ecx
        mov ecx, esi
        call LookupObject
        pop edx
        ret
    }
}

// Texture uploads convert RGBA bytes to the device format one pixel at a time
// (0x6846f0); text windows such as the combat log redo it every frame they
// scroll. The same shifts and masks, four pixels at a time.
bool g_check_pixels{};
bool g_sse_pixels{true};
extern void* g_replaced_pixels;
std::uint32_t g_pixel_checks{};
std::uint32_t g_pixel_bad{};
void __cdecl PixelConvertSse(std::uint32_t width, std::uint32_t height, std::uint32_t* out, void* unused,
    const std::uint32_t* format, const std::uint8_t* in);

void __cdecl PixelConvertChecked(std::uint32_t width, std::uint32_t height, std::uint32_t* out, void* unused,
    const std::uint32_t* format, const std::uint8_t* in)
{
    if (!g_sse_pixels)
    {
        using Convert = void(__cdecl*)(std::uint32_t, std::uint32_t, std::uint32_t*, void*, const std::uint32_t*, const std::uint8_t*);
        reinterpret_cast<Convert>(g_replaced_pixels)(width, height, out, unused, format, in);
        return;
    }
    PixelConvertSse(width, height, out, unused, format, in);
    if (!g_check_pixels || g_pixel_checks >= 400) return;
    ++g_pixel_checks;
    const auto* const shifts = reinterpret_cast<const std::uint8_t*>(format + 4);
    const std::size_t count = static_cast<std::size_t>(width) * height;
    for (std::size_t i = 0; i < count; ++i)
    {
        std::uint32_t value = 0;
        for (int c = 0; c < 4; ++c) value |= (static_cast<std::uint32_t>(in[i * 4 + c]) >> (shifts[4 + c] & 31)) << (shifts[c] & 31) & format[c];
        if (value != out[i])
        {
            ++g_pixel_bad;
            break;
        }
    }
    if (g_pixel_checks == 400)
    {
        char line[96];
        sprintf_s(line, "[stability] pixel convert self-check: 400 textures, %u mismatched", g_pixel_bad);
        LogLine(std::wstring(line, line + std::strlen(line)));
    }
}

void __cdecl PixelConvertSse(std::uint32_t width, std::uint32_t height, std::uint32_t* out, void*,
    const std::uint32_t* format, const std::uint8_t* in)
{
    if (width == 0 || height == 0) return;
    std::size_t count = static_cast<std::size_t>(width) * height;
    const auto* const shifts = reinterpret_cast<const std::uint8_t*>(format + 4);
    __m128i left[4], right[4], mask[4];
    for (int c = 0; c < 4; ++c)
    {
        left[c] = _mm_cvtsi32_si128(shifts[c] & 31);
        right[c] = _mm_cvtsi32_si128(shifts[4 + c] & 31);
        mask[c] = _mm_set1_epi32(static_cast<int>(format[c]));
    }
    const __m128i byte = _mm_set1_epi32(0xFF);
    for (; count >= 4; count -= 4, in += 16, out += 4)
    {
        const __m128i v = _mm_loadu_si128(reinterpret_cast<const __m128i*>(in));
        const __m128i channel[4] = {_mm_and_si128(v, byte), _mm_and_si128(_mm_srli_epi32(v, 8), byte),
            _mm_and_si128(_mm_srli_epi32(v, 16), byte), _mm_srli_epi32(v, 24)};
        __m128i result = _mm_setzero_si128();
        for (int c = 0; c < 4; ++c)
            result = _mm_or_si128(result, _mm_and_si128(_mm_sll_epi32(_mm_srl_epi32(channel[c], right[c]), left[c]), mask[c]));
        _mm_storeu_si128(reinterpret_cast<__m128i*>(out), result);
    }
    for (; count != 0; --count, in += 4, ++out)
    {
        std::uint32_t value = 0;
        for (int c = 0; c < 4; ++c) value |= (static_cast<std::uint32_t>(in[c]) >> (shifts[4 + c] & 31)) << (shifts[c] & 31) & format[c];
        *out = value;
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

// Figure jobs on worker threads must not merge bounds into shared parents:
// each records the calls and the game thread replays them after the join.
thread_local std::vector<void*>* t_upward{};

// Controllers (property and node) are arbitrary game and Gamebryo code: one
// takes and drops a reference on the node's parent, which every figure in a
// zone shares, and the counts are not atomic. In a parallel phase a node's
// controller pass is recorded instead and the game thread runs it after the
// join, so controller motion shows a frame later; transforms stay parallel.
struct ControllerCall
{
    void* node;
    float time;
    int flag;
};
thread_local std::vector<ControllerCall>* t_controllers{};
void* g_update_controllers{};

// Whether the controller pass has anything to run: a node controller, or a
// property (list at +0xA4: {next, ?, property}) with controllers at +0x10.
bool HasControllers(const std::uint8_t* node)
{
    if (*reinterpret_cast<void* const*>(node + 0x10) != nullptr) return true;
    int guard = 0;
    for (const std::uint8_t* entry = *reinterpret_cast<std::uint8_t* const*>(node + 0xA4); entry != nullptr && guard < 64; ++guard)
    {
        const std::uint8_t* const property = *reinterpret_cast<std::uint8_t* const*>(entry + 8);
        if (property != nullptr && *reinterpret_cast<void* const*>(property + 0x10) != nullptr) return true;
        entry = *reinterpret_cast<std::uint8_t* const*>(entry);
    }
    return guard >= 64;
}

// Keyframe controllers (update 0x6e0650, the same the animation step runs on
// the workers) only write their own key cache and their target's local
// transform; nodes with nothing else need not wait for the game thread.
std::uintptr_t g_keyframe_update{};

bool OnlyKeyframeControllers(const std::uint8_t* node, bool properties)
{
    if (properties)
    {
        int guard = 0;
        for (const std::uint8_t* entry = *reinterpret_cast<std::uint8_t* const*>(node + 0xA4); entry != nullptr && guard < 64; ++guard)
        {
            const std::uint8_t* const property = *reinterpret_cast<std::uint8_t* const*>(entry + 8);
            if (property != nullptr && *reinterpret_cast<void* const*>(property + 0x10) != nullptr) return false;
            entry = *reinterpret_cast<std::uint8_t* const*>(entry);
        }
        if (guard >= 64) return false;
    }
    int guard = 0;
    for (const std::uint8_t* c = *reinterpret_cast<std::uint8_t* const*>(node + 0x10); c != nullptr; c = *reinterpret_cast<std::uint8_t* const*>(c + 0x38))
        if ((*reinterpret_cast<const std::uintptr_t* const*>(c))[0x3C / 4] != g_keyframe_update || ++guard > 32) return false;
    return true;
}

void __fastcall UpdateControllersHook(std::uint8_t* self, void*, float time, int flag)
{
    if (t_parallel)
    {
        // Nothing to run is the common case: no call at all, as the game's
        // loop would find nothing. Real controllers wait for the game thread.
        // Without the flag the game only runs the node's own controllers.
        const bool properties = static_cast<std::uint8_t>(flag) != 0;
        if (!(properties ? HasControllers(self) : *reinterpret_cast<void**>(self + 0x10) != nullptr)) return;
        if (OnlyKeyframeControllers(self, properties))
        {
            reinterpret_cast<void(__fastcall*)(void*, void*, float, int)>(g_update_controllers)(self, nullptr, time, flag);
            return;
        }
        t_controllers->push_back({self, time, properties ? 1 : 0});
        return;
    }
    reinterpret_cast<void(__fastcall*)(void*, void*, float, int)>(g_update_controllers)(self, nullptr, time, flag);
}

void __fastcall NodeUpdateUpwardHook(std::uint8_t* self)
{
    if (t_parallel)
    {
        t_upward->push_back(self);
        return;
    }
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

// Figure jobs. In the object loop every shown figure is placed (ending in a
// world update of its scene subtree), animated (0x49b80f: 196 bone slots from
// keyframes and blends), its animation clock advanced (0x472ff8), and then
// world-updated again (0x47150a). Each figure only touches its own subtree, so
// from loop start to just after the per-object pass (0x4311a7) those steps are
// recorded per figure and run there instead: animation on worker threads, the
// clock advances on the game thread in loop order (they can start sounds), and
// one world update per figure on the workers. The placement update is dropped,
// the later one covers it. Anything reading a figure's bones before the flush
// would see last frame's pose; the one such reader, a rider's saddle lookup,
// flushes first. Riders come after every other object in the loop.
constexpr int kMaxJobFigures = 0x5DC;
constexpr int kMaxWorkers = 7;

struct FigureJob
{
    void* anim;
    void* anim_root;
    void* root;
    float seconds;
    bool advance;
    bool listed;
};

bool g_place_defer{true};
bool g_place_patched{};
bool g_world_update_hooked{};  // world-change listeners can only be deferred through NodeUpdateWorldSse
bool g_jobs_open{};
int g_figure_threads{-1};  // -1 auto, 0 run jobs on the game thread
bool g_parallel_animate{true};  // perf runs: live switch "parallel-animate"
bool g_parallel_update{true};   // perf runs: live switch "parallel-update"
int g_workers_started{};
void* g_figure_world_update{};
void* g_figure_animate{};
void* g_show_figure{};
void* g_saddle_attach{};
FigureJob g_jobs[kMaxJobFigures]{};
int g_job_list[kMaxJobFigures]{};
int g_job_count{};
std::uint32_t g_place_deferred{};
std::uint32_t g_jobs_run{};
volatile LONG g_job_faults{};
std::vector<void*> g_upward_lists[kMaxWorkers + 1];
std::vector<ControllerCall> g_controller_lists[kMaxWorkers + 1];
std::vector<void*> g_notified_lists[kMaxWorkers + 1];
std::vector<std::uint8_t*> g_listener_sample_lists[kMaxWorkers + 1];
extern void* g_figure_advance;

FigureJob& JobFor(int index)
{
    FigureJob& job = g_jobs[index];
    if (!job.listed)
    {
        job.listed = true;
        g_job_list[g_job_count++] = index;
    }
    return job;
}

void* const* JobRoots()
{
    return reinterpret_cast<void* const*>(game::Address(sym::FigureRoots.va));
}

// --- worker pool: woken once per phase, the game thread works too ---
using JobFn = void (*)(int);
std::atomic<std::uint32_t> g_pool_generation{};
std::atomic<int> g_pool_next{};
std::atomic<int> g_pool_busy{};
int g_pool_total{};
JobFn g_pool_fn{};

void RunItems(int lane)
{
    t_upward = &g_upward_lists[lane];
    t_controllers = &g_controller_lists[lane];
    t_notified = &g_notified_lists[lane];
    t_listener_samples = &g_listener_sample_lists[lane];
    for (;;)
    {
        const int first = g_pool_next.fetch_add(4, std::memory_order_relaxed);
        if (first >= g_pool_total) break;
        const int last = std::min(first + 4, g_pool_total);
        for (int i = first; i < last; ++i) g_pool_fn(i);
    }
}

DWORD WINAPI PoolWorker(void* parameter)
{
    const int lane = static_cast<int>(reinterpret_cast<std::uintptr_t>(parameter));
    std::uint32_t seen = g_pool_generation.load(std::memory_order_acquire);
    for (;;)
    {
        std::uint32_t now = g_pool_generation.load(std::memory_order_acquire);
        for (int spin = 0; now == seen && spin < 4000; ++spin)
        {
            _mm_pause();
            now = g_pool_generation.load(std::memory_order_acquire);
        }
        if (now == seen)
        {
            WaitOnAddress(&g_pool_generation, &seen, sizeof(seen), 50);
            continue;
        }
        seen = now;
        t_parallel = true;
        RunItems(lane);
        t_parallel = false;
        g_pool_busy.fetch_sub(1, std::memory_order_acq_rel);
    }
}

void StartWorkers(int count)
{
    for (int i = g_workers_started; i < count && i < kMaxWorkers; ++i)
    {
        g_upward_lists[i + 1].reserve(4096);
        g_controller_lists[i + 1].reserve(1024);
        g_notified_lists[i + 1].reserve(1024);
        HANDLE thread = CreateThread(nullptr, 256 * 1024,
            &PoolWorker, reinterpret_cast<void*>(static_cast<std::uintptr_t>(i + 1)), 0, nullptr);
        if (thread == nullptr) break;
        SetThreadPriority(thread, THREAD_PRIORITY_ABOVE_NORMAL);
        CloseHandle(thread);
        ++g_workers_started;
    }
}

int WantedWorkers()
{
    if (g_figure_threads >= 0) return std::min(g_figure_threads, kMaxWorkers);
    SYSTEM_INFO info{};
    GetSystemInfo(&info);
    // Leave the game thread, the D3D worker and the OS a core each.
    return std::clamp(static_cast<int>(info.dwNumberOfProcessors) / 2 - 1, 0, 5);
}

void RunParallel(int total, JobFn fn, int workers)
{
    if (total <= 0) return;
    g_pool_fn = fn;
    g_pool_total = total;
    g_pool_next.store(0, std::memory_order_relaxed);
    if (workers > 0 && total >= 8)
    {
        g_pool_busy.store(workers, std::memory_order_relaxed);
        g_pool_generation.fetch_add(1, std::memory_order_acq_rel);
        WakeByAddressAll(&g_pool_generation);
    }
    else
    {
        workers = 0;
    }
    t_parallel = true;
    RunItems(0);
    t_parallel = false;
    while (workers > 0 && g_pool_busy.load(std::memory_order_acquire) != 0) _mm_pause();
}

// --- the steps ---
using Animate = void(__fastcall*)(void*);
using Update = void(__fastcall*)(void*, void*, float, int);

// The first job faults, for btmod-faults.log: step, figure, where.
struct JobFault
{
    int step;
    int figure;
    std::uint32_t eip;
    std::uint32_t address;
};
JobFault g_fault_records[16]{};
volatile LONG g_fault_record_count{};
thread_local int t_job_figure{};

int RecordJobFault(EXCEPTION_POINTERS* info, int step)
{
    const LONG slot = InterlockedIncrement(&g_fault_record_count) - 1;
    if (slot < 16)
        g_fault_records[slot] = {step, t_job_figure, info->ContextRecord->Eip,
            static_cast<std::uint32_t>(info->ExceptionRecord->ExceptionInformation[1])};
    return EXCEPTION_EXECUTE_HANDLER;
}

void WriteJobFaults()
{
    static LONG written{};
    const LONG recorded = g_fault_record_count;
    const LONG count = recorded < 16 ? recorded : 16;
    for (; written < count; ++written)
    {
        const JobFault& f = g_fault_records[written];
        char line[160];
        sprintf_s(line, "job fault pid=%lu step=%d figure=%d eip=%08X addr=%08X total=%ld\n", GetCurrentProcessId(), f.step,
            f.figure, f.eip, f.address, static_cast<long>(g_fault_record_count));
        std::ofstream(GameDirectory() / L"btmod-faults.log", std::ios::app) << line;
    }
}

int SafeAnimate(void* anim)
{
    __try
    {
        reinterpret_cast<Animate>(g_figure_animate)(anim);
        return 1;
    }
    __except (RecordJobFault(GetExceptionInformation(), 1))
    {
        return 0;
    }
}

int SafeUpdate(void* root)
{
    __try
    {
        reinterpret_cast<Update>(g_figure_world_update)(root, nullptr, 0.0f, 1);
        return 1;
    }
    __except (RecordJobFault(GetExceptionInformation(), 2))
    {
        return 0;
    }
}

void AnimateItem(int i)
{
    t_job_figure = g_job_list[i];
    t_listeners_deferred = false;
    FigureJob& job = g_jobs[g_job_list[i]];
    if (job.anim == nullptr) return;
    if (JobRoots()[g_job_list[i]] != job.anim_root)
    {
        job.advance = false;
        return;
    }
    if (!SafeAnimate(job.anim))
    {
        InterlockedIncrement(&g_job_faults);
        job.advance = false;
    }
}

// Placement also runs the figure's effects update (0x656650: the parent chain's
// dynamic effect state, then every node's, keeping the lights and projected
// textures whose affected list holds the node, 0x67da60) each frame. Lights
// change which nodes they reach as things move, so skipping it leaves parts
// with a stale light set: players saw parts of NPCs flash. Off by default
// (props-skip); when on, kept on re-parenting and 1 frame in 8.
bool g_props_skip{};
void* g_update_properties{};
void* g_props_root[kMaxJobFigures]{};
void* g_props_parent[kMaxJobFigures]{};
std::uint32_t g_props_skipped{};
std::uint32_t g_props_late{};
std::uint32_t g_props_skip_frame[kMaxJobFigures]{};  // frame whose rebuild was skipped
std::uint32_t g_figure_nodes[kMaxJobFigures]{};
bool g_props_changed[kMaxJobFigures]{};
extern std::uint32_t g_frame_number;

int __cdecl ShouldUpdateProperties(void* const* slot, std::uint8_t* root)
{
    if (!g_props_skip || root == nullptr) return 1;
    const std::ptrdiff_t index = slot - JobRoots();
    if (index <= 0 || index >= kMaxJobFigures) return 1;
    void* const parent = *reinterpret_cast<void**>(root + 0x24);
    if (g_props_root[index] != root || g_props_parent[index] != parent || ((g_frame_number + index) & 7) == 0)
    {
        g_props_root[index] = root;
        g_props_parent[index] = parent;
        return 1;
    }
    ++g_props_skipped;
    g_props_skip_frame[index] = g_frame_number;
    return 0;
}

// At 0x47104f: ECX root, EBX = &FigureRoots[index], thiscall, no arguments.
__declspec(naked) void PlacePropsStub()
{
    __asm
    {
        pushad
        push ecx
        push ebx
        call ShouldUpdateProperties
        add esp, 8
        test eax, eax
        popad
        jz skip
        jmp dword ptr [g_update_properties]
    skip:
        ret
    }
}


// Bone palettes. Before a skinned draw the renderer fills the skin instance's
// bone matrices (0x662a40, once per skin per frame). For the figure shader
// (0x4ace7f: format 3, bones in skin space, root matrix kept apart) each bone
// is just its world transform times its skin-to-bone transform, so the figure
// jobs compute them on the workers right after the figure's world update. The
// draw then only copies them in with the game's own bookkeeping. Skins are
// learnt from last frame's draws and held by a reference until unused.
constexpr std::uint32_t kPaletteHash = 16384;
constexpr int kMaxPaletteEntries = 12000;
constexpr std::uint32_t kPaletteIdleFrames = 120;

struct PaletteEntry
{
    std::uint8_t* skin;
    void* root;
    int figure;
    int next;  // next entry of the same figure, -1 ends
    std::uint32_t used_frame;
    std::uint32_t computed_frame;
    std::uint32_t count;
    std::uintptr_t vtable;
    float root_t[3];
    std::vector<float> matrices;
    // Perf runs: the mean bone position (root-relative) of the last two frames,
    // to catch one-frame pose pops.
    float pose[2][3];
    std::uint32_t pose_frame;
    int pose_count;
};

bool g_palettes{true};
bool g_palettes_patched{};
void* g_bone_palette{};
PaletteEntry* g_palette_entries{};
int g_palette_count{};
int g_palette_hash[kPaletteHash]{};  // entry + 1, 0 empty
int g_figure_palettes[kMaxJobFigures]{};
std::uint32_t g_job_frame{1};
std::uint32_t g_palette_frame{};
std::uint32_t g_palette_hits{};
bool g_check_palettes{};
// One-frame pose pops seen by the perf-run probe in ComputePalettes: a figure's
// bones jump away for one frame and come back the next.
volatile LONG g_pose_spikes{};
volatile LONG g_pose_checks{};
volatile LONG g_pose_spike_figures[8]{};
std::uint32_t g_palette_sampled{};
std::uint32_t g_palette_checks{};
std::uint32_t g_palette_bad{};
std::uint32_t g_palette_bad_logged{};
std::uint32_t g_palette_misses{};
float g_scale_low{0.99f};
float g_scale_high{1.01f};

inline std::uint32_t PaletteSlot(const void* skin)
{
    return ((static_cast<std::uint32_t>(reinterpret_cast<std::uintptr_t>(skin)) >> 4) * 2654435761u) & (kPaletteHash - 1);
}

int FindPalette(const void* skin)
{
    for (std::uint32_t i = 0, h = PaletteSlot(skin); i < kPaletteHash; ++i, h = (h + 1) & (kPaletteHash - 1))
    {
        const int value = g_palette_hash[h];
        if (value == 0) return -1;
        if (value > 0 && g_palette_entries[value - 1].skin == skin) return value - 1;
    }
    return -1;
}

inline bool ScaleFlag(float scale)
{
    // As the game tests it: a scale below the low bound and above the high one.
    return scale < g_scale_low && scale > g_scale_high;
}

std::uint32_t g_root_set_frame{};
std::pair<const void*, int> g_root_set[4096]{};

int RootIndex(const void* node)
{
    if (g_root_set_frame != g_job_frame)
    {
        g_root_set_frame = g_job_frame;
        std::fill(std::begin(g_root_set), std::end(g_root_set), std::pair<const void*, int>{nullptr, 0});
        const auto* const roots = JobRoots();
        for (int i = 1; i < kMaxJobFigures; ++i)
        {
            if (roots[i] == nullptr) continue;
            std::uint32_t h = PaletteSlot(roots[i]) & 4095;
            while (g_root_set[h].first != nullptr) h = (h + 1) & 4095;
            g_root_set[h] = {roots[i], i};
        }
    }
    for (std::uint32_t h = PaletteSlot(node) & 4095;; h = (h + 1) & 4095)
    {
        if (g_root_set[h].first == nullptr) return 0;
        if (g_root_set[h].first == node) return g_root_set[h].second;
    }
}

int FigureOfNode(const std::uint8_t* node, void** root_out)
{
    for (int depth = 0; node != nullptr && depth < 48; ++depth)
    {
        if (const int index = RootIndex(node))
        {
            *root_out = const_cast<std::uint8_t*>(node);
            return index;
        }
        node = *reinterpret_cast<std::uint8_t* const*>(node + 0x24);
    }
    return 0;
}

void RebuildPaletteHash()
{
    std::memset(g_palette_hash, 0, sizeof(g_palette_hash));
    for (int i = 0; i < g_palette_count; ++i)
    {
        std::uint32_t h = PaletteSlot(g_palette_entries[i].skin);
        while (g_palette_hash[h] != 0) h = (h + 1) & (kPaletteHash - 1);
        g_palette_hash[h] = i + 1;
    }
}

// Game thread, once per object loop before the jobs run: drop skins nobody
// drew for a while and chain the rest by figure.
void PreparePalettes()
{
    if (g_palette_entries == nullptr) return;
    bool removed = false;
    for (int i = 0; i < g_palette_count;)
    {
        PaletteEntry& entry = g_palette_entries[i];
        if (g_job_frame - entry.used_frame > kPaletteIdleFrames)
        {
            entry = std::move(g_palette_entries[--g_palette_count]);
            g_palette_entries[g_palette_count].matrices.clear();
            g_palette_entries[g_palette_count].skin = nullptr;
            removed = true;
            continue;
        }
        ++i;
    }
    if (removed) RebuildPaletteHash();
    std::fill(std::begin(g_figure_palettes), std::end(g_figure_palettes), -1);
    for (int i = 0; i < g_palette_count; ++i)
    {
        PaletteEntry& entry = g_palette_entries[i];
        if (entry.figure <= 0 || entry.figure >= kMaxJobFigures) continue;
        entry.next = g_figure_palettes[entry.figure];
        g_figure_palettes[entry.figure] = i;
    }
}

// Worker: after the figure's world update.
void ComputePalettes(int figure, void* root);

int SafeComputePalettes(int figure, void* root)
{
    __try
    {
        ComputePalettes(figure, root);
        return 1;
    }
    __except (RecordJobFault(GetExceptionInformation(), 3))
    {
        return 0;
    }
}

// Perf runs: after a figure's palette is computed, compare its mean bone
// position (relative to the root) with the two frames before. Frame t-1 far
// from both t-2 and t, while t-2 and t agree: t-1 was a pop.
float PopDistance();

void ProbePose(PaletteEntry& entry, int figure)
{
    float mean[3]{};
    for (std::uint32_t b = 0; b < entry.count; ++b)
        for (int k = 0; k < 3; ++k) mean[k] += entry.matrices[b * 12 + k * 4 + 3];
    for (int k = 0; k < 3; ++k) mean[k] = mean[k] / static_cast<float>(entry.count) - entry.root_t[k];
    if (entry.pose_frame + 1 != g_job_frame) entry.pose_count = 0;
    if (entry.pose_count >= 2)
    {
        const auto distance = [](const float* a, const float* b) {
            const float x = a[0] - b[0], y = a[1] - b[1], z = a[2] - b[2];
            return std::sqrt(x * x + y * y + z * z);
        };
        InterlockedIncrement(&g_pose_checks);
        const float* const older = entry.pose[0];
        const float* const middle = entry.pose[1];
        if (distance(middle, older) > 3.0f && distance(middle, mean) > 3.0f && distance(older, mean) < 1.0f)
        {
            const LONG n = InterlockedIncrement(&g_pose_spikes);
            if (n <= 8) g_pose_spike_figures[n - 1] = figure;
        }
    }
    std::memcpy(entry.pose[0], entry.pose[1], sizeof(entry.pose[0]));
    std::memcpy(entry.pose[1], mean, sizeof(mean));
    entry.pose_frame = g_job_frame;
    entry.pose_count = std::min(entry.pose_count + 1, 2);
}

void ComputePalettes(int figure, void* root)
{
    for (int i = g_figure_palettes[figure]; i >= 0; i = g_palette_entries[i].next)
    {
        PaletteEntry& entry = g_palette_entries[i];
        // Only skins drawn last frame: anything older may have been freed.
        if (entry.root != root || entry.used_frame + 1 != g_job_frame ||
            *reinterpret_cast<const std::uintptr_t*>(entry.skin) != entry.vtable) continue;
        const std::uint8_t* const data = *reinterpret_cast<std::uint8_t* const*>(entry.skin + 0xC);
        std::uint8_t* const* const bones = *reinterpret_cast<std::uint8_t* const* const*>(entry.skin + 0x14);
        if (data == nullptr || bones == nullptr) continue;
        const std::uint32_t count = *reinterpret_cast<const std::uint32_t*>(data + 0x44);
        const std::uint8_t* const bone_data = *reinterpret_cast<std::uint8_t* const*>(data + 0x48);
        if (count == 0 || count > 256 || bone_data == nullptr) continue;
        entry.matrices.resize(static_cast<std::size_t>(count) * 12);
        float* out = entry.matrices.data();
        for (std::uint32_t b = 0; b < count; ++b, out += 12)
        {
            const Transform m = Compose(*reinterpret_cast<const Transform*>(bones[b] + 0x6C),
                *reinterpret_cast<const Transform*>(bone_data + b * 0x4C));
            for (int row = 0; row < 3; ++row)
            {
                out[row * 4 + 0] = m.r[row * 3 + 0] * m.s;
                out[row * 4 + 1] = m.r[row * 3 + 1] * m.s;
                out[row * 4 + 2] = m.r[row * 3 + 2] * m.s;
                out[row * 4 + 3] = m.t[row];
            }
        }
        const float* const root_t = reinterpret_cast<const float*>(static_cast<const std::uint8_t*>(root) + 0x90);
        entry.root_t[0] = root_t[0];
        entry.root_t[1] = root_t[1];
        entry.root_t[2] = root_t[2];
        entry.count = count;
        entry.computed_frame = g_job_frame;
        if (g_check_palettes) ProbePose(entry, figure);
    }
}

bool RootMoved(const PaletteEntry& entry)
{
    const float* const t = reinterpret_cast<const float*>(static_cast<const std::uint8_t*>(entry.root) + 0x90);
    return t[0] != entry.root_t[0] || t[1] != entry.root_t[1] || t[2] != entry.root_t[2];
}

using BonePalette = void(__fastcall*)(void*, void*, void*, void*, int, int, int);

// thiscall renderer (skin, root matrix, transposed, format, root apart), ret 0x14.
void __fastcall BonePaletteHook(std::uint8_t* renderer, void*, std::uint8_t* skin, void* root_matrix,
    int transposed, int format, int root_apart)
{
    const auto original = reinterpret_cast<BonePalette>(g_bone_palette);
    if (!g_palettes || skin == nullptr || static_cast<std::uint8_t>(transposed) != 1 || format != 3 ||
        static_cast<std::uint8_t>(root_apart) != 1 || g_palette_entries == nullptr)
    {
        original(renderer, nullptr, skin, root_matrix, transposed, format, root_apart);
        return;
    }
    const std::uint8_t* const clock = *reinterpret_cast<std::uint8_t* const*>(renderer + 0x618);
    const std::uint32_t stamp = *reinterpret_cast<const std::uint32_t*>(clock + 0x3C);
    if (*reinterpret_cast<std::uint32_t*>(skin + 0x18) == stamp) return;

    int index = FindPalette(skin);
    if (index < 0 && g_palette_count < kMaxPaletteEntries)
    {
        void* root = nullptr;
        const int figure = FigureOfNode(*reinterpret_cast<std::uint8_t* const*>(skin + 0x10), &root);
        if (figure > 0)
        {
            index = g_palette_count++;
            PaletteEntry& entry = g_palette_entries[index];
            entry.skin = skin;
            entry.root = root;
            entry.figure = figure;
            entry.next = -1;
            entry.computed_frame = 0;
            entry.count = 0;
            entry.pose_frame = 0;
            entry.pose_count = 0;
            entry.vtable = *reinterpret_cast<const std::uintptr_t*>(skin);
            std::uint32_t h = PaletteSlot(skin);
            while (g_palette_hash[h] != 0) h = (h + 1) & (kPaletteHash - 1);
            g_palette_hash[h] = index + 1;
        }
    }
    const std::uint8_t* const data = *reinterpret_cast<std::uint8_t* const*>(skin + 0xC);
    const std::uint32_t count = data != nullptr ? *reinterpret_cast<const std::uint32_t*>(data + 0x44) : 0;
    PaletteEntry* const entry = index >= 0 ? &g_palette_entries[index] : nullptr;
    if (entry != nullptr) entry->used_frame = g_job_frame;
    if (entry != nullptr && (JobRoots()[entry->figure] != entry->root || entry->vtable != *reinterpret_cast<const std::uintptr_t*>(skin)))
    {
        void* root = nullptr;
        entry->figure = FigureOfNode(*reinterpret_cast<std::uint8_t* const*>(skin + 0x10), &root);
        entry->root = root;
        entry->vtable = *reinterpret_cast<const std::uintptr_t*>(skin);
        entry->computed_frame = 0;
    }
    if (entry == nullptr || entry->figure <= 0 || entry->computed_frame != g_job_frame || entry->count != count || count == 0 ||
        JobRoots()[entry->figure] != entry->root || RootMoved(*entry))
    {
        ++g_palette_misses;
        original(renderer, nullptr, skin, root_matrix, transposed, format, root_apart);
        return;
    }
    ++g_palette_hits;

    // From here as the game does it for these arguments.
    *reinterpret_cast<std::uint32_t*>(skin + 0x18) = stamp;
    auto& buffer = *reinterpret_cast<float**>(skin + 0x20);
    auto& capacity = *reinterpret_cast<std::uint32_t*>(skin + 0x1C);
    auto& stored_format = *reinterpret_cast<std::int32_t*>(skin + 0x24);
    using Free = void(__cdecl*)(void*);
    using Alloc = void*(__cdecl*)(std::uint32_t);
    if (count > capacity || stored_format != format)
    {
        reinterpret_cast<Free>(game::Address(0x00769b50))(buffer);
        buffer = static_cast<float*>(reinterpret_cast<Alloc>(game::Address(0x00769b30))(count * 48));
        capacity = count;
        stored_format = format;
    }
    // Root matrix: the caller's transform times the skin's root-to-skin
    // inverse, kept at skin +0x28 as a 4x4.
    Transform skin_root;
    reinterpret_cast<void(__fastcall*)(void*, void*, Transform*)>(game::Address(0x00661890))(skin, nullptr, &skin_root);
    Transform root_full;
    reinterpret_cast<Transform*(__fastcall*)(void*, void*, Transform*, const Transform*)>(game::Address(0x006959d0))(
        root_matrix, nullptr, &root_full, &skin_root);
    bool nonuniform = ScaleFlag(skin_root.s);
    auto& root_store = *reinterpret_cast<float**>(skin + 0x28);
    if (root_store == nullptr)
    {
        root_store = static_cast<float*>(reinterpret_cast<Alloc>(game::Address(0x00769b30))(0x40));
        root_store[3] = 0.0f;
        root_store[7] = 0.0f;
        root_store[11] = 0.0f;
        root_store[15] = 1.0f;
    }
    reinterpret_cast<void(__cdecl*)(float*, const Transform*)>(game::Address(0x0065f0a0))(root_store, &root_full);
    // The game also tests every bone's scale the same way; that test can
    // never pass (below 0.99 and above 1.01), so it is left out.
    if (g_scale_low > g_scale_high)
    {
        std::uint8_t* const* const bones = *reinterpret_cast<std::uint8_t* const* const*>(skin + 0x14);
        for (std::uint32_t b = 0; b < count; ++b)
            nonuniform = ScaleFlag(*reinterpret_cast<const float*>(bones[b] + 0x9C)) || nonuniform;
    }
    std::memcpy(buffer, entry->matrices.data(), count * 48);
    // Perf runs: every 32nd hit, let the game compute the same palette and
    // compare, which catches bones that moved after the figure jobs.
    if (g_check_palettes && (++g_palette_sampled & 31) == 0)
    {
        *reinterpret_cast<std::uint32_t*>(skin + 0x18) = stamp - 1;
        original(renderer, nullptr, skin, root_matrix, transposed, format, root_apart);
        const float* const theirs = *reinterpret_cast<float* const*>(skin + 0x20);
        float worst = 0.0f;
        for (std::uint32_t i = 0; i < count * 12; ++i) worst = std::max(worst, std::fabs(theirs[i] - entry->matrices[i]));
        ++g_palette_checks;
        if (worst > 0.05f)
        {
            ++g_palette_bad;
            if (g_palette_bad_logged < 12)
            {
                ++g_palette_bad_logged;
                char line[160];
                sprintf_s(line, "[palettes] stale palette: figure %d skin %p bones %u worst %.3f", entry->figure, skin, count, worst);
                LogLine(std::wstring(line, line + std::strlen(line)));
            }
        }
        return;
    }
    void* const state = *reinterpret_cast<void**>(renderer + 0x614);
    reinterpret_cast<void(__fastcall*)(void*, void*, int)>((*reinterpret_cast<void***>(state))[0x104 / 4])(state, nullptr, nonuniform ? 1 : 0);
}

void UpdateItem(int i)
{
    t_job_figure = g_job_list[i];
    t_listeners_deferred = false;
    const FigureJob& job = g_jobs[g_job_list[i]];
    if (job.root == nullptr || JobRoots()[g_job_list[i]] != job.root) return;
    t_job_nodes = 0;
    if (!SafeUpdate(job.root))
    {
        InterlockedIncrement(&g_job_faults);
        return;
    }
    const int figure = g_job_list[i];
    if (t_job_nodes != g_figure_nodes[figure])
    {
        if (g_figure_nodes[figure] != 0) g_props_changed[figure] = true;
        g_figure_nodes[figure] = t_job_nodes;
    }
    if (g_palettes && g_figure_palettes[g_job_list[i]] >= 0) SafeComputePalettes(g_job_list[i], job.root);
}

void __cdecl AdvanceNow(int index, float seconds)
{
    void* const target = g_figure_advance;
    __asm
    {
        push seconds
        mov eax, index
        call target
        add esp, 4
    }
}

void ReplayUpward(int lanes)
{
    // World-change listeners, then controllers, in the order each lane met
    // them, then the bounds merges.
    for (int lane = 0; lane <= lanes; ++lane)
    {
        // Spot check: the game's own listener code must give the same centre.
        for (std::uint8_t* listener : g_listener_sample_lists[lane])
        {
            float mine[3];
            std::memcpy(mine, listener + 0x1C, 12);
            reinterpret_cast<void(__fastcall*)(void*)>(g_listener_method)(listener);
            const float* const theirs = reinterpret_cast<const float*>(listener + 0x1C);
            ++g_listener_checked;
            if (std::fabs(mine[0] - theirs[0]) + std::fabs(mine[1] - theirs[1]) + std::fabs(mine[2] - theirs[2]) > 0.01f) ++g_listener_bad;
        }
        g_listener_sample_lists[lane].clear();
        std::vector<void*>& listeners = g_notified_lists[lane];
        using Notify = void(__fastcall*)(void*);
        g_replay_listeners += static_cast<std::uint32_t>(listeners.size());
        for (void* listener : listeners)
            reinterpret_cast<Notify>((*reinterpret_cast<void***>(listener))[0x38 / sizeof(void*)])(listener);
        listeners.clear();
    }
    for (int lane = 0; lane <= lanes; ++lane)
    {
        std::vector<ControllerCall>& calls = g_controller_lists[lane];
        g_replay_controllers += static_cast<std::uint32_t>(calls.size());
        for (const ControllerCall& call : calls)
            reinterpret_cast<void(__fastcall*)(void*, void*, float, int)>(g_update_controllers)(call.node, nullptr, call.time, call.flag);
        calls.clear();
    }
    for (int lane = 0; lane <= lanes; ++lane)
    {
        std::vector<void*>& list = g_upward_lists[lane];
        g_replay_upward += static_cast<std::uint32_t>(list.size());
        for (void* node : list) NodeUpdateUpwardHook(static_cast<std::uint8_t*>(node));
        list.clear();
    }
}

// Figures with active animation slots animate on the game thread, first and in
// loop order; the rest in parallel as before. A figure's bone slots
// ([[anim+0xC]+0x30], 196) sample by running a controller (+0xC) that writes
// target nodes (+0x10, +0x14) and reading them back, and some figures share
// those nodes (the player and a Visur Acolyte shared 61 "B" targets). On the
// workers such figures got another figure's pose for single frames: NPCs and
// players flashed into other poses, cloaks vanished. Grouping the sharers onto
// one worker did not stop it; only the game thread did. Few figures have
// active slots (3 of 60 in Cotswold), so this costs next to nothing.
int g_anim_serial[kMaxJobFigures]{};
int g_anim_serial_count{};
int g_anim_parallel[kMaxJobFigures]{};
int g_anim_parallel_count{};
std::uint32_t g_anim_serial_figures{};
std::uint32_t g_anim_serial_frames{};

inline std::uintptr_t Word32(std::uintptr_t address)
{
    return *reinterpret_cast<const std::uint32_t*>(address);
}

bool HasActiveSlots(std::uintptr_t anim)
{
    const std::uintptr_t set = Word32(anim + 0xC);
    const std::uintptr_t slots = set != 0 ? Word32(set + 0x30) : 0;
    if (slots == 0) return false;
    for (int s = 0; s < 0xC4; ++s)
        if (Word32(slots + s * 4) != 0) return true;
    return false;
}

bool PartitionAnimation()
{
    g_anim_serial_count = g_anim_parallel_count = 0;
    for (int i = 0; i < g_job_count; ++i)
    {
        const auto anim = reinterpret_cast<std::uintptr_t>(g_jobs[g_job_list[i]].anim);
        if (anim != 0 && HasActiveSlots(anim)) g_anim_serial[g_anim_serial_count++] = i;
        else g_anim_parallel[g_anim_parallel_count++] = i;
    }
    return true;
}

// False: something unreadable; the caller animates everything on the game thread.
bool SafePartitionAnimation()
{
    __try
    {
        return PartitionAnimation();
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return false;
    }
}

void AnimateParallelItem(int i)
{
    AnimateItem(g_anim_parallel[i]);
}

// Perf runs, every 256 frames: which animation objects do queued figures share?
// A figure's animation (job.anim) holds 196 bone slots at [[anim+0xC]+0x30];
// each slot samples through a controller (+0xC) that writes target nodes
// (+0x10, +0x14) and reads them back. Shared ones race when two figures
// animate on different threads.
void LogSharedAnimation()
{
    static std::uint32_t frames{};
    if (!g_check_palettes || (++frames & 255) != 0) return;
    std::unordered_map<std::uintptr_t, int> owner;
    std::unordered_map<int, int> shared_figures;
    int slots_seen = 0, shared = 0;
    int kinds[3]{};
    for (int i = 0; i < g_job_count; ++i)
    {
        const int figure = g_job_list[i];
        const auto anim = reinterpret_cast<std::uintptr_t>(g_jobs[figure].anim);
        if (anim == 0) continue;
        const std::uintptr_t set = ReadOr<std::uint32_t>(anim + 0xC, 0);
        const std::uintptr_t slots = set != 0 ? ReadOr<std::uint32_t>(set + 0x30, 0) : 0;
        if (slots == 0) continue;
        for (int s = 0; s < 0xC4; ++s)
        {
            const std::uintptr_t slot = ReadOr<std::uint32_t>(slots + s * 4, 0);
            if (slot == 0) continue;
            ++slots_seen;
            for (int k = 0; k < 3; ++k)
            {
                const std::uintptr_t object = ReadOr<std::uint32_t>(slot + 0xC + k * 4, 0);
                if (object == 0) continue;
                const auto [it, added] = owner.emplace(object, figure);
                if (!added && it->second != figure)
                {
                    ++shared;
                    ++kinds[k];
                    ++shared_figures[figure];
                    ++shared_figures[it->second];
                }
            }
        }
    }
    char line[256];
    int len = sprintf_s(line, "[anim share] jobs %d slots %d shared %d (controller %d, target A %d, target B %d) figures:",
        g_job_count, slots_seen, shared, kinds[0], kinds[1], kinds[2]);
    int listed = 0;
    for (const auto& [figure, count] : shared_figures)
    {
        if (++listed > 8 || len > 220) break;
        len += sprintf_s(line + len, sizeof(line) - len, " %d(%d)", figure, count);
    }
    LogLine(std::wstring(line, line + std::strlen(line)));
}

void FlushJobs()
{
    if (g_job_count == 0) return;
    LogSharedAnimation();
    const int workers = g_job_faults == 0 ? std::min(WantedWorkers(), g_workers_started) : 0;
    g_jobs_run += static_cast<std::uint32_t>(g_job_count);
    {
        probe::Scope scope(probe::kJobAnimate);
        const int animate_workers = g_parallel_animate ? workers : 0;
        if (animate_workers > 0 && SafePartitionAnimation())
        {
            for (int k = 0; k < g_anim_serial_count; ++k) AnimateItem(g_anim_serial[k]);
            g_anim_serial_figures += static_cast<std::uint32_t>(g_anim_serial_count);
            RunParallel(g_anim_parallel_count, &AnimateParallelItem, animate_workers);
        }
        else
        {
            if (animate_workers > 0) ++g_anim_serial_frames;
            RunParallel(g_job_count, &AnimateItem, 0);
        }
    }
    {
        probe::Scope scope(probe::kJobReplay);
        ReplayUpward(workers);
    }
    {
        probe::Scope scope(probe::kJobAdvance);
        for (int i = 0; i < g_job_count; ++i)
        {
            const FigureJob& job = g_jobs[g_job_list[i]];
            if (job.advance && JobRoots()[g_job_list[i]] == job.anim_root) AdvanceNow(g_job_list[i], job.seconds);
        }
    }
    if (g_palettes) PreparePalettes();
    {
        probe::Scope scope(probe::kJobUpdate);
        RunParallel(g_job_count, &UpdateItem, g_world_update_hooked && g_parallel_update ? workers : 0);
    }
    {
        probe::Scope scope(probe::kJobReplay);
        ReplayUpward(workers);
    }
    // Something was attached or removed under a figure whose property rebuild
    // was skipped this frame: rebuild it now, before anything draws.
    for (int i = 0; i < g_job_count; ++i)
    {
        const int figure = g_job_list[i];
        if (!g_props_changed[figure]) continue;
        g_props_changed[figure] = false;
        void* const root = JobRoots()[figure];
        if (root == nullptr || g_props_skip_frame[figure] != g_frame_number) continue;
        ++g_props_late;
        reinterpret_cast<void(__fastcall*)(void*)>(g_update_properties)(root);
    }
    for (int i = 0; i < g_job_count; ++i) g_jobs[g_job_list[i]] = {};
    g_job_count = 0;
}

// Placement: ECX root, EBX = &FigureRoots[index].
int __cdecl DeferPlaceUpdate(void* const* slot, void* root)
{
    if (!g_jobs_open || root == nullptr) return 0;
    const std::ptrdiff_t index = slot - JobRoots();
    if (index <= 0 || index >= kMaxJobFigures || JobRoots()[index] != root) return 0;
    JobFor(static_cast<int>(index)).root = root;
    ++g_place_deferred;
    return 1;
}

// At 0x471048, thiscall(float, bool), ret 8.
__declspec(naked) void PlaceUpdateStub()
{
    __asm
    {
        pushad
        push ecx
        push ebx
        call DeferPlaceUpdate
        add esp, 8
        test eax, eax
        popad
        jz run
        ret 8
    run:
        jmp dword ptr [g_figure_world_update]
    }
}

void __fastcall FigureAnimateHook(std::uint8_t* self)
{
    if (g_jobs_open)
    {
        const int index = *reinterpret_cast<const int*>(self + 0x10);
        if (index > 0 && index < kMaxJobFigures && JobRoots()[index] != nullptr)
        {
            FigureJob& job = JobFor(index);
            if (job.anim == nullptr || job.anim == self)
            {
                job.anim = self;
                job.anim_root = JobRoots()[index];
                return;
            }
        }
    }
    reinterpret_cast<Animate>(g_figure_animate)(self);
}

// The clock advance of a figure whose animation is still queued waits for it.
int __cdecl DeferAdvance(int index, float seconds)
{
    if (!g_jobs_open || index <= 0 || index >= kMaxJobFigures || g_jobs[index].anim == nullptr) return 0;
    g_jobs[index].advance = true;
    g_jobs[index].seconds = seconds;
    return 1;
}

void __fastcall ShowFigureHook(int index)
{
    if (g_jobs_open && index > 0 && index < kMaxJobFigures)
    {
        auto* const root = static_cast<std::uint8_t*>(JobRoots()[index]);
        if (root == nullptr) return;
        root[0x20] &= 0xFE;
        JobFor(index).root = root;
        return;
    }
    reinterpret_cast<void(__fastcall*)(int)>(g_show_figure)(index);
}

void __cdecl FlushBeforeSaddle()
{
    if (g_jobs_open) FlushJobs();
}

__declspec(naked) void SaddleAttachStub()
{
    __asm
    {
        pushad
        call FlushBeforeSaddle
        popad
        jmp dword ptr [g_saddle_attach]
    }
}

std::uint8_t* g_loop_end_flag{};

void __cdecl CloseJobs()
{
    FlushJobs();
    g_jobs_open = false;
}

// Re-creates `mov byte ptr [0x104b3e8], 0`; flags stay as the loop left them.
__declspec(naked) void ObjectLoopEndStub()
{
    __asm
    {
        pushfd
        pushad
        call CloseJobs
        mov eax, dword ptr [g_loop_end_flag]
        mov byte ptr [eax], 0
        popad
        popfd
        ret
    }
}

void __cdecl ObjectLoopHook(int world_state)
{
    probe::Scope scope(probe::kObjectLoop);
    g_game_thread = __readfsdword(0x24);
    g_bounds_deferring = true;
    g_jobs_open = g_place_defer;
    ++g_job_frame;
    reinterpret_cast<void(__cdecl*)(int)>(g_object_loop)(world_state);
    CloseJobs();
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

// Perf log: how far the first figure the pose probe caught is from the player.
float PopDistance()
{
    const int figure = static_cast<int>(g_pose_spike_figures[0]);
    if (figure <= 0 || figure >= kMaxFigures || !g_have_player) return -1.0f;
    const void* const root = FigureRoots()[figure];
    if (root == nullptr) return -1.0f;
    const auto* const position = reinterpret_cast<const float*>(static_cast<const std::uint8_t*>(root) + 0x90);
    const float dx = position[0] - g_player_position[0], dy = position[1] - g_player_position[1], dz = position[2] - g_player_position[2];
    return std::sqrt(dx * dx + dy * dy + dz * dz);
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
        push eax
        push dword ptr [esp + 8]
        push eax
        call DeferAdvance
        add esp, 8
        mov ecx, eax
        pop eax
        test ecx, ecx
        jnz skip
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
    probe::Scope scope(probe::kFigureUpdate);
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
        sprintf_s(line, "pid=%lu live=%d syncs=%u waited=%u frames=%zu fps=%.1f p50=%.2f p95=%.2f p99=%.2f max=%.2f clock=%.4f advanced=%u skipped=%u updates=%u blocked=%u deferred=%u draws=%u tris=%u vsc=%u tf=%u rs=%u rt=%u vs=%u ss=%u offdraws=%u offtris=%u placed=%u noplace=%u pdefer=%u jobs=%u faults=%u props=%u/%u pal=%u/%u lchk=%u/%u rep=%u/%u/%u ochk=%u/%u pchk=%u/%u pose=%ld/%ld pops=%ld,%ld,%ld,%ld player=%d popdist=%.0f animserialfig=%u animserialframes=%u\n",
            GetCurrentProcessId(), d3d_queue::Enabled() ? 1 : 0, queue.syncs, queue.waited_syncs, samples_.size(), samples_.size() * 1000.0 / total_ms_,
            Percentile(0.50), Percentile(0.95), Percentile(0.99), samples_.back(), game_ms_ / total_ms_,
            g_lod_advanced, g_lod_skipped, g_lod_updates, g_lod_blocked, g_upward_deferred,
            g_d3d.draws, g_d3d.draw_triangles, g_d3d.vs_constants, g_d3d.transforms, g_d3d.render_states,
            g_d3d.render_targets, g_d3d.vertex_shaders, g_d3d.streams, g_d3d.offscreen_draws, g_d3d.offscreen_triangles, g_lod_placed, g_lod_place_skipped, g_place_deferred, g_jobs_run, static_cast<unsigned>(g_job_faults), g_props_skipped, g_props_late, g_palette_hits, g_palette_misses, g_listener_checked, g_listener_bad, g_replay_listeners, g_replay_controllers, g_replay_upward, g_object_checks, g_object_bad, g_palette_checks, g_palette_bad, g_pose_spikes, g_pose_checks,
            g_pose_spike_figures[0], g_pose_spike_figures[1], g_pose_spike_figures[2], g_pose_spike_figures[3],
            g_player_figure, PopDistance(), g_anim_serial_figures, g_anim_serial_frames);
        g_palette_checks = g_palette_bad = 0;
        g_pose_spikes = g_pose_checks = 0;
        g_anim_serial_figures = g_anim_serial_frames = 0;
        std::fill(std::begin(g_pose_spike_figures), std::end(g_pose_spike_figures), 0);
        g_replay_listeners = g_replay_controllers = g_replay_upward = 0;
        g_place_deferred = g_jobs_run = g_props_skipped = g_props_late = g_palette_hits = g_palette_misses = g_listener_checked = g_listener_bad = 0;
        g_lod_placed = g_lod_place_skipped = 0;
        g_d3d = {};
        g_lod_advanced = g_lod_skipped = g_lod_updates = g_lod_blocked = g_upward_deferred = 0;
        std::ofstream(GameDirectory() / L"btmod-perf.log", std::ios::app) << line;
        probe::Flush(static_cast<std::uint32_t>(samples_.size()), GetCurrentProcessId());
        WriteJobFaults();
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
            else if (name == "place-defer") g_place_defer = g_place_patched && value == "on";
            else if (name == "props-skip") g_props_skip = value == "on";
            else if (name == "parallel-animate") g_parallel_animate = value == "on";
            else if (name == "parallel-update") g_parallel_update = value == "on";
            else if (name == "object-cache") g_object_cache = value == "on";
            else if (name == "sse-pixels") g_sse_pixels = value == "on";
            else if (name == "bone-palettes") g_palettes = g_palettes_patched && value == "on";
            else if (name == "figure-threads") { g_figure_threads = std::atoi(value.c_str()); StartWorkers(WantedWorkers()); }
            else if (name == "sse-skin") g_sse_skin = g_sse_skin_patched && value == "on";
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
    HRESULT result;
    {
        probe::Scope scope(probe::kPresent);
        d3d_queue::BeforePresent(device);
        result = reinterpret_cast<Present>(g_present)(device, source, destination, window, dirty);
    }
    g_frame_stats.OnFrame();
    if (probe::g_enabled) probe::TraceFrame();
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
    const DWORD code = info->ExceptionRecord->ExceptionCode;
    if (code == 0xE06D7363 || code == 0x406D1388 || code == DBG_PRINTEXCEPTION_C || code == 0x4001000A ||
        code == EXCEPTION_BREAKPOINT || code == EXCEPTION_SINGLE_STEP) return EXCEPTION_CONTINUE_SEARCH;
    static std::atomic<int> reported{};
    if (reported.fetch_add(1) >= 40) return EXCEPTION_CONTINUE_SEARCH;
    HMODULE module{};
    GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,
        reinterpret_cast<LPCWSTR>(static_cast<std::uintptr_t>(info->ContextRecord->Eip)), &module);
    char module_name[MAX_PATH]{};
    if (module != nullptr) GetModuleFileNameA(module, module_name, MAX_PATH);
    const char* const slash = std::strrchr(module_name, 0x5C);
    const char* const base_name = slash != nullptr ? slash + 1 : module_name;
    char line[1200]{};
    int used = sprintf_s(line, "fault pid=%lu thread=%lu code=%08lx eip=%08lx (%s+%lx) addr=%08lx stack:", GetCurrentProcessId(), GetCurrentThreadId(),
        code, info->ContextRecord->Eip, base_name,
        static_cast<unsigned long>(info->ContextRecord->Eip - reinterpret_cast<std::uintptr_t>(module)),
        static_cast<unsigned long>(info->ExceptionRecord->ExceptionInformation[1]));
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
    if (settings.linkdead_guard)
    {
        static Patcher patcher("stability-linkdead", log);
        patcher.Hook(sym::PacketPump, &PacketPumpHook, &g_packet_pump);
        patcher.Hook(sym::NetTimer, &NetTimerHook, &g_net_timer);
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
        if (settings.place_defer)
        {
            g_figure_world_update = reinterpret_cast<void*>(game::Address(sym::PlaceFigureUpdateCall.target));
            g_loop_end_flag = reinterpret_cast<std::uint8_t*>(game::Address(0x0104b3e8));
            g_listener_method = game::Address(0x006f7810);
            g_keyframe_update = game::Address(0x006e0650);
            g_check_listeners = settings.perf;
            g_listener_enabled = reinterpret_cast<const std::uint8_t*>(game::Address(0x009a42f4));
            g_figure_threads = settings.figure_threads;
            static Patcher place("stability-jobs", log);
            place.RedirectCall(sym::PlaceFigureUpdateCall, reinterpret_cast<const void*>(&PlaceUpdateStub));
            place.Hook(sym::FigureAnimate, &FigureAnimateHook, &g_figure_animate);
            place.Hook(sym::ShowFigure, &ShowFigureHook, &g_show_figure);
            place.Hook(sym::SaddleAttach, &SaddleAttachStub, &g_saddle_attach);
            place.CallFrom(sym::ObjectLoopEnd, reinterpret_cast<const void*>(&ObjectLoopEndStub));
            place.Hook(sym::UpdateControllers, &UpdateControllersHook, &g_update_controllers);
            g_update_properties = reinterpret_cast<void*>(game::Address(sym::PlaceFigurePropsCall.target));
            place.RedirectCall(sym::PlaceFigurePropsCall, reinterpret_cast<const void*>(&PlacePropsStub));
            g_place_patched = g_place_defer = settings.crowd_lod && place.Commit();
            g_props_skip = settings.props_skip;
            if (g_place_defer && settings.bone_palettes)
            {
                g_palette_entries = new PaletteEntry[kMaxPaletteEntries];
                std::fill(std::begin(g_figure_palettes), std::end(g_figure_palettes), -1);
                g_check_palettes = settings.perf;
                g_scale_low = ReadOr<float>(game::Address(0x009676f8), 0.99f);
                g_scale_high = ReadOr<float>(game::Address(0x007b24e4), 1.01f);
                static Patcher palette("stability-palettes", log);
                palette.Hook(sym::BonePalette, &BonePaletteHook, &g_bone_palette);
                g_palettes_patched = g_palettes = palette.Commit();
            }
            else
            {
                g_palettes = false;
            }
            if (g_place_defer) StartWorkers(WantedWorkers());
            ok = g_place_defer && ok;
        }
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
        g_world_update_hooked = patcher.Commit();
        ok = g_world_update_hooked && ok;
        static Patcher skin("stability-skin", log);
        skin.Hook(sym::SoftwareSkin, &SoftwareSkinSse, &g_software_skin);
        g_check_pixels = settings.perf;
        skin.Hook(sym::PixelConvert, &PixelConvertChecked, &g_replaced_pixels);
        g_check_objects = settings.perf;
        skin.Hook(sym::ObjectLookup, &ObjectLookupStub, &g_replaced_lookup);
        g_sse_skin_patched = skin.Commit();
        g_sse_skin = g_sse_skin_patched;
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
        probe::Install(log);
    }
    LogLine(std::wstring(L"[stability] packet-guard ") + (settings.packet_guard ? L"on" : L"off") +
        L", linkdead-guard " + (settings.linkdead_guard ? L"on" : L"off") +
        L", esc-guard " + (settings.esc_guard ? L"on" : L"off") + L", perf " + (settings.perf ? L"on" : L"off") +
        L", fps-cap " + std::to_wstring(settings.fps_cap) + L", sse-math " + (settings.sse_math ? L"on" : L"off"));
    return ok;
}
}  // namespace btmod::stability
