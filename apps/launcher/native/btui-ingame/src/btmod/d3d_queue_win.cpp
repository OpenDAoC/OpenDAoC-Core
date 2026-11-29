#include "btmod/d3d_queue.h"
#include "btmod/probe.h"

#include "btmod/game1127_symbols.generated.h"
#include "btmod/patch.h"
#include "btmod/stability.h"

#include <windows.h>

#include <d3d9.h>
#include <d3dcompiler.h>
#include <emmintrin.h>
#include <intrin.h>

#include <algorithm>
#include <atomic>
#include <cstdint>
#include <cmath>
#include <cstring>
#include <vector>

namespace btmod::d3d_queue
{
namespace
{
// Comfortably more than one frame of the heaviest scenes measured (about 3 MB).
constexpr std::uint32_t kRingBytes = 1U << 24;
constexpr std::uint32_t kRingMask = kRingBytes - 1;
constexpr int kDeviceSlots = 119;

enum Op : std::uint32_t
{
    kWrap,
    kRenderState,
    kTextureStage,
    kSampler,
    kTexture,
    kTransform,
    kViewport,
    kMaterial,
    kLight,
    kLightEnable,
    kClipPlane,
    kScissor,
    kVertexShader,
    kPixelShader,
    kDeclaration,
    kFvf,
    kStream,
    kIndices,
    kVsConstantF,
    kPsConstantF,
    kRenderTarget,
    kDepthStencil,
    kBeginScene,
    kEndScene,
    kClear,
    kDraw,
    kDrawIndexed,
    kDrawUp,
    kDrawRaw,
    kDrawIndexedRaw,  // a depth-only redraw: never filtered
    kHighlight,       // a highlighted figure's draw is next: run the highlight handler
};

using Device = IDirect3DDevice9;

struct Originals
{
    HRESULT(__stdcall* set_render_state)(Device*, D3DRENDERSTATETYPE, DWORD);
    HRESULT(__stdcall* set_texture_stage)(Device*, DWORD, D3DTEXTURESTAGESTATETYPE, DWORD);
    HRESULT(__stdcall* set_sampler)(Device*, DWORD, D3DSAMPLERSTATETYPE, DWORD);
    HRESULT(__stdcall* set_texture)(Device*, DWORD, IDirect3DBaseTexture9*);
    HRESULT(__stdcall* set_transform)(Device*, D3DTRANSFORMSTATETYPE, const D3DMATRIX*);
    HRESULT(__stdcall* set_viewport)(Device*, const D3DVIEWPORT9*);
    HRESULT(__stdcall* set_material)(Device*, const D3DMATERIAL9*);
    HRESULT(__stdcall* set_light)(Device*, DWORD, const D3DLIGHT9*);
    HRESULT(__stdcall* light_enable)(Device*, DWORD, BOOL);
    HRESULT(__stdcall* set_clip_plane)(Device*, DWORD, const float*);
    HRESULT(__stdcall* set_scissor)(Device*, const RECT*);
    HRESULT(__stdcall* set_vertex_shader)(Device*, IDirect3DVertexShader9*);
    HRESULT(__stdcall* set_pixel_shader)(Device*, IDirect3DPixelShader9*);
    HRESULT(__stdcall* set_declaration)(Device*, IDirect3DVertexDeclaration9*);
    HRESULT(__stdcall* set_fvf)(Device*, DWORD);
    HRESULT(__stdcall* set_stream)(Device*, UINT, IDirect3DVertexBuffer9*, UINT, UINT);
    HRESULT(__stdcall* set_indices)(Device*, IDirect3DIndexBuffer9*);
    HRESULT(__stdcall* set_vs_constant_f)(Device*, UINT, const float*, UINT);
    HRESULT(__stdcall* set_ps_constant_f)(Device*, UINT, const float*, UINT);
    HRESULT(__stdcall* set_render_target)(Device*, DWORD, IDirect3DSurface9*);
    HRESULT(__stdcall* set_depth_stencil)(Device*, IDirect3DSurface9*);
    HRESULT(__stdcall* begin_scene)(Device*);
    HRESULT(__stdcall* end_scene)(Device*);
    HRESULT(__stdcall* clear)(Device*, DWORD, const D3DRECT*, DWORD, D3DCOLOR, float, DWORD);
    HRESULT(__stdcall* draw)(Device*, D3DPRIMITIVETYPE, UINT, UINT);
    HRESULT(__stdcall* draw_indexed)(Device*, D3DPRIMITIVETYPE, INT, UINT, UINT, UINT, UINT);
    HRESULT(__stdcall* draw_up)(Device*, D3DPRIMITIVETYPE, UINT, const void*, UINT);
    HRESULT(__stdcall* present)(Device*, const RECT*, const RECT*, HWND, const RGNDATA*);
    HRESULT(__stdcall* reset)(Device*, D3DPRESENT_PARAMETERS*);
};

// g: what the worker calls. d: the methods as the game would have reached them,
// for calls made directly.
Originals g{};
Originals d{};
PanelPassthroughs g_panel{};
void* g_inner_vtable[119]{};
LogFunction g_log{};

std::uint8_t* g_ring{};
HANDLE g_wake{};
std::atomic<bool> g_worker_sleeping{};
alignas(64) std::atomic<std::uint32_t> g_published{};
alignas(64) std::atomic<std::uint32_t> g_read{};
alignas(64) std::uint32_t g_write{};
std::uint32_t g_read_seen{};
bool g_enabled{};
bool g_real_classes_ok{};
bool g_wanted{true};
DWORD g_owner{};
DWORD g_worker{};
float g_camera[6]{};
bool g_have_camera{};
// The world's view and projection (game thread), for passes drawn in the world.
D3DMATRIX g_world_view{};
D3DMATRIX g_world_projection{};
D3DMATRIX g_current_projection{};
bool g_view_is_world{};
bool g_have_world_matrices{};
// The frame (g_frame) the world camera was last set in.
std::uint32_t g_world_frame{0xFFFFFFFFU};
// The game's colour target 0 as it last set it (game thread), and the back
// buffer: shadow and portrait passes use world cameras of their own.
std::uint32_t g_game_rt{};
std::uint32_t g_primary_rt{};
bool OnPrimaryTarget()
{
    return g_game_rt == 0 || g_primary_rt == 0 || g_game_rt == g_primary_rt;
}
TagHandler g_tag_handler{};
std::atomic<DrawFilter> g_draw_filter{};
std::atomic<RawDrawFilter> g_raw_draw_filter{};
// Up to four features clean up before a reset (weather, monster corpses...).
ResetHandler g_reset_handlers[4]{};
PresentHandler g_present_handler{};
// The last fog colour the game set (it keeps it matched to the sky).
DWORD g_game_fog_colour{0xFF808080U};
// Depth redirect: the game's main depth surface swapped for a readable one.
std::atomic<IDirect3DSurface9*> g_depth_from{};
std::atomic<IDirect3DSurface9*> g_depth_to{};
// Game thread: whether a world draw has written depth into the readable
// surface since it was last cleared, and how many world draws wrote depth
// into some other surface meanwhile (see WorldDepthDrawn).
bool g_world_depth_drawn{};
std::uint32_t g_world_depth_elsewhere{};
// The camera of the frame's first world draw that wrote depth: the one the
// readable depth was drawn with. The world camera from NoteView is the last
// view set away from the origin on the back buffer, which a small 3D scene
// drawn after the world (a figure in a window) can replace; the weather then
// rebuilt the world's depth with that scene's camera (2026-11-29, logged
// projections near 4 / far 1000 in the world).
D3DMATRIX g_depth_view{};
D3DMATRIX g_depth_projection{};
std::uint32_t g_depth_camera_frame{0xFFFFFFFFU};
std::uint32_t g_depth_camera_other{};
// Set around btmod's own passes, on the thread drawing them (the worker, while
// the game thread records the next frame): their states are not the game's.
thread_local bool t_external_draw{};
// c0-c3 as the game last set them (SetFigureHighlight replays them grown).
float g_track_wvp[16]{};

// The render states btmod changes for a moment (depth-only redraws). The game set some of them once at start-up, before these hooks,
// and its renderer never sets them again, so they are never guessed: a state
// block on the device thread saves their exact values first and puts them back
// after (kSaveStatesTag / kRestoreStatesTag in the stream).
constexpr D3DRENDERSTATETYPE kMomentStates[] = {D3DRS_ZWRITEENABLE, D3DRS_ALPHATESTENABLE, D3DRS_ALPHAREF,
    D3DRS_ALPHAFUNC, D3DRS_COLORWRITEENABLE, D3DRS_DEPTHBIAS, D3DRS_SLOPESCALEDEPTHBIAS, D3DRS_ALPHABLENDENABLE};
constexpr DWORD kSaveStatesTag = 0x42544400U;
constexpr DWORD kRestoreStatesTag = 0x42544401U;
IDirect3DStateBlock9* g_moment_block{};
// The same for the stencil states the figure marks change.
constexpr D3DRENDERSTATETYPE kStencilStates[9] = {D3DRS_STENCILENABLE, D3DRS_STENCILFUNC, D3DRS_STENCILPASS,
    D3DRS_STENCILFAIL, D3DRS_STENCILZFAIL, D3DRS_STENCILREF, D3DRS_STENCILMASK, D3DRS_STENCILWRITEMASK,
    D3DRS_TWOSIDEDSTENCILMODE};
constexpr DWORD kSaveStencilTag = 0x42544402U;
constexpr DWORD kRestoreStencilTag = 0x42544403U;
IDirect3DStateBlock9* g_stencil_block{};
// Deferred effects (SetEffectMarks): a spell effect's draw goes to two
// layers instead of the back buffer, and the weather lays them over its
// finished frame. Every blend an effect uses is out = C + scene x T (per
// channel), and a run of them stays one: the colour layer (cleared black)
// takes the draw with the game's own blend, so it gathers C; the
// transmittance layer (cleared white) takes it again with the source factor
// zero (kept when it is the destination colour), so it gathers T. Both keep
// alpha 1: destination alpha reads 1, as on the game's back buffer.
constexpr DWORD kEffectColourTag = 0x42544404U;
constexpr DWORD kEffectEndTag = 0x42544405U;
constexpr DWORD kEffectTransTag = 0x42544406U;
constexpr DWORD kPlateColourTag = 0x42544407U;  // a name plate's colour draw: the plate layers
bool IsStateTag(DWORD index)
{
    return index == kSaveStatesTag || index == kRestoreStatesTag || index == kSaveStencilTag || index == kRestoreStencilTag ||
        index == kEffectColourTag || index == kEffectEndTag || index == kEffectTransTag || index == kPlateColourTag;
}

// The states an effect's two draws change, and their D3D defaults (for a
// state the game never set). EndEffectCopy records the game's values back.
constexpr D3DRENDERSTATETYPE kEffectStates[] = {D3DRS_SRCBLEND, D3DRS_DESTBLEND, D3DRS_ALPHABLENDENABLE, D3DRS_COLORWRITEENABLE,
    D3DRS_ZWRITEENABLE, D3DRS_ZFUNC};
constexpr DWORD kEffectStateDefaults[] = {D3DBLEND_ONE, D3DBLEND_ZERO, FALSE, 0xFU, TRUE, D3DCMP_LESSEQUAL};
// Device thread: the two layers, and what an effect's draws put aside.
IDirect3DSurface9* g_effect_colour{};
IDirect3DSurface9* g_effect_trans{};
IDirect3DSurface9* g_plate_colour{};
IDirect3DSurface9* g_plate_trans{};
IDirect3DSurface9* g_effect_cur_trans{};  // the pair the current draw went to
std::uint32_t g_plate_pending{};
IDirect3DSurface9* g_effect_back{};
D3DVIEWPORT9 g_effect_viewport{};
bool g_effect_deferred{};
bool g_effect_filtered{};  // the draw after the colour tag was filtered out
std::uint32_t g_effect_pending{};
std::atomic<std::uint32_t> g_effect_copies{};
// Colour draws that stayed on the back buffer, and the last reason (1 no
// layers, 2 no render target, 3 size or multisampling, 4 SetRenderTarget).
std::atomic<std::uint32_t> g_effect_misses{};
std::atomic<std::uint32_t> g_effect_miss_reason{};

// Before the colour draw: onto the colour layer when it can take it (a
// single-sampled back buffer of its size: the draw shares the world's depth),
// else the draw stays on the back buffer as the game made it.
void BeginEffectColour(IDirect3DDevice9* device, bool plate)
{
    IDirect3DSurface9* const colour = plate ? g_plate_colour : g_effect_colour;
    g_effect_cur_trans = plate ? g_plate_trans : g_effect_trans;
    g_effect_deferred = false;
    g_effect_filtered = false;
    const auto miss = [](std::uint32_t reason) {
        ++g_effect_misses;
        g_effect_miss_reason = reason;
    };
    if (colour == nullptr || g_effect_cur_trans == nullptr)
    {
        miss(1);
        return;
    }
    if (FAILED(device->GetRenderTarget(0, &g_effect_back)) || g_effect_back == nullptr)
    {
        g_effect_back = nullptr;
        miss(2);
        return;
    }
    D3DSURFACE_DESC back{}, layer{};
    g_effect_back->GetDesc(&back);
    colour->GetDesc(&layer);
    const bool fits = back.Width == layer.Width && back.Height == layer.Height && back.MultiSampleType == D3DMULTISAMPLE_NONE;
    g_effect_deferred = fits && SUCCEEDED(device->GetViewport(&g_effect_viewport)) && SUCCEEDED(device->SetRenderTarget(0, colour));
    if (!g_effect_deferred) miss(fits ? 4 : 3);
    if (g_effect_deferred)
    {
        device->SetViewport(&g_effect_viewport);
        ++(plate ? g_plate_pending : g_effect_pending);
        ++g_effect_copies;
    }
    else
    {
        g_effect_back->Release();
        g_effect_back = nullptr;
    }
}

// Before the transmittance draw (its source factor already set): onto that
// layer, or nowhere when the colour draw stayed on the back buffer.
void BeginEffectTrans(IDirect3DDevice9* device)
{
    if (g_effect_deferred && !g_effect_filtered && SUCCEEDED(device->SetRenderTarget(0, g_effect_cur_trans)))
        device->SetViewport(&g_effect_viewport);
    else device->SetRenderState(D3DRS_COLORWRITEENABLE, 0);
}

void EndEffect(IDirect3DDevice9* device)
{
    if (g_effect_back != nullptr)
    {
        device->SetRenderTarget(0, g_effect_back);
        device->SetViewport(&g_effect_viewport);
        g_effect_back->Release();
        g_effect_back = nullptr;
    }
    g_effect_deferred = false;
}

// Water tags: SetClipPlane(kWaterTagBase | slot) runs the water handler at once
// where it lands in the stream (never held like the weather's tag). Slot 0xFF
// is the frame's begin; others index g_water_slots, written on the game thread.
constexpr DWORD kWaterTagBase = 0x57415400U;  // 'WAT'
constexpr DWORD kWaterBeginSlot = 0xFFU;
WaterHandler g_water_handler{};
WaterDraw g_water_slots[255]{};
std::uint32_t g_water_next{};
std::uint32_t g_water_draws{};
std::uint32_t g_water_frame{0xFFFFFFFFU};
bool IsWaterTag(DWORD index)
{
    return (index & ~0xFFU) == kWaterTagBase;
}
void HandleWaterTag(IDirect3DDevice9* device, DWORD index)
{
    if (g_water_handler == nullptr) return;
    const DWORD slot = index & 0xFFU;
    if (slot == kWaterBeginSlot) g_water_handler(device, kWaterBegin, nullptr);
    else g_water_handler(device, kWaterDrawn, &g_water_slots[slot]);
}

// On the device thread, where the tag lands in the stream.
void HandleStateTag(IDirect3DDevice9* device, DWORD tag)
{
    if (tag == kEffectColourTag || tag == kPlateColourTag || tag == kEffectTransTag || tag == kEffectEndTag)
    {
        t_external_draw = true;
        if (tag == kEffectColourTag || tag == kPlateColourTag) BeginEffectColour(device, tag == kPlateColourTag);
        else if (tag == kEffectTransTag) BeginEffectTrans(device);
        else EndEffect(device);
        t_external_draw = false;
        return;
    }
    if (tag == kSaveStencilTag)
    {
        if (g_stencil_block == nullptr)
        {
            t_external_draw = true;
            if (SUCCEEDED(device->BeginStateBlock()))
            {
                for (const D3DRENDERSTATETYPE state : kStencilStates) device->SetRenderState(state, 0);
                if (FAILED(device->EndStateBlock(&g_stencil_block))) g_stencil_block = nullptr;
            }
            t_external_draw = false;
        }
        if (g_stencil_block != nullptr) g_stencil_block->Capture();
        return;
    }
    if (tag == kRestoreStencilTag)
    {
        if (g_stencil_block != nullptr) g_stencil_block->Apply();
        return;
    }
    if (tag == kSaveStatesTag)
    {
        if (g_moment_block == nullptr)
        {
            t_external_draw = true;
            if (SUCCEEDED(device->BeginStateBlock()))
            {
                for (const D3DRENDERSTATETYPE state : kMomentStates) device->SetRenderState(state, 0);
                if (FAILED(device->EndStateBlock(&g_moment_block))) g_moment_block = nullptr;
            }
            t_external_draw = false;
        }
        if (g_moment_block != nullptr) g_moment_block->Capture();
    }
    else if (g_moment_block != nullptr)
    {
        g_moment_block->Apply();
    }
}

void* g_device{};
RTL_CRITICAL_SECTION* g_device_lock{};
int g_lock_scans{};
std::uint32_t g_draws{};
std::uint32_t g_triangles{};
std::uint32_t g_syncs{};
std::uint32_t g_waited_syncs{};

// The last value recorded for the states the impostor pass changes, for putting
// them back. Bound render target state, for redirecting a draw and returning.
constexpr std::uint32_t kUnknown = 0xCDCDCDCD;
std::uint32_t g_track_render[256];
// A weather tag waiting for the first interface draw, and the clip-plane
// calls after it (BTUI's draw tag comes right after the UI scene begins),
// held in order so they stay on top of the weather.
struct HeldPlane
{
    Device* device;
    DWORD index;
    float plane[4];
};
bool g_tag_pending{};

HeldPlane g_held[8]{};
int g_held_count{};
void FlushPendingTag();
extern int g_probe_frames;
unsigned long long PrintOf(IDirect3DVertexShader9* shader);
extern unsigned long long g_track_vs_print;
bool WantsWater();
void BeginWater(Device* device);
void AfterWater(Device* device, const WaterDraw& draw);
void ProbeDraw(const char* kind, UINT count);
void ProbeTarget(std::uint32_t surface);
void ProbeFrameEnd();
// Interface draws have no depth test and the interface's camera (a view near
// the origin). Some world draws have no depth test either (the light on the
// ground under a dropped item), and must stay under the weather.
inline bool InterfaceDraw()
{
    return g_track_render[D3DRS_ZENABLE] == D3DZB_FALSE && !g_view_is_world;
}
std::uint32_t g_track_stage[2][33];
std::uint32_t g_track_sampler[14];
std::uint32_t g_track_texture0{};
// Every stage's texture and texture-coordinate source (water draws project
// a render target through camera-space positions, on any stage).
std::uint32_t g_track_tex[8]{};
std::uint32_t g_track_tci[8]{};
std::uint32_t g_track_ttf[8]{};
std::uint32_t g_track_vs{}, g_track_ps{}, g_track_decl{}, g_track_fvf{};
bool g_track_uses_fvf{};
std::uint32_t g_track_rt{}, g_track_ds{};
// The recording-thread tracker above is intentionally ahead of the worker.
// Filters must use the target that the worker has actually bound for the draw
// being replayed, otherwise a target change in the next queued command can
// classify the current tree draw as an off-screen pass (or vice versa).
std::uint32_t g_device_rt{};
D3DVIEWPORT9 g_track_viewport{};
D3DMATRIX g_track_projection{};
bool g_have_projection{};
bool DeviceTargetIsPrimary()
{
    return g_device_rt == 0 || g_primary_rt == 0 || g_device_rt == g_primary_rt;
}
// Non-null while a real draw is being drawn into the atlas instead.
const float* g_redirect_crop{};
std::uint32_t g_frame{};
bool g_impostors_ready{};
int g_distance{};
bool g_impostors_failed{};
bool CreateAtlas(IDirect3DDevice9* device);
void FreeAtlas();

inline DWORD ThreadId()
{
    return __readfsdword(0x24);
}

inline bool Recording()
{
    if (!g_enabled || ThreadId() != g_owner) return false;
    // Inside a D3D call on this thread: the runtime is calling itself.
    return g_device_lock == nullptr || static_cast<DWORD>(reinterpret_cast<std::uintptr_t>(g_device_lock->OwningThread)) != g_owner;
}

void Publish()
{
    g_published.store(g_write, std::memory_order_release);
    if (g_worker_sleeping.load(std::memory_order_acquire)) SetEvent(g_wake);
}

// The device's API lock, when this thread holds it. A resource method can be
// entered with the lock taken by an outer one, and the worker needs that lock.
RTL_CRITICAL_SECTION* HeldDeviceLock(DWORD thread)
{
    if (g_device_lock != nullptr)
        return static_cast<DWORD>(reinterpret_cast<std::uintptr_t>(g_device_lock->OwningThread)) == thread ? g_device_lock : nullptr;
    if (g_device == nullptr || g_lock_scans >= 2000) return nullptr;
    ++g_lock_scans;
    auto* const base = static_cast<std::uint8_t*>(g_device);
    __try
    {
        for (std::uint32_t offset = 0x40; offset < 0x8000; offset += 4)
        {
            auto* const candidate = reinterpret_cast<RTL_CRITICAL_SECTION*>(base + offset);
            if (static_cast<DWORD>(reinterpret_cast<std::uintptr_t>(candidate->OwningThread)) == thread &&
                candidate->RecursionCount > 0 && candidate->RecursionCount < 64)
            {
                g_device_lock = candidate;
                return candidate;
            }
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        g_lock_scans = 2000;
    }
    return nullptr;
}

// The lock Sync must let go of before it waits: the one HeldDeviceLock finds,
// or else d3d9.dll's device API lock at device +4, which that scan (from +0x40,
// and what Recording relies on) never reaches. A Sync inside a D3D call, as
// when a Release frees a resource and the runtime calls a hooked method, would
// otherwise wait holding the lock the worker needs, and both stop.
RTL_CRITICAL_SECTION* LockToReleaseForSync(DWORD thread)
{
    if (RTL_CRITICAL_SECTION* const found = HeldDeviceLock(thread)) return found;
    if (g_device == nullptr) return nullptr;
    __try
    {
        auto* const candidate = reinterpret_cast<RTL_CRITICAL_SECTION*>(static_cast<std::uint8_t*>(g_device) + 4);
        if (static_cast<DWORD>(reinterpret_cast<std::uintptr_t>(candidate->OwningThread)) == thread &&
            candidate->RecursionCount > 0 && candidate->RecursionCount < 64)
            return candidate;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
    }
    return nullptr;
}

// Waits until everything recorded so far has reached the device.
void __stdcall Sync()
{
    const DWORD thread = ThreadId();
    if (thread == g_worker || g_ring == nullptr) return;
    std::uint32_t target;
    if (thread == g_owner)
    {
        target = g_write;
        if (g_published.load(std::memory_order_relaxed) != target) Publish();
        ++g_syncs;
    }
    else
    {
        target = g_published.load(std::memory_order_acquire);
    }
    const auto behind = [target] { return static_cast<std::int32_t>(g_read.load(std::memory_order_acquire) - target) < 0; };
    if (!behind()) return;
    if (thread == g_owner) ++g_waited_syncs;
    probe::Scope probe_scope(probe::kSyncWait);
    RTL_CRITICAL_SECTION* const held = thread == g_owner ? LockToReleaseForSync(thread) : nullptr;
    const LONG depth = held != nullptr ? held->RecursionCount : 0;
    for (LONG i = 0; i < depth; ++i) LeaveCriticalSection(held);
    while (behind()) _mm_pause();
    for (LONG i = 0; i < depth; ++i) EnterCriticalSection(held);
}

// A contiguous block for one command, header word included.
std::uint32_t* Reserve(Op op, std::uint32_t bytes)
{
    const std::uint32_t needed = bytes;
    std::uint32_t offset = g_write & kRingMask;
    const std::uint32_t tail = offset + needed > kRingBytes ? kRingBytes - offset : 0;
    const std::uint32_t total = needed + tail;
    if (kRingBytes - (g_write - g_read_seen) <= total)
    {
        Publish();
        do
        {
            g_read_seen = g_read.load(std::memory_order_acquire);
            if (kRingBytes - (g_write - g_read_seen) > total) break;
            _mm_pause();
        } while (true);
    }
    if (tail != 0)
    {
        *reinterpret_cast<std::uint32_t*>(g_ring + offset) = kWrap | (tail << 8);
        g_write += tail;
        offset = 0;
    }
    auto* const words = reinterpret_cast<std::uint32_t*>(g_ring + offset);
    words[0] = op | (needed << 8);
    g_write += needed;
    return words;
}

template <typename Pointer>
inline std::uint32_t Word(Pointer* pointer)
{
    return static_cast<std::uint32_t>(reinterpret_cast<std::uintptr_t>(pointer));
}

template <typename T>
inline T* Pointer(std::uint32_t word)
{
    return reinterpret_cast<T*>(static_cast<std::uintptr_t>(word));
}

HRESULT __stdcall SetRenderState(Device* device, D3DRENDERSTATETYPE state, DWORD value)
{
    if (t_external_draw)
    {
        // btmod's own pass: nothing of it is the game's.
    }
    else if (state == D3DRS_FOGCOLOR)
        g_game_fog_colour = value;
    if (!Recording())
    {
        Sync();
        return d.set_render_state(device, state, value);
    }
    if (static_cast<std::uint32_t>(state) < 256) g_track_render[state] = value;
    auto* const w = Reserve(kRenderState, 16);
    w[1] = Word(device);
    w[2] = state;
    w[3] = value;
    return D3D_OK;
}

HRESULT __stdcall SetTextureStage(Device* device, DWORD stage, D3DTEXTURESTAGESTATETYPE type, DWORD value)
{
    if (!Recording())
    {
        Sync();
        return d.set_texture_stage(device, stage, type, value);
    }
    if (stage < 2 && static_cast<std::uint32_t>(type) < 33) g_track_stage[stage][type] = value;
    if (stage < 8 && type == D3DTSS_TEXCOORDINDEX) g_track_tci[stage] = value;
    if (stage < 8 && type == D3DTSS_TEXTURETRANSFORMFLAGS) g_track_ttf[stage] = value;
    auto* const w = Reserve(kTextureStage, 20);
    w[1] = Word(device);
    w[2] = stage;
    w[3] = type;
    w[4] = value;
    return D3D_OK;
}

HRESULT __stdcall SetSampler(Device* device, DWORD sampler, D3DSAMPLERSTATETYPE type, DWORD value)
{
    if (!Recording())
    {
        Sync();
        return g.set_sampler(device, sampler, type, value);
    }
    if (sampler == 0 && static_cast<std::uint32_t>(type) < 14) g_track_sampler[type] = value;
    auto* const w = Reserve(kSampler, 20);
    w[1] = Word(device);
    w[2] = sampler;
    w[3] = type;
    w[4] = value;
    return D3D_OK;
}

HRESULT __stdcall SetTexture(Device* device, DWORD stage, IDirect3DBaseTexture9* texture)
{
    if (!Recording())
    {
        Sync();
        return g.set_texture(device, stage, texture);
    }
    if (stage == 0) g_track_texture0 = Word(texture);
    if (stage < 8) g_track_tex[stage] = Word(texture);
    auto* const w = Reserve(kTexture, 16);
    w[1] = Word(device);
    w[2] = stage;
    w[3] = Word(texture);
    return D3D_OK;
}

// The game's current world and view transforms (name plate test).
D3DMATRIX g_track_world{};
D3DMATRIX g_track_view{};

// True when the draw being made faces the camera exactly: world x view keeps
// each axis on one axis of the view (any order, any scale). Name plates are
// billboards; a glow plane on the ground is not.
bool FacesCamera()
{
    const float* const w = &g_track_world._11;
    const float* const v = &g_track_view._11;
    for (int i = 0; i < 3; ++i)
    {
        float row[3];
        for (int j = 0; j < 3; ++j) row[j] = w[i * 4] * v[j] + w[i * 4 + 1] * v[4 + j] + w[i * 4 + 2] * v[8 + j];
        const float length2 = row[0] * row[0] + row[1] * row[1] + row[2] * row[2];
        const float biggest = std::max({row[0] * row[0], row[1] * row[1], row[2] * row[2]});
        // Within about 4 degrees.
        if (length2 <= 0.0f || biggest < 0.995f * length2) return false;
    }
    return true;
}

// The scene camera from a view matrix. The UI sets a view near the origin.
void NoteView(const D3DMATRIX& m)
{
    g_view_is_world = false;
    if (m._41 * m._41 + m._42 * m._42 + m._43 * m._43 < 2500.0f) return;
    if (!OnPrimaryTarget()) return;
    g_view_is_world = true;
    g_world_frame = g_frame;
    g_world_view = m;
    g_world_projection = g_current_projection;
    g_have_world_matrices = true;
    g_camera[0] = -(m._41 * m._11 + m._42 * m._12 + m._43 * m._13);
    g_camera[1] = -(m._41 * m._21 + m._42 * m._22 + m._43 * m._23);
    g_camera[2] = -(m._41 * m._31 + m._42 * m._32 + m._43 * m._33);
    g_camera[3] = m._13;
    g_camera[4] = m._23;
    g_camera[5] = m._33;
    g_have_camera = true;
}

// a = a * b for row-vector 4x4 matrices.
void MultiplyInPlace(float* a, const float* b)
{
    const __m128 b0 = _mm_loadu_ps(b);
    const __m128 b1 = _mm_loadu_ps(b + 4);
    const __m128 b2 = _mm_loadu_ps(b + 8);
    const __m128 b3 = _mm_loadu_ps(b + 12);
    for (int i = 0; i < 4; ++i)
    {
        const float* const row = a + i * 4;
        const __m128 result = _mm_add_ps(_mm_add_ps(_mm_add_ps(
            _mm_mul_ps(_mm_set1_ps(row[0]), b0), _mm_mul_ps(_mm_set1_ps(row[1]), b1)),
            _mm_mul_ps(_mm_set1_ps(row[2]), b2)), _mm_mul_ps(_mm_set1_ps(row[3]), b3));
        _mm_storeu_ps(a + i * 4, result);
    }
}

HRESULT __stdcall SetTransform(Device* device, D3DTRANSFORMSTATETYPE state, const D3DMATRIX* matrix)
{
    if (state == D3DTS_VIEW)
    {
        NoteView(*matrix);
        g_track_view = *matrix;
    }
    if (state == D3DTS_WORLD) g_track_world = *matrix;
    if (state == D3DTS_PROJECTION)
    {
        g_current_projection = *matrix;
        if (g_view_is_world) g_world_projection = *matrix;
    }
    if (!Recording())
    {
        Sync();
        return d.set_transform(device, state, matrix);
    }
    if (state == D3DTS_PROJECTION)
    {
        g_track_projection = *matrix;
        g_have_projection = true;
    }
    auto* const w = Reserve(kTransform, 12 + 64);
    w[1] = Word(device);
    w[2] = state;
    std::memcpy(w + 3, matrix, 64);
    if (g_redirect_crop != nullptr && state == D3DTS_PROJECTION) MultiplyInPlace(reinterpret_cast<float*>(w + 3), g_redirect_crop);
    return D3D_OK;
}

HRESULT __stdcall SetViewport(Device* device, const D3DVIEWPORT9* viewport)
{
    if (!Recording())
    {
        Sync();
        return d.set_viewport(device, viewport);
    }
    g_track_viewport = *viewport;
    auto* const w = Reserve(kViewport, 8 + sizeof(D3DVIEWPORT9));
    w[1] = Word(device);
    std::memcpy(w + 2, viewport, sizeof(D3DVIEWPORT9));
    return D3D_OK;
}

HRESULT __stdcall SetMaterial(Device* device, const D3DMATERIAL9* material)
{
    if (!Recording())
    {
        Sync();
        return d.set_material(device, material);
    }
    auto* const w = Reserve(kMaterial, 8 + sizeof(D3DMATERIAL9));
    w[1] = Word(device);
    std::memcpy(w + 2, material, sizeof(D3DMATERIAL9));
    return D3D_OK;
}

// The lights as the device has them, kept on the thread driving it (GetLight
// does not answer on this device): for draw filters.
constexpr DWORD kTrackedLights = 32;
D3DLIGHT9 g_dev_lights[kTrackedLights]{};
BOOL g_dev_light_on[kTrackedLights]{};
inline void TrackLight(DWORD index, const D3DLIGHT9* light)
{
    if (index < kTrackedLights && light != nullptr) g_dev_lights[index] = *light;
}
inline void TrackLightEnable(DWORD index, BOOL enable)
{
    if (index < kTrackedLights) g_dev_light_on[index] = enable;
}

HRESULT __stdcall SetLight(Device* device, DWORD index, const D3DLIGHT9* light)
{
    if (!Recording())
    {
        Sync();
        TrackLight(index, light);
        return d.set_light(device, index, light);
    }
    auto* const w = Reserve(kLight, 12 + sizeof(D3DLIGHT9));
    w[1] = Word(device);
    w[2] = index;
    std::memcpy(w + 3, light, sizeof(D3DLIGHT9));
    return D3D_OK;
}

HRESULT __stdcall LightEnable(Device* device, DWORD index, BOOL enable)
{
    if (!Recording())
    {
        Sync();
        TrackLightEnable(index, enable);
        return d.light_enable(device, index, enable);
    }
    auto* const w = Reserve(kLightEnable, 16);
    w[1] = Word(device);
    w[2] = index;
    w[3] = enable;
    return D3D_OK;
}

bool IsTag(DWORD index)
{
    return g_tag_handler != nullptr && (index & ~kTagMask) == kTagBase;
}


std::uint32_t g_tag_flushed_frame{~0U};
std::uint32_t g_plate_layered{};
std::uint32_t g_plate_late{};
void FlushPendingTag()
{
    if (!g_tag_pending) return;
    g_tag_pending = false;
    g_tag_flushed_frame = g_frame;
    for (int i = 0; i < g_held_count; ++i)
    {
        auto* const w = Reserve(kClipPlane, 12 + 16);
        w[1] = Word(g_held[i].device);
        w[2] = g_held[i].index;
        std::memcpy(w + 3, g_held[i].plane, 16);
    }
    g_held_count = 0;
    Publish();
}

HRESULT __stdcall SetClipPlane(Device* device, DWORD index, const float* plane)
{
    if (!Recording())
    {
        Sync();
        if (IsStateTag(index))
        {
            HandleStateTag(device, index);
            return D3D_OK;
        }
        if (IsWaterTag(index))
        {
            HandleWaterTag(device, index);
            return D3D_OK;
        }
        if (IsTag(index))
        {
            g_tag_handler(device, index & kTagMask);
            return D3D_OK;
        }
        return d.set_clip_plane(device, index, plane);
    }
    if (IsTag(index))
    {
        // Held back until the interface really starts drawing (or Present):
        // the game still draws some world after the interface scene begins
        // (lights on the ground under items, glow sprites), and those must be
        // under the weather, not over it.
        FlushPendingTag();
        g_tag_pending = true;
        g_held[0] = {device, index, {}};
        g_held_count = 1;
        return D3D_OK;
    }
    if (g_tag_pending && !IsStateTag(index) && !IsWaterTag(index))
    {
        if (g_held_count < 8)
        {
            g_held[g_held_count] = {device, index, {}};
            std::memcpy(g_held[g_held_count].plane, plane, 16);
            ++g_held_count;
            return D3D_OK;
        }
        FlushPendingTag();
    }
    auto* const w = Reserve(kClipPlane, 12 + 16);
    w[1] = Word(device);
    w[2] = index;
    std::memcpy(w + 3, plane, 16);
    return D3D_OK;
}

HRESULT __stdcall SetScissor(Device* device, const RECT* rect)
{
    if (!Recording())
    {
        Sync();
        return d.set_scissor(device, rect);
    }
    auto* const w = Reserve(kScissor, 8 + sizeof(RECT));
    w[1] = Word(device);
    std::memcpy(w + 2, rect, sizeof(RECT));
    return D3D_OK;
}

HRESULT __stdcall SetVertexShaderHook(Device* device, IDirect3DVertexShader9* shader)
{
    if (!Recording())
    {
        Sync();
        return d.set_vertex_shader(device, shader);
    }
    g_track_vs = Word(shader);
    g_track_vs_print = PrintOf(shader);
    auto* const w = Reserve(kVertexShader, 12);
    w[1] = Word(device);
    w[2] = Word(shader);
    return D3D_OK;
}

HRESULT __stdcall SetPixelShaderRecord(Device* device, IDirect3DPixelShader9* shader)
{
    if (!Recording())
    {
        Sync();
        return g.set_pixel_shader(device, shader);
    }
    g_track_ps = Word(shader);
    auto* const w = Reserve(kPixelShader, 12);
    w[1] = Word(device);
    w[2] = Word(shader);
    return D3D_OK;
}

HRESULT __stdcall SetDeclaration(Device* device, IDirect3DVertexDeclaration9* declaration)
{
    if (!Recording())
    {
        Sync();
        return d.set_declaration(device, declaration);
    }
    g_track_decl = Word(declaration);
    g_track_uses_fvf = false;
    auto* const w = Reserve(kDeclaration, 12);
    w[1] = Word(device);
    w[2] = Word(declaration);
    return D3D_OK;
}

HRESULT __stdcall SetFvf(Device* device, DWORD fvf)
{
    if (!Recording())
    {
        Sync();
        return d.set_fvf(device, fvf);
    }
    g_track_fvf = fvf;
    g_track_uses_fvf = true;
    auto* const w = Reserve(kFvf, 12);
    w[1] = Word(device);
    w[2] = fvf;
    return D3D_OK;
}

HRESULT __stdcall SetStream(Device* device, UINT stream, IDirect3DVertexBuffer9* buffer, UINT offset, UINT stride)
{
    if (!Recording())
    {
        Sync();
        return d.set_stream(device, stream, buffer, offset, stride);
    }
    auto* const w = Reserve(kStream, 24);
    w[1] = Word(device);
    w[2] = stream;
    w[3] = Word(buffer);
    w[4] = offset;
    w[5] = stride;
    return D3D_OK;
}

HRESULT __stdcall SetIndices(Device* device, IDirect3DIndexBuffer9* buffer)
{
    if (!Recording())
    {
        Sync();
        return d.set_indices(device, buffer);
    }
    auto* const w = Reserve(kIndices, 12);
    w[1] = Word(device);
    w[2] = Word(buffer);
    return D3D_OK;
}

// c0-c3 as last set (a highlighted draw replays them scaled).
void TrackWvp(UINT start, const float* data, UINT count)
{
    for (UINT r = start; r < start + count && r < 4; ++r) std::memcpy(g_track_wvp + r * 4, data + (r - start) * 4, 16);
}

HRESULT __stdcall SetVsConstantF(Device* device, UINT start, const float* data, UINT count)
{
    if (!Recording())
    {
        Sync();
        if (start < 4 && !t_external_draw) TrackWvp(start, data, count);
        return d.set_vs_constant_f(device, start, data, count);
    }
    auto* const w = Reserve(kVsConstantF, 16 + count * 16);
    w[1] = Word(device);
    w[2] = start;
    w[3] = count;
    std::memcpy(w + 4, data, count * 16);
    if (g_redirect_crop != nullptr && start == 0 && count >= 4)
    {
        // c0-c3 hold transpose(world * view * projection).
        auto* const registers = reinterpret_cast<float*>(w + 4);
        float matrix[16];
        for (int r = 0; r < 4; ++r) for (int c = 0; c < 4; ++c) matrix[r * 4 + c] = registers[c * 4 + r];
        MultiplyInPlace(matrix, g_redirect_crop);
        for (int r = 0; r < 4; ++r) for (int c = 0; c < 4; ++c) registers[c * 4 + r] = matrix[r * 4 + c];
    }
    if (start < 4 && !t_external_draw) TrackWvp(start, reinterpret_cast<const float*>(w + 4), count);
    return D3D_OK;
}

HRESULT __stdcall SetPsConstantF(Device* device, UINT start, const float* data, UINT count)
{
    if (!Recording())
    {
        Sync();
        return d.set_ps_constant_f(device, start, data, count);
    }
    auto* const w = Reserve(kPsConstantF, 16 + count * 16);
    w[1] = Word(device);
    w[2] = start;
    w[3] = count;
    std::memcpy(w + 4, data, count * 16);
    return D3D_OK;
}

HRESULT __stdcall SetRenderTargetHook(Device* device, DWORD index, IDirect3DSurface9* surface)
{
    if (index == 0 && ThreadId() == g_owner)
    {
        g_game_rt = Word(surface);
        g_view_is_world = false;
    }
    if (!Recording())
    {
        Sync();
        return d.set_render_target(device, index, surface);
    }
    if (index == 0) g_track_rt = Word(surface);
    if (index == 0 && g_probe_frames > 0) ProbeTarget(Word(surface));
    auto* const w = Reserve(kRenderTarget, 16);
    w[1] = Word(device);
    w[2] = index;
    w[3] = Word(surface);
    return D3D_OK;
}

HRESULT __stdcall SetDepthStencil(Device* device, IDirect3DSurface9* surface)
{
    if (surface != nullptr && surface == g_depth_from.load(std::memory_order_acquire))
    {
        IDirect3DSurface9* const to = g_depth_to.load(std::memory_order_acquire);
        if (to != nullptr) surface = to;
    }
    if (ThreadId() == g_owner) g_track_ds = Word(surface);
    if (!Recording())
    {
        Sync();
        return d.set_depth_stencil(device, surface);
    }
    g_track_ds = Word(surface);
    auto* const w = Reserve(kDepthStencil, 12);
    w[1] = Word(device);
    w[2] = Word(surface);
    return D3D_OK;
}

HRESULT __stdcall BeginSceneHook(Device* device)
{
    if (!Recording())
    {
        Sync();
        return d.begin_scene(device);
    }
    Reserve(kBeginScene, 8)[1] = Word(device);
    return D3D_OK;
}

HRESULT __stdcall EndSceneHook(Device* device)
{
    if (!Recording())
    {
        Sync();
        return d.end_scene(device);
    }
    Reserve(kEndScene, 8)[1] = Word(device);
    Publish();
    return D3D_OK;
}

HRESULT __stdcall ClearHook(Device* device, DWORD count, const D3DRECT* rects, DWORD flags, D3DCOLOR color, float z, DWORD stencil)
{
    if ((flags & D3DCLEAR_ZBUFFER) != 0 && ThreadId() == g_owner && g_track_ds != 0 &&
        g_track_ds == Word(g_depth_to.load(std::memory_order_acquire)))
    {
        g_world_depth_drawn = false;
        g_world_depth_elsewhere = 0;
    }
    if (!Recording() || count != 0)
    {
        Sync();
        return d.clear(device, count, rects, flags, color, z, stencil);
    }
    auto* const w = Reserve(kClear, 24);
    w[1] = Word(device);
    w[2] = flags;
    w[3] = color;
    std::memcpy(w + 4, &z, 4);
    w[5] = stencil;
    Publish();
    return D3D_OK;
}

// The draw filter, on the thread driving the device.
inline bool Filtered(Device* device, const DrawCall& call)
{
    const DrawFilter filter = g_draw_filter.load(std::memory_order_acquire);
    return filter != nullptr && !t_external_draw && filter(device, call);
}

inline void PutRender(std::uint32_t device, std::uint32_t state, std::uint32_t value)
{
    auto* const w = Reserve(kRenderState, 16);
    w[1] = device; w[2] = state; w[3] = value;
}

// Depth for world draws that write none: the game draws some geometry with no
// depth write (blended terrain where two zones meet, and opaque hill and
// terrain pieces around towns), so a pass reading depth sees what is behind
// it (settled snow left whole hills bare). While on, each such draw on the back buffer is
// recorded a second time into depth only: no colour, alpha tested so only its
// visible pixels count. The picture is unchanged. Not before the frame's first
// depth-writing draw: the sky comes first and stays sky.
bool g_blend_depth{};
bool g_frame_wrote_depth{};
std::uint32_t g_blend_depth_draws{};
std::uint32_t g_blend_depth_triangles{};

// A state on the device now (recording: into the stream).
void RawSet(Device* device, D3DRENDERSTATETYPE state, DWORD value)
{
    if (Recording()) PutRender(Word(device), state, value);
    else d.set_render_state(device, state, value);
}

void EmitStateTag(Device* device, DWORD tag)
{
    static const float kNoPlane[4]{};
    SetClipPlane(device, tag, kNoPlane);
}

bool WantsBlendDepth(UINT triangles)
{
    const std::uint32_t zwrite = g_track_render[D3DRS_ZWRITEENABLE];
    if (zwrite == TRUE)
    {
        g_frame_wrote_depth = true;
        return false;
    }
    const std::uint32_t ztest = g_track_render[D3DRS_ZENABLE];
    // Additive draws are light (the glow under a dropped item, spell
    // effects): no surface, so no depth (it showed as an unsnowed square).
    // So are the guide markers' glows and plate glows (dest blend DESTALPHA).
    const bool additive = g_track_render[D3DRS_ALPHABLENDENABLE] == TRUE &&
        (g_track_render[D3DRS_DESTBLEND] == D3DBLEND_ONE || g_track_render[D3DRS_DESTBLEND] == D3DBLEND_DESTALPHA);
    if (!g_blend_depth || !g_frame_wrote_depth || zwrite != FALSE || ztest == kUnknown || ztest == D3DZB_FALSE ||
        additive || !OnPrimaryTarget())
        return false;
    // Spell effects, auras and glows are blended with the game's fog off;
    // the terrain this is for is fogged. An effect is no surface: its depth
    // (at any alpha cut-off) left a hard-edged hole in the haze and snow round
    // it. Effects are laid over the weather instead (WantsEffect).
    if (g_track_render[D3DRS_FOGENABLE] != TRUE) return false;
    ++g_blend_depth_draws;
    g_blend_depth_triangles += triangles;
    return true;
}

void BeginDepthOnly(Device* device)
{
    EmitStateTag(device, kSaveStatesTag);
    RawSet(device, D3DRS_COLORWRITEENABLE, 0);
    RawSet(device, D3DRS_ZWRITEENABLE, TRUE);
    RawSet(device, D3DRS_ALPHATESTENABLE, TRUE);
    // Low: every visibly drawn pixel counts. At half, the soft edges of name
    // plate letters kept the depth behind them and the fog cut them jagged.
    RawSet(device, D3DRS_ALPHAREF, 0x10);
    RawSet(device, D3DRS_ALPHAFUNC, D3DCMP_GREATEREQUAL);
    // The game offsets decal and blend-layer terrain toward the eye (slope
    // scaled); written into depth that bent the surface, and settled snow saw
    // whole terrain triangles as steep. The true depth, no offset.
    RawSet(device, D3DRS_DEPTHBIAS, 0);
    RawSet(device, D3DRS_SLOPESCALEDEPTHBIAS, 0);
}

// Back to exactly what was set (the game's renderer skips states it believes are set).
void EndDepthOnly(Device* device)
{
    EmitStateTag(device, kRestoreStatesTag);
}

// Highlighted figures (SetFigureHighlight): inside a picked figure's draw on
// the back buffer, with its c0-c3 as last set and its bound on screen.
FigureQuery g_highlight_query{};
HighlightHandler g_highlight_handler{};
int g_in_highlight{};
float g_highlight_screen[4]{};
int g_highlight_figure{};
float g_highlight_world[4]{};  // root position xyz, bound radius
float g_highlight_vp[16]{};

// Figure marks: inside the game's skinned draw, on the back buffer.
bool g_figure_marks{};
int g_in_figure{};
int g_in_plate{};
// The water pass marks figures too (water drawn in the last frames), so foam
// and the soft shore stay off a swimmer's body.
bool g_water_figure_marks{};
bool WantsFigureMark()
{
    // Solid parts only: a figure's glow planes (an NPC book's light on the
    // ground) write no depth and must not keep the snow off the ground.
    return (g_figure_marks || g_water_figure_marks) && g_in_figure > 0 && OnPrimaryTarget() && g_track_render[D3DRS_ZWRITEENABLE] == TRUE &&
        g_track_render[D3DRS_ALPHABLENDENABLE] != TRUE;  // nor blended (a carried book's glow plane)
}

void BeginFigureMark(Device* device)
{
    EmitStateTag(device, kSaveStencilTag);
    RawSet(device, D3DRS_STENCILENABLE, TRUE);
    RawSet(device, D3DRS_TWOSIDEDSTENCILMODE, FALSE);
    RawSet(device, D3DRS_STENCILFUNC, D3DCMP_ALWAYS);
    RawSet(device, D3DRS_STENCILPASS, D3DSTENCILOP_REPLACE);
    RawSet(device, D3DRS_STENCILFAIL, D3DSTENCILOP_KEEP);
    RawSet(device, D3DRS_STENCILZFAIL, D3DSTENCILOP_KEEP);
    RawSet(device, D3DRS_STENCILREF, kFigureStencil);
    RawSet(device, D3DRS_STENCILMASK, 0xFFFFFFFFU);
    RawSet(device, D3DRS_STENCILWRITEMASK, kFigureStencil);
}

void EndFigureMark(Device* device)
{
    EmitStateTag(device, kRestoreStencilTag);
}


// Vertex shader fingerprints (FNV-1a over the instruction words, comments
// skipped: the same fingerprint the earlier lighting proxy used), per shader
// object, worked out the first time the game binds each one.
struct ShaderPrint
{
    std::uint32_t shader;
    unsigned long long print;
};
ShaderPrint g_shader_prints[128]{};
int g_shader_print_count{};
unsigned long long g_track_vs_print{};

unsigned long long Fingerprint(const DWORD* words, unsigned count)
{
    if (count < 2) return 0;
    const unsigned major = (words[0] >> 8) & 255;
    unsigned long long hash = 14695981039346656037ULL;
    auto append = [&](DWORD word) {
        for (unsigned b = 0; b < 4; ++b)
        {
            hash ^= (word >> (8 * b)) & 255;
            hash *= 1099511628211ULL;
        }
    };
    append(words[0]);
    for (unsigned i = 1; i < count;)
    {
        const DWORD word = words[i];
        const unsigned op = word & 65535;
        unsigned n = 0;
        if (op == D3DSIO_COMMENT)
        {
            n = (word >> 16) & 32767;
            if (n >= count - i) return 0;
            i += 1 + n;
            continue;
        }
        if (major >= 2) n = (word >> 24) & 15;
        else
            switch (op)
            {
            case 0: case 0xfffd: case 0xffff: n = 0; break;
            case 1: case 6: case 7: case 14: case 15: case 16: case 19: case 31: case 78: case 79: n = 2; break;
            case 2: case 3: case 5: case 8: case 9: case 10: case 11: case 12: case 13: case 17: case 20: case 21: case 22:
            case 23: case 24: n = 3; break;
            case 4: case 18: case 80: n = 4; break;
            case 64: case 65: n = 1; break;
            case 66: n = words[0] == 0xffff0104 ? 2 : 1; break;
            case 81: n = 5; break;
            default: return 0;
            }
        if (n >= count - i) return 0;
        for (unsigned j = 0; j <= n; ++j) append(words[i + j]);
        i += n + 1;
        if (op == D3DSIO_END) return i == count ? hash : 0;
    }
    return 0;
}

// Game thread, while recording.
unsigned long long PrintOf(IDirect3DVertexShader9* shader)
{
    if (shader == nullptr) return 0;
    const std::uint32_t word = Word(shader);
    for (int i = 0; i < g_shader_print_count; ++i)
        if (g_shader_prints[i].shader == word) return g_shader_prints[i].print;
    Sync();
    unsigned long long print = 0;
    UINT bytes = 0;
    if (SUCCEEDED(shader->GetFunction(nullptr, &bytes)) && bytes >= 8 && bytes < 65536)
    {
        std::vector<DWORD> words(bytes / 4);
        if (SUCCEEDED(shader->GetFunction(words.data(), &bytes))) print = Fingerprint(words.data(), bytes / 4);
    }
    // A full table forgets the oldest (shader objects are few and long lived).
    if (g_shader_print_count == 128)
    {
        std::memmove(g_shader_prints, g_shader_prints + 1, sizeof(ShaderPrint) * 127);
        g_shader_print_count = 127;
    }
    g_shader_prints[g_shader_print_count++] = {word, print};
    if (g_log != nullptr && print == kWaterShader) g_log(L"[d3d-queue] water vertex shader seen");
    return print;
}

bool WantsWater()
{
    return g_water_handler != nullptr && g_track_vs_print == kWaterShader && g_view_is_world && OnPrimaryTarget() &&
        g_track_render[D3DRS_ZWRITEENABLE] != TRUE;
}

// Before a water draw: the frame's begin tag the first time.
void BeginWater(Device* device)
{
    if (g_water_frame == g_frame) return;
    g_water_frame = g_frame;
    static const float kNoPlane[4]{};
    SetClipPlane(device, kWaterTagBase | kWaterBeginSlot, kNoPlane);
}

// After a water draw: its slot and tag.
void AfterWater(Device* device, const WaterDraw& draw)
{
    ++g_water_draws;
    const std::uint32_t slot = g_water_next;
    g_water_next = (g_water_next + 1) % 255;
    g_water_slots[slot] = draw;
    g_water_slots[slot].proj11 = g_world_projection._11;
    g_water_slots[slot].proj22 = g_world_projection._22;
    static const float kNoPlane[4]{};
    SetClipPlane(device, kWaterTagBase | slot, kNoPlane);
}

// Water probe: for a few frames, every draw that projects a texture through
// camera-space coordinates (how the game's water samples its reflection), and
// every render target switch, go to the log.
int g_probe_frames{};
std::uint32_t g_probe_draw{};
std::uint32_t g_probe_seen_tex[64]{};
int g_probe_seen_count{};

void ProbeLine(const char* text)
{
    if (g_log == nullptr) return;
    wchar_t wide[600];
    int i = 0;
    for (; text[i] != 0 && i < 599; ++i) wide[i] = static_cast<wchar_t>(text[i]);
    wide[i] = 0;
    g_log(wide);
}

void ProbeTexture(std::uint32_t word)
{
    if (word == 0) return;
    for (int i = 0; i < g_probe_seen_count; ++i)
        if (g_probe_seen_tex[i] == word) return;
    if (g_probe_seen_count < 64) g_probe_seen_tex[g_probe_seen_count++] = word;
    auto* const texture = Pointer<IDirect3DBaseTexture9>(word);
    char line[200];
    if (texture->GetType() == D3DRTYPE_TEXTURE)
    {
        D3DSURFACE_DESC desc{};
        static_cast<IDirect3DTexture9*>(texture)->GetLevelDesc(0, &desc);
        std::snprintf(line, sizeof(line), "[water probe] texture %08x %ux%u usage %lx format %d pool %d levels %lu", word,
            desc.Width, desc.Height, desc.Usage, static_cast<int>(desc.Format), static_cast<int>(desc.Pool),
            static_cast<unsigned long>(texture->GetLevelCount()));
    }
    else
        std::snprintf(line, sizeof(line), "[water probe] texture %08x type %d", word, static_cast<int>(texture->GetType()));
    ProbeLine(line);
}

void ProbeDraw(const char* kind, UINT count)
{
    if (g_probe_frames <= 0) return;
    ++g_probe_draw;
    int stage = -1;
    for (int i = 0; i < 8; ++i)
        if (g_track_tex[i] != 0 && g_track_tci[i] != kUnknown && (g_track_tci[i] >> 16) != 0)
        {
            stage = i;
            break;
        }
    char line[600];
    std::snprintf(line, sizeof(line),
        "[water probe] draw %u %s n=%u rt=%08x%s world=%d stage=%d tex=%08x tci=%lx ttf=%lx tex0=%08x z=%lx zw=%lx ab=%lx %lx/%lx at=%lx "
        "clip=%lx fog=%lx cull=%lx stencil=%lx fvf=%lx%s vs=%08x ps=%08x op0=%lx op1=%lx w=%.0f,%.0f,%.0f",
        g_probe_draw, kind, count, g_track_rt, OnPrimaryTarget() ? " (back)" : "", g_view_is_world ? 1 : 0, stage,
        stage >= 0 ? g_track_tex[stage] : g_track_tex[1], stage >= 0 ? g_track_tci[stage] : g_track_tci[1],
        stage >= 0 ? g_track_ttf[stage] : g_track_ttf[1], g_track_tex[0], g_track_render[D3DRS_ZENABLE],
        g_track_render[D3DRS_ZWRITEENABLE], g_track_render[D3DRS_ALPHABLENDENABLE], g_track_render[D3DRS_SRCBLEND],
        g_track_render[D3DRS_DESTBLEND], g_track_render[D3DRS_ALPHATESTENABLE], g_track_render[D3DRS_CLIPPLANEENABLE],
        g_track_render[D3DRS_FOGENABLE], g_track_render[D3DRS_CULLMODE], g_track_render[D3DRS_STENCILENABLE], g_track_fvf,
        g_track_uses_fvf ? "" : " (decl)", g_track_vs, g_track_ps, g_track_stage[0][D3DTSS_COLOROP],
        g_track_stage[1][D3DTSS_COLOROP], g_track_world._41, g_track_world._42, g_track_world._43);
    ProbeLine(line);
    for (int i = 0; i < 8; ++i) ProbeTexture(g_track_tex[i]);
}

void ProbeTarget(std::uint32_t surface)
{
    if (g_probe_frames <= 0) return;
    char line[160];
    std::snprintf(line, sizeof(line), "[water probe] target %08x at draw %u%s", surface, g_probe_draw,
        surface == g_primary_rt ? " (back)" : "");
    ProbeLine(line);
}

void ProbeFrameEnd()
{
    if (g_probe_frames <= 0) return;
    char line[120];
    std::snprintf(line, sizeof(line), "[water probe] frame end, %u draws", g_probe_draw);
    ProbeLine(line);
    g_probe_draw = 0;
    --g_probe_frames;
}

// Plate marks: name plates (see RigidDrawHook) are drawn a second time into
// the stencil only. They used to get depth like other blended draws: then
// the fog greyed them by their own distance, any plate the figure test
// missed was frosted by the snow pass (white boxes, a grain over the
// letters), and a plate drawn after a nearer one lost the letters where
// the two overlapped.
bool g_plate_marks{};
std::uint32_t g_plate_draws{};
std::uint32_t g_plate_away{};
// If the native alpha test already rejects transparent texels, let the visible
// draw write its own stencil. Replaying it with a different cutoff punches
// glyph-shaped holes in the weather wherever the native draw discarded pixels.
bool PlateUsesNativeCoverage()
{
    if (g_track_render[D3DRS_ALPHATESTENABLE] != TRUE) return false;
    const DWORD ref = g_track_render[D3DRS_ALPHAREF];
    switch (g_track_render[D3DRS_ALPHAFUNC])
    {
    case D3DCMP_NEVER:
    case D3DCMP_GREATER: return true;
    case D3DCMP_EQUAL:
    case D3DCMP_GREATEREQUAL: return ref != kUnknown && ref > 0;
    case D3DCMP_NOTEQUAL: return ref == 0;
    default: return false;
    }
}

bool WantsPlateMark()
{
    if (!g_plate_marks || g_in_plate == 0 || !OnPrimaryTarget()) return false;
    // Keep the game's own stencil test when a special pass uses one.
    if (g_track_render[D3DRS_STENCILENABLE] == TRUE) return false;
    // Plates are pre-lit text quads. A lit mesh hung under the figure is a
    // spell effect (Magic Shield's swirl): marked, the weather left its whole
    // footprint bare, a hard flat slab of unfogged water or ground.
    if (g_track_uses_fvf && (g_track_fvf & D3DFVF_NORMAL) != 0) return false;
    // Plates are billboards. A shaderless part of a figure that doesn't face
    // the camera is something else: the glow a book NPC casts on the ground.
    if (!FacesCamera())
    {
        ++g_plate_away;
        return false;
    }
    // Not a glow (additive), and only where the plate can be hidden by the world.
    const bool additive = g_track_render[D3DRS_ALPHABLENDENABLE] == TRUE &&
        (g_track_render[D3DRS_DESTBLEND] == D3DBLEND_ONE || g_track_render[D3DRS_DESTBLEND] == D3DBLEND_DESTALPHA);
    const std::uint32_t ztest = g_track_render[D3DRS_ZENABLE];
    // A copy after a depth-writing draw can fail the depth test against itself.
    // Only mark those draws in place, with their original alpha and depth tests.
    return (g_track_render[D3DRS_ZWRITEENABLE] != TRUE || PlateUsesNativeCoverage()) &&
        (g_track_render[D3DRS_COLORWRITEENABLE] & 0x7) != 0 && !additive && ztest != kUnknown && ztest != D3DZB_FALSE;
}

// Effects: a blended world draw with the game's fog off and no depth write
// (spell effects, auras, glows: Magic Shield's swirl) is drawn into the
// effect layers (see kEffectColourTag) while the weather draws, so the snow,
// wet sheen and haze lie under it and it looks exactly as with no weather.
// Only blends that are C + scene x T: factors of the source, a constant, or
// (source side) the destination colour, and destination alpha (1 here and
// on the game's back buffer). The rest stay in place, under the weather.
bool g_effect_marks{};
bool IsLayerFactor(std::uint32_t factor, bool source)
{
    switch (factor)
    {
    case D3DBLEND_ZERO:
    case D3DBLEND_ONE:
    case D3DBLEND_SRCCOLOR:
    case D3DBLEND_INVSRCCOLOR:
    case D3DBLEND_SRCALPHA:
    case D3DBLEND_INVSRCALPHA:
    case D3DBLEND_DESTALPHA:
    case D3DBLEND_INVDESTALPHA: return true;
    case D3DBLEND_DESTCOLOR: return source;
    default: return false;
    }
}

bool WantsEffect()
{
    if (!g_effect_marks || !g_view_is_world || !OnPrimaryTarget()) return false;
    const std::uint32_t ztest = g_track_render[D3DRS_ZENABLE];
    const std::uint32_t op = g_track_render[D3DRS_BLENDOP];
    return g_track_render[D3DRS_ALPHABLENDENABLE] == TRUE && g_track_render[D3DRS_ZWRITEENABLE] == FALSE &&
        g_track_render[D3DRS_FOGENABLE] != TRUE && g_track_render[D3DRS_STENCILENABLE] != TRUE &&
        ztest != kUnknown && ztest != D3DZB_FALSE && (g_track_render[D3DRS_COLORWRITEENABLE] & 0x7) != 0 &&
        (op == kUnknown || op == D3DBLENDOP_ADD) && IsLayerFactor(g_track_render[D3DRS_SRCBLEND], true) &&
        IsLayerFactor(g_track_render[D3DRS_DESTBLEND], false);
}

// Name plates go to the effect layers too, so the weather lies under them and
// they look exactly as with no weather (the stencil-mask copy left white
// fringes and frosted letters). Any blend that is C + scene x T, or none.
bool WantsPlateLayer()
{
    const std::uint32_t op = g_track_render[D3DRS_BLENDOP];
    if (g_track_render[D3DRS_ALPHABLENDENABLE] != TRUE) return true;
    return (op == kUnknown || op == D3DBLENDOP_ADD) && IsLayerFactor(g_track_render[D3DRS_SRCBLEND], true) &&
        IsLayerFactor(g_track_render[D3DRS_DESTBLEND], false);
}

// Around the visible draw (recorded between them) and its transmittance copy.
void BeginEffect(Device* device, bool plate)
{
    EmitStateTag(device, plate ? kPlateColourTag : kEffectColourTag);
    // Colour only: the layers keep alpha 1.
    const std::uint32_t write = g_track_render[D3DRS_COLORWRITEENABLE];
    RawSet(device, D3DRS_COLORWRITEENABLE, (write == kUnknown ? 0xFU : write) & 0x7U);
}

void EffectTransmittance(Device* device)
{
    if (g_track_render[D3DRS_ALPHABLENDENABLE] != TRUE)
    {
        // An opaque draw (an alpha-tested plate): nothing of the scene shows.
        RawSet(device, D3DRS_ALPHABLENDENABLE, TRUE);
        RawSet(device, D3DRS_SRCBLEND, D3DBLEND_ZERO);
        RawSet(device, D3DRS_DESTBLEND, D3DBLEND_ZERO);
    }
    else if (g_track_render[D3DRS_SRCBLEND] != D3DBLEND_DESTCOLOR) RawSet(device, D3DRS_SRCBLEND, D3DBLEND_ZERO);
    if (g_track_render[D3DRS_ZWRITEENABLE] == TRUE)
    {
        // The colour draw wrote this depth: the copy must pass on it.
        RawSet(device, D3DRS_ZWRITEENABLE, FALSE);
        RawSet(device, D3DRS_ZFUNC, D3DCMP_LESSEQUAL);
    }
    EmitStateTag(device, kEffectTransTag);
}

// After the transmittance copy: back to the game's target, and the game's own
// values of the states the two draws changed. (Left to the device thread, a
// copy that stayed on the back buffer kept colour writes off: a black world.)
void EndEffectCopy(Device* device)
{
    EmitStateTag(device, kEffectEndTag);
    for (size_t i = 0; i < std::size(kEffectStates); ++i)
    {
        const std::uint32_t value = g_track_render[kEffectStates[i]];
        RawSet(device, kEffectStates[i], value == kUnknown ? kEffectStateDefaults[i] : value);
    }
}

void BeginPlateStencil(Device* device)
{
    EmitStateTag(device, kSaveStencilTag);
    RawSet(device, D3DRS_STENCILENABLE, TRUE);
    RawSet(device, D3DRS_TWOSIDEDSTENCILMODE, FALSE);
    RawSet(device, D3DRS_STENCILFUNC, D3DCMP_ALWAYS);
    RawSet(device, D3DRS_STENCILPASS, D3DSTENCILOP_REPLACE);
    RawSet(device, D3DRS_STENCILFAIL, D3DSTENCILOP_KEEP);
    RawSet(device, D3DRS_STENCILZFAIL, D3DSTENCILOP_KEEP);
    RawSet(device, D3DRS_STENCILREF, kPlateStencil);
    RawSet(device, D3DRS_STENCILMASK, 0xFFFFFFFFU);
    RawSet(device, D3DRS_STENCILWRITEMASK, kPlateStencil);
}

void BeginPlateMaskCopy(Device* device)
{
    BeginPlateStencil(device);
    EmitStateTag(device, kSaveStatesTag);
    RawSet(device, D3DRS_ZWRITEENABLE, FALSE);
    // The mask excludes weather entirely at surviving texels. A translucent
    // source-over draw has already mixed the bare scene into those texels.
    // Put the native glyph colour there along with its stencil bit. Keep the
    // original blended draw at the antialiased fringe outside the mask.
    const bool fill_glyph = g_track_render[D3DRS_ALPHATESTENABLE] == FALSE &&
        g_track_render[D3DRS_ALPHABLENDENABLE] == TRUE &&
        g_track_render[D3DRS_COLORWRITEENABLE] != kUnknown &&
        (g_track_render[D3DRS_BLENDOP] == kUnknown || g_track_render[D3DRS_BLENDOP] == D3DBLENDOP_ADD) &&
        g_track_render[D3DRS_SRCBLEND] == D3DBLEND_SRCALPHA &&
        g_track_render[D3DRS_DESTBLEND] == D3DBLEND_INVSRCALPHA;
    RawSet(device, D3DRS_COLORWRITEENABLE, fill_glyph ? g_track_render[D3DRS_COLORWRITEENABLE] & 0x7 : 0);
    if (fill_glyph) RawSet(device, D3DRS_ALPHABLENDENABLE, FALSE);
    RawSet(device, D3DRS_ALPHATESTENABLE, TRUE);
    // The letters and their dark edge; not the faint fringe, which shows
    // whatever the passes made of the ground behind it.
    RawSet(device, D3DRS_ALPHAREF, 0x40);
    // A nonstandard native test that accepts alpha zero may discard opaque
    // texels. Do not cut holes for those texels with the fallback test.
    const DWORD test = g_track_render[D3DRS_ALPHAFUNC];
    const bool unrestricted = g_track_render[D3DRS_ALPHATESTENABLE] != TRUE ||
        test == D3DCMP_ALWAYS || (test == D3DCMP_GREATEREQUAL && g_track_render[D3DRS_ALPHAREF] == 0);
    RawSet(device, D3DRS_ALPHAFUNC, unrestricted ? D3DCMP_GREATEREQUAL : D3DCMP_NEVER);
}

void EndPlateMaskCopy(Device* device)
{
    EmitStateTag(device, kRestoreStatesTag);
    EmitStateTag(device, kRestoreStencilTag);
}

bool WantsHighlight()
{
    // Solid parts only (a figure's glow planes are blended and write no depth).
    return g_highlight_handler != nullptr && g_in_highlight > 0 && !t_external_draw && OnPrimaryTarget() &&
        g_track_render[D3DRS_ZWRITEENABLE] == TRUE && g_track_render[D3DRS_ALPHABLENDENABLE] != TRUE;
}

Highlight MakeHighlight(const DrawCall& call)
{
    Highlight highlight{call};
    std::memcpy(highlight.wvp, g_track_wvp, sizeof(highlight.wvp));
    highlight.center_x = g_highlight_screen[0];
    highlight.center_y = g_highlight_screen[1];
    highlight.half_x = g_highlight_screen[2];
    highlight.half_y = g_highlight_screen[3];
    highlight.figure = g_highlight_figure;
    highlight.frame = g_frame;
    std::memcpy(highlight.position, g_highlight_world, sizeof(highlight.position));
    highlight.radius = g_highlight_world[3];
    std::memcpy(highlight.view_projection, g_highlight_vp, sizeof(highlight.view_projection));
    return highlight;
}

// A world draw that writes depth: into the readable surface (what the weather
// and water read) or, unexpectedly, into another one. Game thread.
void NoteDepthWrite()
{
    if (ThreadId() != g_owner || !g_view_is_world || !OnPrimaryTarget()) return;
    if (g_track_render[D3DRS_ZWRITEENABLE] != TRUE || g_track_render[D3DRS_ZENABLE] == D3DZB_FALSE) return;
    IDirect3DSurface9* const readable = g_depth_to.load(std::memory_order_acquire);
    if (readable == nullptr) return;
    if (g_track_ds == Word(readable)) g_world_depth_drawn = true;
    else ++g_world_depth_elsewhere;
    // A perspective projection only (row-vector D3D: _34 = 1, _44 = 0).
    if (g_current_projection._34 != 1.0f || g_current_projection._44 != 0.0f) return;
    if (g_depth_camera_frame != g_frame)
    {
        g_depth_camera_frame = g_frame;
        g_depth_view = g_track_view;
        g_depth_projection = g_current_projection;
    }
    else if (std::memcmp(&g_depth_projection, &g_current_projection, sizeof(D3DMATRIX)) != 0 ||
             std::memcmp(&g_depth_view, &g_track_view, sizeof(D3DMATRIX)) != 0)
    {
        ++g_depth_camera_other;
    }
}

HRESULT __stdcall Draw(Device* device, D3DPRIMITIVETYPE type, UINT start, UINT count)
{
    ++g_draws;
    g_triangles += count;
    NoteDepthWrite();
    if (!Recording())
    {
        Sync();
        if (Filtered(device, {false, type, 0, 0, 0, start, count})) return D3D_OK;
        return d.draw(device, type, start, count);
    }
    if (g_tag_pending && InterfaceDraw()) FlushPendingTag();
    if (g_probe_frames > 0) ProbeDraw("draw", count);
    const bool water = WantsWater();
    if (water) BeginWater(device);
    const bool plate_any = WantsPlateMark();
    const bool plate_layer = plate_any && WantsPlateLayer();
    const bool plate = plate_any && !plate_layer;
    const bool native_mask = plate && PlateUsesNativeCoverage();
    const bool effect = plate_layer || (!plate && !water && WantsEffect());
    if (native_mask) BeginPlateStencil(device);
    if (effect) BeginEffect(device, plate_layer);
    auto* const w = Reserve(kDraw, 20);
    w[1] = Word(device);
    w[2] = type;
    w[3] = start;
    w[4] = count;
    if (native_mask) EmitStateTag(device, kRestoreStencilTag);
    else if (plate)
    {
        BeginPlateMaskCopy(device);
        auto* const copy = Reserve(kDrawRaw, 20);
        copy[1] = Word(device);
        copy[2] = type;
        copy[3] = start;
        copy[4] = count;
        EndPlateMaskCopy(device);
    }
    if (plate_any) ++g_plate_draws;
    if (plate_layer) ++g_plate_layered;
    if (plate_any && g_tag_flushed_frame == g_frame) ++g_plate_late;
    if (effect)
    {
        EffectTransmittance(device);
        auto* const copy = Reserve(kDrawRaw, 20);
        copy[1] = Word(device);
        copy[2] = type;
        copy[3] = start;
        copy[4] = count;
        EndEffectCopy(device);
    }
    if (water) AfterWater(device, {type, 0, 0, 0, start, count, false});
    Publish();
    return D3D_OK;
}

HRESULT __stdcall DrawIndexed(Device* device, D3DPRIMITIVETYPE type, INT base, UINT minimum, UINT vertices, UINT start, UINT count)
{
    ++g_draws;
    g_triangles += count;
    NoteDepthWrite();
    if (!Recording())
    {
        Sync();
        if (WantsHighlight())
        {
            t_external_draw = true;
            g_highlight_handler(device, MakeHighlight({true, type, base, minimum, vertices, start, count}));
            t_external_draw = false;
        }
        if (Filtered(device, {true, type, base, minimum, vertices, start, count})) return D3D_OK;
        return d.draw_indexed(device, type, base, minimum, vertices, start, count);
    }
    if (g_tag_pending && InterfaceDraw()) FlushPendingTag();
    if (g_probe_frames > 0) ProbeDraw("indexed", count);
    const bool water = WantsWater();
    if (water) BeginWater(device);
    // Name plates never get an extra depth write from the weather renderer.
    const bool plate_any = WantsPlateMark();
    const bool plate_layer = plate_any && WantsPlateLayer();
    const bool plate_mark = plate_any && !plate_layer;
    const bool depth_too = !plate_any && WantsBlendDepth(count);
    const bool effect = plate_layer || (!plate_any && !depth_too && !water && WantsEffect());
    if (g_probe_frames > 0 && (depth_too || plate_mark || effect))
        ProbeLine(depth_too ? "[water probe]   ^ given depth" : plate_mark ? "[water probe]   ^ plate mark" : "[water probe]   ^ effect");
    const bool native_mask = plate_mark && PlateUsesNativeCoverage();
    const bool mark = !plate_any && WantsFigureMark();
    if (mark) BeginFigureMark(device);
    if (WantsHighlight())
    {
        const Highlight highlight = MakeHighlight({true, type, base, minimum, vertices, start, count});
        auto* const h = Reserve(kHighlight, 8 + static_cast<std::uint32_t>(sizeof(Highlight)));
        h[1] = Word(device);
        std::memcpy(h + 2, &highlight, sizeof(Highlight));
    }
    if (native_mask) BeginPlateStencil(device);
    if (effect) BeginEffect(device, plate_layer);
    auto* const w = Reserve(kDrawIndexed, 32);
    w[1] = Word(device);
    w[2] = type;
    w[3] = static_cast<std::uint32_t>(base);
    w[4] = minimum;
    w[5] = vertices;
    w[6] = start;
    w[7] = count;
    if (native_mask) EmitStateTag(device, kRestoreStencilTag);
    // The water pass goes between the water and its depth-only copy, while
    // the depth under the water is still the ground's. (w stays readable: nothing is published in between.)
    if (water) AfterWater(device, {type, base, minimum, vertices, start, count, true});
    if (plate_any) ++g_plate_draws;
    if (plate_layer) ++g_plate_layered;
    if (plate_any && g_tag_flushed_frame == g_frame) ++g_plate_late;
    if (depth_too || (plate_mark && !native_mask))
    {
        const std::uint32_t draw[8] = {w[0], w[1], w[2], w[3], w[4], w[5], w[6], w[7]};
        if (plate_mark)
            BeginPlateMaskCopy(device);
        else BeginDepthOnly(device);
        auto* const again = Reserve(kDrawIndexedRaw, 32);
        std::memcpy(again, draw, sizeof(draw));
        again[0] = kDrawIndexedRaw | (32U << 8);  // never through the draw filter
        if (plate_mark) EndPlateMaskCopy(device);
        else EndDepthOnly(device);
    }
    if (effect)
    {
        const std::uint32_t draw[8] = {w[0], w[1], w[2], w[3], w[4], w[5], w[6], w[7]};
        EffectTransmittance(device);
        auto* const again = Reserve(kDrawIndexedRaw, 32);
        std::memcpy(again, draw, sizeof(draw));
        again[0] = kDrawIndexedRaw | (32U << 8);  // never through the draw filter
        EndEffectCopy(device);
    }
    if (mark) EndFigureMark(device);
    Publish();
    return D3D_OK;
}

// The Stats panel hooks these three below the lock wrapper. Going straight to
// its hook skips the wrapper; the panel then records through its passthrough.
using TextureFn = HRESULT(__stdcall*)(Device*, DWORD, IDirect3DBaseTexture9*);
using SamplerFn = HRESULT(__stdcall*)(Device*, DWORD, D3DSAMPLERSTATETYPE, DWORD);
using PixelShaderFn = HRESULT(__stdcall*)(Device*, IDirect3DPixelShader9*);

HRESULT __stdcall OuterSetTexture(Device* device, DWORD stage, IDirect3DBaseTexture9* texture)
{
    if (Recording()) return reinterpret_cast<TextureFn>(g_panel.texture_hook)(device, stage, texture);
    return d.set_texture(device, stage, texture);
}

HRESULT __stdcall OuterSetSampler(Device* device, DWORD sampler, D3DSAMPLERSTATETYPE type, DWORD value)
{
    if (Recording()) return reinterpret_cast<SamplerFn>(g_panel.sampler_hook)(device, sampler, type, value);
    return d.set_sampler(device, sampler, type, value);
}

HRESULT __stdcall OuterSetPixelShader(Device* device, IDirect3DPixelShader9* shader)
{
    if (Recording()) return reinterpret_cast<PixelShaderFn>(g_panel.pixel_shader_hook)(device, shader);
    return d.set_pixel_shader(device, shader);
}

HRESULT __stdcall DrawUpHook(Device* device, D3DPRIMITIVETYPE type, UINT count, const void* vertices, UINT stride)
{
    NoteDepthWrite();
    if (g_tag_pending && Recording() && InterfaceDraw()) FlushPendingTag();
    if (g_probe_frames > 0) ProbeDraw("up", count);
    Sync();
    return d.draw_up(device, type, count, vertices, stride);
}

HRESULT __stdcall ResetHook(Device* device, D3DPRESENT_PARAMETERS* parameters)
{
    Sync();
    FreeAtlas();
    if (g_moment_block != nullptr) g_moment_block->Release();
    g_moment_block = nullptr;
    if (g_stencil_block != nullptr) g_stencil_block->Release();
    g_stencil_block = nullptr;
    // The runtime can re-enter the hooked setters from inside Reset.
    const bool was_enabled = g_enabled;
    g_enabled = false;
    // With recording off, so whatever it sets on the device happens now.
    for (const ResetHandler handler : g_reset_handlers)
        if (handler != nullptr) handler();
    const HRESULT result = g.reset(device, parameters);
    // A failed Reset is the client's "Renderer Creation Failed!" (logout, mode
    // change): note why, since nothing else records it.
    if (FAILED(result) && g_log != nullptr)
    {
        MEMORYSTATUSEX memory{sizeof(memory)};
        GlobalMemoryStatusEx(&memory);
        wchar_t line[220];
        swprintf_s(line, L"[d3d-queue] Reset %ux%u windowed=%d failed: 0x%08lx, texture memory %u MB, address space free %llu MB",
            parameters ? parameters->BackBufferWidth : 0, parameters ? parameters->BackBufferHeight : 0,
            parameters ? parameters->Windowed : -1, static_cast<unsigned long>(result),
            device->GetAvailableTextureMem() / (1024U * 1024U), memory.ullAvailVirtual / (1024ULL * 1024ULL));
        g_log(line);
    }
    // A reset makes a new back buffer.
    IDirect3DSurface9* back{};
    if (SUCCEEDED(result) && SUCCEEDED(device->GetBackBuffer(0, 0, D3DBACKBUFFER_TYPE_MONO, &back)) && back != nullptr)
    {
        g_primary_rt = Word(back);
        back->Release();
    }
    g_game_rt = 0;
    g_device_rt = 0;
    g_enabled = was_enabled;
    return result;
}

HRESULT(__stdcall* g_inner_present)(Device*, const RECT*, const RECT*, HWND, const RGNDATA*);

HRESULT __stdcall PresentHook(Device* device, const RECT* source, const RECT* destination, HWND window, const RGNDATA* dirty)
{
    BeforePresent(device);
    return g_inner_present(device, source, destination, window, dirty);
}

void Execute(const std::uint32_t* w, std::uint32_t op)
{
    auto* const device = Pointer<Device>(w[1]);
    switch (op)
    {
    case kRenderState: g.set_render_state(device, static_cast<D3DRENDERSTATETYPE>(w[2]), w[3]); break;
    case kTextureStage: g.set_texture_stage(device, w[2], static_cast<D3DTEXTURESTAGESTATETYPE>(w[3]), w[4]); break;
    case kSampler: g.set_sampler(device, w[2], static_cast<D3DSAMPLERSTATETYPE>(w[3]), w[4]); break;
    case kTexture: g.set_texture(device, w[2], Pointer<IDirect3DBaseTexture9>(w[3])); break;
    case kTransform: g.set_transform(device, static_cast<D3DTRANSFORMSTATETYPE>(w[2]), reinterpret_cast<const D3DMATRIX*>(w + 3)); break;
    case kViewport: g.set_viewport(device, reinterpret_cast<const D3DVIEWPORT9*>(w + 2)); break;
    case kMaterial: g.set_material(device, reinterpret_cast<const D3DMATERIAL9*>(w + 2)); break;
    case kLight:
        TrackLight(w[2], reinterpret_cast<const D3DLIGHT9*>(w + 3));
        g.set_light(device, w[2], reinterpret_cast<const D3DLIGHT9*>(w + 3));
        break;
    case kLightEnable:
        TrackLightEnable(w[2], static_cast<BOOL>(w[3]));
        g.light_enable(device, w[2], static_cast<BOOL>(w[3]));
        break;
    case kClipPlane:
        if (IsWaterTag(w[2])) HandleWaterTag(device, w[2]);
        else if (IsStateTag(w[2])) HandleStateTag(device, w[2]);
        else if (IsTag(w[2])) g_tag_handler(device, w[2] & kTagMask);
        else g.set_clip_plane(device, w[2], reinterpret_cast<const float*>(w + 3));
        break;
    case kScissor: g.set_scissor(device, reinterpret_cast<const RECT*>(w + 2)); break;
    case kVertexShader: g.set_vertex_shader(device, Pointer<IDirect3DVertexShader9>(w[2])); break;
    case kPixelShader: g.set_pixel_shader(device, Pointer<IDirect3DPixelShader9>(w[2])); break;
    case kDeclaration: g.set_declaration(device, Pointer<IDirect3DVertexDeclaration9>(w[2])); break;
    case kFvf: g.set_fvf(device, w[2]); break;
    case kStream: g.set_stream(device, w[2], Pointer<IDirect3DVertexBuffer9>(w[3]), w[4], w[5]); break;
    case kIndices: g.set_indices(device, Pointer<IDirect3DIndexBuffer9>(w[2])); break;
    case kVsConstantF: g.set_vs_constant_f(device, w[2], reinterpret_cast<const float*>(w + 4), w[3]); break;
    case kPsConstantF: g.set_ps_constant_f(device, w[2], reinterpret_cast<const float*>(w + 4), w[3]); break;
    case kRenderTarget:
        if (w[2] == 0) g_device_rt = w[3];
        g.set_render_target(device, w[2], Pointer<IDirect3DSurface9>(w[3]));
        break;
    case kDepthStencil: g.set_depth_stencil(device, Pointer<IDirect3DSurface9>(w[2])); break;
    case kBeginScene: g.begin_scene(device); break;
    case kEndScene: g.end_scene(device); break;
    case kClear:
    {
        float z;
        std::memcpy(&z, w + 4, 4);
        g.clear(device, 0, nullptr, w[2], w[3], z, w[5]);
        break;
    }
    case kDrawUp: g.draw_up(device, D3DPT_TRIANGLELIST, w[2], w + 3, 24); break;
    case kDraw:
        if (!Filtered(device, {false, static_cast<D3DPRIMITIVETYPE>(w[2]), 0, 0, 0, w[3], w[4]}))
            g.draw(device, static_cast<D3DPRIMITIVETYPE>(w[2]), w[3], w[4]);
        else g_effect_filtered = true;  // an effect's transmittance copy follows nothing
        break;
    case kDrawIndexed:
        if (!Filtered(device, {true, static_cast<D3DPRIMITIVETYPE>(w[2]), static_cast<INT>(w[3]), w[4], w[5], w[6], w[7]}))
            g.draw_indexed(device, static_cast<D3DPRIMITIVETYPE>(w[2]), static_cast<INT>(w[3]), w[4], w[5], w[6], w[7]);
        else g_effect_filtered = true;
        break;
    case kDrawRaw:
    {
        const DrawCall call{false, static_cast<D3DPRIMITIVETYPE>(w[2]), 0, 0, 0, w[3], w[4]};
        const RawDrawFilter filter = g_raw_draw_filter.load(std::memory_order_acquire);
        if (filter == nullptr || !filter(device, call)) g.draw(device, call.type, call.start, call.count);
        break;
    }
    case kDrawIndexedRaw:
    {
        const DrawCall call{true, static_cast<D3DPRIMITIVETYPE>(w[2]), static_cast<INT>(w[3]), w[4], w[5], w[6], w[7]};
        const RawDrawFilter filter = g_raw_draw_filter.load(std::memory_order_acquire);
        if (filter == nullptr || !filter(device, call)) g.draw_indexed(device, call.type, call.base, call.minimum, call.vertices, call.start, call.count);
        break;
    }
    case kHighlight:
        if (g_highlight_handler != nullptr)
        {
            Highlight highlight;
            std::memcpy(&highlight, w + 2, sizeof(Highlight));
            t_external_draw = true;
            g_highlight_handler(device, highlight);
            t_external_draw = false;
        }
        break;
    default: break;
    }
}

DWORD WINAPI Worker(void*)
{
    g_worker = GetCurrentThreadId();
    std::uint32_t cursor = 0;
    int idle = 0;
    for (;;)
    {
        const std::uint32_t end = g_published.load(std::memory_order_acquire);
        if (cursor == end)
        {
            if (++idle < 4000)
            {
                _mm_pause();
                continue;
            }
            g_worker_sleeping.store(true, std::memory_order_seq_cst);
            if (g_published.load(std::memory_order_acquire) == cursor) WaitForSingleObject(g_wake, 1);
            g_worker_sleeping.store(false, std::memory_order_seq_cst);
            idle = 0;
            continue;
        }
        idle = 0;
        while (cursor != end)
        {
            const auto* const w = reinterpret_cast<const std::uint32_t*>(g_ring + (cursor & kRingMask));
            const std::uint32_t op = w[0] & 0xFF;
            const std::uint32_t bytes = w[0] >> 8;
            if (op != kWrap) Execute(w, op);
            cursor += bytes;
        }
        g_read.store(cursor, std::memory_order_release);
    }
}

// Lets one call through after everything recorded has run: `call Sync; jmp [original]`.
constexpr int kMaxSyncHooks = 512;
void* g_sync_originals[kMaxSyncHooks]{};
std::uint8_t* g_sync_code{};
int g_sync_count{};
std::vector<void*> g_hooked;

void* MakeSyncThunk(std::uint8_t* code, void** original)
{
    code[0] = 0xE8;
    const auto relative = static_cast<std::int32_t>(reinterpret_cast<std::intptr_t>(&Sync) - reinterpret_cast<std::intptr_t>(code + 5));
    std::memcpy(code + 1, &relative, 4);
    code[5] = 0xFF;
    code[6] = 0x25;
    std::memcpy(code + 7, &original, 4);
    return code;
}
}  // namespace

namespace
{
// Sync hooks for a set of methods. false when one could not be claimed.
bool HookSyncMethods(Patcher& patcher, const std::vector<void*>& targets)
{
    for (void* const target : targets)
    {
        if (target == nullptr || std::find(g_hooked.begin(), g_hooked.end(), target) != g_hooked.end()) continue;
        if (g_sync_count >= kMaxSyncHooks) return false;
        g_hooked.push_back(target);
        void** const original = &g_sync_originals[g_sync_count];
        patcher.HookExternal("d3d-queue-sync", target, MakeSyncThunk(g_sync_code + g_sync_count * 12, original), original);
        ++g_sync_count;
    }
    return true;
}

inline void* Method(void* object, int slot)
{
    return (*static_cast<void***>(object))[slot];
}

// The runtime picks a resource's class from its device's flags, pool and usage,
// so the methods that matter can only be read from the game's own device.
std::vector<void*> RealResourceMethods(IDirect3DDevice9* device)
{
    std::vector<void*> targets;
    const auto buffer = [&](IUnknown* object, int lock) {
        targets.push_back(Method(object, 2));
        targets.push_back(Method(object, lock));
        targets.push_back(Method(object, lock + 1));
        object->Release();
    };
    const auto surface = [&](IDirect3DSurface9* object) {
        targets.push_back(Method(object, 2));
        targets.push_back(Method(object, 13));
        targets.push_back(Method(object, 14));
        targets.push_back(Method(object, 15));
        targets.push_back(Method(object, 16));
        object->Release();
    };
    const struct { DWORD usage; D3DPOOL pool; } buffer_kinds[] = {
        {0, D3DPOOL_DEFAULT}, {D3DUSAGE_WRITEONLY, D3DPOOL_DEFAULT}, {D3DUSAGE_DYNAMIC | D3DUSAGE_WRITEONLY, D3DPOOL_DEFAULT},
        {D3DUSAGE_DYNAMIC, D3DPOOL_DEFAULT}, {0, D3DPOOL_MANAGED}, {D3DUSAGE_WRITEONLY, D3DPOOL_MANAGED}, {0, D3DPOOL_SYSTEMMEM},
        {D3DUSAGE_DYNAMIC | D3DUSAGE_WRITEONLY, D3DPOOL_SYSTEMMEM}};
    for (const auto& kind : buffer_kinds)
    {
        IDirect3DVertexBuffer9* vertices{};
        if (SUCCEEDED(device->CreateVertexBuffer(64, kind.usage, 0, kind.pool, &vertices, nullptr))) buffer(vertices, 11);
        IDirect3DIndexBuffer9* indices{};
        if (SUCCEEDED(device->CreateIndexBuffer(64, kind.usage, D3DFMT_INDEX16, kind.pool, &indices, nullptr))) buffer(indices, 11);
    }
    const struct { DWORD usage; D3DPOOL pool; D3DFORMAT format; } texture_kinds[] = {
        {0, D3DPOOL_MANAGED, D3DFMT_A8R8G8B8}, {0, D3DPOOL_MANAGED, D3DFMT_DXT1}, {0, D3DPOOL_SYSTEMMEM, D3DFMT_A8R8G8B8},
        {0, D3DPOOL_DEFAULT, D3DFMT_A8R8G8B8}, {D3DUSAGE_DYNAMIC, D3DPOOL_DEFAULT, D3DFMT_A8R8G8B8},
        {D3DUSAGE_RENDERTARGET, D3DPOOL_DEFAULT, D3DFMT_A8R8G8B8}};
    for (const auto& kind : texture_kinds)
    {
        IDirect3DTexture9* texture{};
        if (SUCCEEDED(device->CreateTexture(4, 4, 1, kind.usage, kind.format, kind.pool, &texture, nullptr)))
        {
            IDirect3DSurface9* level{};
            if (SUCCEEDED(texture->GetSurfaceLevel(0, &level))) surface(level);
            buffer(texture, 19);
        }
        IDirect3DCubeTexture9* cube{};
        if (SUCCEEDED(device->CreateCubeTexture(4, 1, kind.usage, kind.format, kind.pool, &cube, nullptr)))
        {
            IDirect3DSurface9* face{};
            if (SUCCEEDED(cube->GetCubeMapSurface(D3DCUBEMAP_FACE_POSITIVE_X, 0, &face))) surface(face);
            buffer(cube, 19);
        }
    }
    IDirect3DSurface9* plain{};
    if (SUCCEEDED(device->CreateOffscreenPlainSurface(4, 4, D3DFMT_A8R8G8B8, D3DPOOL_SYSTEMMEM, &plain, nullptr))) surface(plain);
    if (SUCCEEDED(device->CreateRenderTarget(4, 4, D3DFMT_A8R8G8B8, D3DMULTISAMPLE_NONE, 0, TRUE, &plain, nullptr))) surface(plain);
    if (SUCCEEDED(device->CreateDepthStencilSurface(4, 4, D3DFMT_D24S8, D3DMULTISAMPLE_NONE, 0, TRUE, &plain, nullptr))) surface(plain);
    if (SUCCEEDED(device->GetBackBuffer(0, 0, D3DBACKBUFFER_TYPE_MONO, &plain))) surface(plain);
    for (const D3DQUERYTYPE type : {D3DQUERYTYPE_EVENT, D3DQUERYTYPE_OCCLUSION})
    {
        IDirect3DQuery9* query{};
        if (SUCCEEDED(device->CreateQuery(type, &query)))
        {
            targets.push_back(Method(query, 6));
            targets.push_back(Method(query, 7));
            query->Release();
        }
    }
    IDirect3DStateBlock9* block{};
    if (SUCCEEDED(device->CreateStateBlock(D3DSBT_ALL, &block)))
    {
        targets.push_back(Method(block, 4));
        targets.push_back(Method(block, 5));
        block->Release();
    }
    IDirect3DSwapChain9* swap_chain{};
    if (SUCCEEDED(device->GetSwapChain(0, &swap_chain)))
    {
        targets.push_back(Method(swap_chain, 3));
        swap_chain->Release();
    }
    return targets;
}

template <typename Detour, typename Fn>
void HookRecorded(Patcher& patcher, void** real, int slot, Detour detour, Fn* worker_target, Fn* direct_target)
{
    g_hooked.push_back(real[slot]);
    patcher.HookExternal("d3d-queue", real[slot], detour, direct_target);
}

// Everything hangs off the game's own device: a multithreaded device's methods
// are lock-taking wrappers around the ones a plain device reports.
bool HookRealDevice(IDirect3DDevice9* device)
{
    void** const real = *reinterpret_cast<void***>(device);
    g_sync_code = static_cast<std::uint8_t*>(VirtualAlloc(nullptr, kMaxSyncHooks * 12, MEM_COMMIT | MEM_RESERVE, PAGE_EXECUTE_READWRITE));
    if (g_sync_code == nullptr) return false;
    static Patcher patcher("d3d-queue", g_log);
    const auto record = [&](int slot, auto detour, auto* worker, auto* direct) { HookRecorded(patcher, real, slot, detour, worker, direct); };
    record(16, &ResetHook, &g.reset, &d.reset);
    record(37, &SetRenderTargetHook, &g.set_render_target, &d.set_render_target);
    record(39, &SetDepthStencil, &g.set_depth_stencil, &d.set_depth_stencil);
    record(41, &BeginSceneHook, &g.begin_scene, &d.begin_scene);
    record(42, &EndSceneHook, &g.end_scene, &d.end_scene);
    record(43, &ClearHook, &g.clear, &d.clear);
    record(44, &SetTransform, &g.set_transform, &d.set_transform);
    record(47, &SetViewport, &g.set_viewport, &d.set_viewport);
    record(49, &SetMaterial, &g.set_material, &d.set_material);
    record(51, &SetLight, &g.set_light, &d.set_light);
    record(53, &LightEnable, &g.light_enable, &d.light_enable);
    record(55, &SetClipPlane, &g.set_clip_plane, &d.set_clip_plane);
    record(57, &SetRenderState, &g.set_render_state, &d.set_render_state);
    record(67, &SetTextureStage, &g.set_texture_stage, &d.set_texture_stage);
    record(75, &SetScissor, &g.set_scissor, &d.set_scissor);
    record(81, &Draw, &g.draw, &d.draw);
    record(82, &DrawIndexed, &g.draw_indexed, &d.draw_indexed);
    record(83, &DrawUpHook, &g.draw_up, &d.draw_up);
    record(87, &SetDeclaration, &g.set_declaration, &d.set_declaration);
    record(89, &SetFvf, &g.set_fvf, &d.set_fvf);
    record(92, &SetVertexShaderHook, &g.set_vertex_shader, &d.set_vertex_shader);
    record(94, &SetVsConstantF, &g.set_vs_constant_f, &d.set_vs_constant_f);
    record(100, &SetStream, &g.set_stream, &d.set_stream);
    record(104, &SetIndices, &g.set_indices, &d.set_indices);
    record(109, &SetPsConstantF, &g.set_ps_constant_f, &d.set_ps_constant_f);

    // The panel's three: the worker keeps calling the panel's passthrough target.
    const auto panel = [&](int slot, auto detour, auto* direct) {
        g_hooked.push_back(real[slot]);
        // Without a wrapper the panel's hook is already the outermost one.
        if (real[slot] != g_inner_vtable[slot]) patcher.HookExternal("d3d-queue", real[slot], detour, direct);
    };
    panel(65, &OuterSetTexture, &d.set_texture);
    panel(69, &OuterSetSampler, &d.set_sampler);
    panel(107, &OuterSetPixelShader, &d.set_pixel_shader);
    // Present's inner method belongs to the telemetry or to the start-up hook.
    g_hooked.push_back(g_inner_vtable[17]);

    std::vector<void*> targets(real + 2, real + kDeviceSlots);
    const std::vector<void*> resources = RealResourceMethods(device);
    targets.insert(targets.end(), resources.begin(), resources.end());
    if (!HookSyncMethods(patcher, targets) || !patcher.Commit()) return false;

    // A plain device's vtable belongs to a different class from this pure device,
    // so the worker uses the real methods and their lock too.
    g = d;
    g.set_sampler = reinterpret_cast<decltype(g.set_sampler)>(*g_panel.set_sampler_state);
    g.set_texture = reinterpret_cast<decltype(g.set_texture)>(*g_panel.set_texture);
    g.set_pixel_shader = reinterpret_cast<decltype(g.set_pixel_shader)>(*g_panel.set_pixel_shader);
    *g_panel.set_sampler_state = reinterpret_cast<void*>(&SetSampler);
    *g_panel.set_texture = reinterpret_cast<void*>(&SetTexture);
    *g_panel.set_pixel_shader = reinterpret_cast<void*>(&SetPixelShaderRecord);
    return CreateThread(nullptr, 0, &Worker, nullptr, 0, nullptr) != nullptr;
}
// Without the Stats panel: hooks of the queue's own on the three methods the
// panel hooks, doing nothing but call through, so recording works the same.
void* g_own_set_sampler{};
void* g_own_set_texture{};
void* g_own_set_pixel_shader{};

HRESULT __stdcall OwnSetSampler(Device* device, DWORD sampler, D3DSAMPLERSTATETYPE type, DWORD value)
{
    return reinterpret_cast<SamplerFn>(g_own_set_sampler)(device, sampler, type, value);
}

HRESULT __stdcall OwnSetTexture(Device* device, DWORD stage, IDirect3DBaseTexture9* texture)
{
    return reinterpret_cast<TextureFn>(g_own_set_texture)(device, stage, texture);
}

HRESULT __stdcall OwnSetPixelShader(Device* device, IDirect3DPixelShader9* shader)
{
    return reinterpret_cast<PixelShaderFn>(g_own_set_pixel_shader)(device, shader);
}
}  // namespace

void AdoptPanelHooks(const PanelPassthroughs& passthroughs)
{
    g_panel = passthroughs;
}

bool HookDeviceWithoutPanel(LogFunction log, void** vtable)
{
    if (g_panel.set_sampler_state != nullptr) return true;  // the panel's hooks are in
    if (vtable == nullptr) return false;
    static Patcher patcher("d3d-queue-device", log);
    patcher.HookExternal("IDirect3DDevice9::SetSamplerState", vtable[69], &OwnSetSampler, &g_own_set_sampler);
    patcher.HookExternal("IDirect3DDevice9::SetTexture", vtable[65], &OwnSetTexture, &g_own_set_texture);
    patcher.HookExternal("IDirect3DDevice9::SetPixelShader", vtable[107], &OwnSetPixelShader, &g_own_set_pixel_shader);
    if (!patcher.Commit()) return false;
    g_panel = {&g_own_set_sampler, &g_own_set_texture, &g_own_set_pixel_shader,
        reinterpret_cast<void*>(&OwnSetSampler), reinterpret_cast<void*>(&OwnSetTexture),
        reinterpret_cast<void*>(&OwnSetPixelShader)};
    return true;
}

void BeforePresent(void* device)
{
    if (g_owner != 0 && ThreadId() == g_owner && Recording()) FlushPendingTag();
    if (g_present_handler != nullptr && g_owner != 0 && ThreadId() == g_owner) g_present_handler();
    if (g_owner != 0 && ThreadId() == g_owner) ProbeFrameEnd();
    g_water_figure_marks = g_water_handler != nullptr && g_water_frame != 0xFFFFFFFFU && g_frame - g_water_frame < 3;
    g_frame_wrote_depth = false;
    ++g_frame;
    if (g_distance > 0 && !g_impostors_ready && !g_impostors_failed && g_owner != 0 && ThreadId() == g_owner && g_enabled)
    {
        Sync();
        if (!CreateAtlas(static_cast<IDirect3DDevice9*>(device)))
        {
            g_impostors_failed = true;
            FreeAtlas();
            if (g_log != nullptr) g_log(L"[stability] impostors unavailable");
        }
    }
    if (g_ring == nullptr) return;
    const DWORD thread = ThreadId();
    if (g_owner == 0)
    {
        g_owner = thread;
        g_device = device;
        IDirect3DSurface9* back{};
        if (SUCCEEDED(static_cast<IDirect3DDevice9*>(device)->GetBackBuffer(0, 0, D3DBACKBUFFER_TYPE_MONO, &back)) && back != nullptr)
        {
            g_primary_rt = Word(back);
            back->Release();
        }
        std::memset(g_track_render, 0xCD, sizeof(g_track_render));
        std::memset(g_track_stage, 0xCD, sizeof(g_track_stage));
        std::memset(g_track_sampler, 0xCD, sizeof(g_track_sampler));
        g_real_classes_ok = HookRealDevice(static_cast<IDirect3DDevice9*>(device));
        g_enabled = g_wanted && g_real_classes_ok;
        if (g_log != nullptr)
            g_log(g_enabled ? L"[stability] D3D calls now run on the worker thread" : L"[stability] D3D worker not started");
        return;
    }
    if (thread == g_owner) Sync();
}

void SetEnabled(bool enabled)
{
    g_wanted = enabled;
    if (g_owner == 0) return;
    Sync();
    g_enabled = enabled && g_real_classes_ok;
}

const float* Camera()
{
    return g_have_camera ? g_camera : nullptr;
}

bool Enabled()
{
    return g_enabled;
}

bool WorldDrawnThisFrame()
{
    return g_world_frame == g_frame;
}

bool WorldDepthDrawn(std::uint32_t* elsewhere)
{
    if (elsewhere != nullptr) *elsewhere = g_world_depth_elsewhere;
    return g_world_depth_drawn;
}

IDirect3DDevice9* GameDevice()
{
    return g_real_classes_ok ? static_cast<IDirect3DDevice9*>(g_device) : nullptr;
}

bool WorldMatrices(D3DMATRIX* view, D3DMATRIX* projection)
{
    if (!g_have_world_matrices) return false;
    if (g_depth_camera_frame == g_frame)
    {
        *view = g_depth_view;
        *projection = g_depth_projection;
        // The last world view's projection differs from the one the world drew
        // its depth with: logged once a minute (what the weather used before).
        if (std::fabs(g_world_projection._43 - g_depth_projection._43) > 0.01f * std::fabs(g_depth_projection._43) ||
            std::fabs(g_world_projection._11 - g_depth_projection._11) > 0.01f * std::fabs(g_depth_projection._11))
        {
            static std::uint32_t strays = 0;
            static ULONGLONG next = 0;
            ++strays;
            const ULONGLONG now = GetTickCount64();
            if (now >= next && g_log != nullptr)
            {
                next = now + 60000;
                const D3DMATRIX& m = g_world_projection;
                const float n = m._33 != 0.0f ? -m._43 / m._33 : 0.0f;
                const float f = m._33 != 1.0f ? m._33 * n / (m._33 - 1.0f) : 0.0f;
                wchar_t line[200];
                swprintf_s(line, L"[d3d-queue] world camera kept for %u frame(s): the last projection set was another scene's (near %.1f far %.0f _11 %.3f)",
                    strays, n, f, m._11);
                g_log(line);
                strays = 0;
            }
        }
        return true;
    }
    *view = g_world_view;
    *projection = g_world_projection;
    return true;
}

std::uint32_t OtherDepthCameraDraws()
{
    const std::uint32_t count = g_depth_camera_other;
    g_depth_camera_other = 0;
    return count;
}

bool DeviceOnPrimaryTarget()
{
    return DeviceTargetIsPrimary();
}

DWORD GameFogColour()
{
    return g_game_fog_colour;
}

void SetExternalDraw(bool external)
{
    t_external_draw = external;
}

void SetFigureHighlight(FigureQuery query, HighlightHandler handler)
{
    g_highlight_handler = handler;
    g_highlight_query = query;
}

void SetBlendDepth(bool on)
{
    g_blend_depth = on;
}

void SetEffectMarks(bool on)
{
    g_effect_marks = on;
}

void SetEffectLayers(IDirect3DSurface9* colour, IDirect3DSurface9* transmittance)
{
    g_effect_colour = colour;
    g_effect_trans = transmittance;
    g_effect_pending = 0;
}

void SetPlateLayers(IDirect3DSurface9* colour, IDirect3DSurface9* transmittance)
{
    g_plate_colour = colour;
    g_plate_trans = transmittance;
    g_plate_pending = 0;
}

std::uint32_t PlatesPending()
{
    return g_plate_pending;
}

std::uint32_t EffectsPending()
{
    return g_effect_pending;
}

std::uint32_t EffectCopies()
{
    return g_effect_copies.exchange(0);
}

std::uint32_t EffectMisses(std::uint32_t* reason)
{
    *reason = g_effect_miss_reason.exchange(0);
    return g_effect_misses.exchange(0);
}

void SetFigureMarks(bool on)
{
    g_figure_marks = on;
}

void PlateRoutes(std::uint32_t* layered, std::uint32_t* late)
{
    *layered = g_plate_layered;
    *late = g_plate_late;
    g_plate_layered = g_plate_late = 0;
}

void SetPlateMarks(bool on)
{
    g_plate_marks = on;
}

void BlendDepthStats(std::uint32_t* draws, std::uint32_t* triangles, std::uint32_t* plates, std::uint32_t* not_plates)
{
    *draws = g_blend_depth_draws;
    *triangles = g_blend_depth_triangles;
    *plates = g_plate_draws;
    *not_plates = g_plate_away;
    g_blend_depth_draws = g_blend_depth_triangles = g_plate_draws = g_plate_away = 0;
}

void RedirectDepth(IDirect3DSurface9* from, IDirect3DSurface9* to)
{
    g_depth_to.store(to, std::memory_order_release);
    g_depth_from.store(from, std::memory_order_release);
}

void SetTagHandler(TagHandler handler)
{
    g_tag_handler = handler;
}

int DeviceLights(const D3DLIGHT9** lights, const BOOL** enabled)
{
    *lights = g_dev_lights;
    *enabled = g_dev_light_on;
    return static_cast<int>(kTrackedLights);
}

void SetDrawFilter(DrawFilter filter)
{
    g_draw_filter.store(filter, std::memory_order_release);
}

void SetRawDrawFilter(RawDrawFilter filter)
{
    g_raw_draw_filter.store(filter, std::memory_order_release);
}

HRESULT DrawUnfiltered(IDirect3DDevice9* device, const DrawCall& call)
{
    // g reaches the device itself, whether or not the worker runs.
    if (call.indexed) return g.draw_indexed(device, call.type, call.base, call.minimum, call.vertices, call.start, call.count);
    return g.draw(device, call.type, call.start, call.count);
}

void SetResetHandler(ResetHandler handler)
{
    for (ResetHandler& slot : g_reset_handlers)
    {
        if (slot == handler) return;
        if (slot == nullptr)
        {
            slot = handler;
            return;
        }
    }
}

void SetPresentHandler(PresentHandler handler)
{
    g_present_handler = handler;
}

void ProbeWater(int frames)
{
    g_probe_frames = frames;
}

void SetWaterHandler(WaterHandler handler)
{
    g_water_handler = handler;
}

bool WaterDrawnLately()
{
    return g_water_frame != 0xFFFFFFFFU && g_frame - g_water_frame < 30;
}

bool FigureMarksOn()
{
    return g_figure_marks || g_water_figure_marks;
}

std::uint32_t TakeWaterDraws()
{
    const std::uint32_t draws = g_water_draws;
    g_water_draws = 0;
    return draws;
}

IDirect3DSurface9* ReadableDepth()
{
    return g_depth_to.load(std::memory_order_acquire);
}

Counters TakeCounters()
{
    const Counters counters{g_draws, g_triangles, g_syncs, g_waited_syncs};
    g_draws = g_triangles = g_syncs = g_waited_syncs = 0;
    return counters;
}

namespace
{
// Far figures as sprites. Each armoured figure is about 15 trips through the
// game's material setup, and that setup is what limits a crowd. A far figure is
// drawn for real only every few frames, and then into a cell of an atlas; every
// frame it appears as one textured quad, and all the quads are a single draw.
constexpr int kAtlasWidth = 4096;
constexpr int kAtlasHeight = 4096;
constexpr int kCellSize = 192;
constexpr int kCellColumns = kAtlasWidth / kCellSize;
constexpr int kCellRows = kAtlasHeight / kCellSize;
constexpr int kCellCount = kCellColumns * kCellRows;
constexpr int kMaxFigures = 0x5DC;
constexpr int kMinFarFigures = 40;
constexpr D3DCOLOR kAtlasClear = 0xFFFF00FF;

enum Mode : std::uint8_t { kNormal, kRefresh, kSprite };

struct Impostor
{
    std::uint32_t root{};
    int cell{-1};
    Mode mode{kNormal};
    bool cleared{};
    std::uint32_t seen_frame{};
    bool rendered{};
    float crop[16]{};
};

struct Vertex { float x, y, z, rhw, u, v; };

void* g_skinned_draw{};
void* g_rigid_draw{};
Impostor g_impostors[kMaxFigures];
int g_free_cells[kCellCount];
int g_free_count{};
IDirect3DTexture9* g_atlas{};
IDirect3DSurface9* g_atlas_surface{};
IDirect3DSurface9* g_atlas_depth{};
IDirect3DPixelShader9* g_key_shader{};
std::uint32_t g_main_target{};
int g_refresh{4};
std::uint32_t g_setup_frame{0xFFFFFFFF};
std::uint32_t g_root_keys[4096]{};
std::uint16_t g_root_values[4096]{};
struct GeometryLink { std::uint32_t geometry, root, figure; };
GeometryLink g_geometry_links[1U << 15]{};
std::vector<Vertex> g_quads;
bool g_any_far{};

const char kKeyShader[] = R"(
sampler2D atlas : register(s0);
float4 main(float2 uv : TEXCOORD0) : COLOR
{
    float4 c = tex2D(atlas, uv);
    clip(max(max(abs(c.r - 1.0), c.g), abs(c.b - 1.0)) - 0.04);
    return float4(c.rgb, 1.0);
}
)";

void FreeAtlas()
{
    if (g_atlas_surface != nullptr) g_atlas_surface->Release();
    if (g_atlas_depth != nullptr) g_atlas_depth->Release();
    if (g_atlas != nullptr) g_atlas->Release();
    g_atlas_surface = g_atlas_depth = nullptr;
    g_atlas = nullptr;
    g_impostors_ready = false;
    for (Impostor& impostor : g_impostors) impostor = {};
}

bool CreateAtlas(IDirect3DDevice9* device)
{
    if (g_key_shader == nullptr)
    {
        const HMODULE compiler = LoadLibraryW(L"d3dcompiler_47.dll");
        const auto compile = compiler != nullptr ? reinterpret_cast<pD3DCompile>(GetProcAddress(compiler, "D3DCompile")) : nullptr;
        ID3DBlob* code{};
        ID3DBlob* errors{};
        if (compile == nullptr || FAILED(compile(kKeyShader, sizeof(kKeyShader) - 1, "impostor", nullptr, nullptr, "main", "ps_2_0", 0, 0, &code, &errors))) return false;
        const HRESULT created = device->CreatePixelShader(static_cast<const DWORD*>(code->GetBufferPointer()), &g_key_shader);
        code->Release();
        if (errors != nullptr) errors->Release();
        if (FAILED(created)) return false;
    }
    if (FAILED(device->CreateTexture(kAtlasWidth, kAtlasHeight, 1, D3DUSAGE_RENDERTARGET, D3DFMT_X8R8G8B8, D3DPOOL_DEFAULT, &g_atlas, nullptr))) return false;
    if (FAILED(g_atlas->GetSurfaceLevel(0, &g_atlas_surface))) return false;
    if (FAILED(device->CreateDepthStencilSurface(kAtlasWidth, kAtlasHeight, D3DFMT_D24S8, D3DMULTISAMPLE_NONE, 0, TRUE, &g_atlas_depth, nullptr))) return false;
    g_free_count = 0;
    for (int cell = kCellCount - 1; cell >= 0; --cell) g_free_cells[g_free_count++] = cell;
    IDirect3DSurface9* back_buffer{};
    if (FAILED(device->GetBackBuffer(0, 0, D3DBACKBUFFER_TYPE_MONO, &back_buffer))) return false;
    g_main_target = Word(back_buffer);
    back_buffer->Release();
    g_impostors_ready = true;
    return true;
}

const std::uint8_t* const* FigureRootTable()
{
    return reinterpret_cast<const std::uint8_t* const*>(game::Address(game1127::sym::FigureRoots.va));
}

int FindRoot(std::uint32_t root)
{
    std::uint32_t slot = ((root >> 4) ^ (root >> 13)) & 4095;
    for (int probes = 0; probes < 32; ++probes)
    {
        if (g_root_keys[slot] == 0) return -1;
        if (g_root_keys[slot] == root) return g_root_values[slot];
        slot = (slot + 1) & 4095;
    }
    return -1;
}

void AddRoot(std::uint32_t root, int figure)
{
    std::uint32_t slot = ((root >> 4) ^ (root >> 13)) & 4095;
    for (int probes = 0; probes < 32; ++probes)
    {
        if (g_root_keys[slot] == 0)
        {
            g_root_keys[slot] = root;
            g_root_values[slot] = static_cast<std::uint16_t>(figure);
            return;
        }
        slot = (slot + 1) & 4095;
    }
}

void ReleaseCell(Impostor& impostor)
{
    if (impostor.cell >= 0) g_free_cells[g_free_count++] = impostor.cell;
    impostor.cell = -1;
    impostor.rendered = false;
}

void DrawQuads(IDirect3DDevice9* device_object);
void QueueQuad(const std::uint8_t* renderer, Impostor& impostor, const std::uint8_t* root);

void SetUpFrame(const std::uint8_t* renderer)
{
    g_setup_frame = g_frame;
    std::memset(g_root_keys, 0, sizeof(g_root_keys));
    const std::uint8_t* const* const roots = FigureRootTable();
    const float* const camera = g_have_camera ? g_camera : nullptr;
    int far_count = 0;
    const float limit = static_cast<float>(g_distance) * static_cast<float>(g_distance);
    static bool far_flags[kMaxFigures];
    for (int i = 1; i < kMaxFigures; ++i)
    {
        far_flags[i] = false;
        const std::uint8_t* const root = roots[i];
        if (root == nullptr) continue;
        AddRoot(Word(root), i);
        if (camera == nullptr || g_distance <= 0) continue;
        const auto* const position = reinterpret_cast<const float*>(root + 0x90);
        const float dx = position[0] - camera[0];
        const float dy = position[1] - camera[1];
        const float dz = position[2] - camera[2];
        if (dx * dx + dy * dy + dz * dz > limit)
        {
            far_flags[i] = true;
            ++far_count;
        }
    }
    g_any_far = far_count >= kMinFarFigures;
    for (int i = 1; i < kMaxFigures; ++i)
    {
        Impostor& impostor = g_impostors[i];
        const std::uint32_t root = Word(roots[i]);
        if (impostor.root != root)
        {
            ReleaseCell(impostor);
            impostor = {};
            impostor.root = root;
        }
        if (root == 0) continue;
        impostor.cleared = false;
        if (!g_any_far || !far_flags[i] || i == stability::PlayerFigure())
        {
            ReleaseCell(impostor);
            impostor.mode = kNormal;
            continue;
        }
        if (impostor.cell < 0)
        {
            if (g_free_count == 0)
            {
                impostor.mode = kNormal;
                continue;
            }
            impostor.cell = g_free_cells[--g_free_count];
            impostor.rendered = false;
        }
        // Redrawn when its skeleton moved; an unchanged pose would redraw the same image.
        const int updated = stability::FigureUpdateState(i);
        const bool due = !impostor.rendered || (updated < 0 ? (g_frame + static_cast<std::uint32_t>(i)) % static_cast<std::uint32_t>(g_refresh) == 0 : updated == 1);
        impostor.mode = due ? kRefresh : kSprite;
        // Only figures the game was still drawing: not stealthed, not out of its range.
        const auto* const node = reinterpret_cast<const std::uint8_t*>(static_cast<std::uintptr_t>(root));
        if (impostor.rendered && g_frame - impostor.seen_frame <= 2 && (node[0x20] & 1) == 0)
            QueueQuad(renderer, impostor, node);
    }
    // Before anything else of the figures' pass, so name plates land on top.
    if (!g_quads.empty()) DrawQuads(static_cast<IDirect3DDevice9*>(g_device));
}

int FigureOfGeometry(std::uint32_t geometry)
{
    GeometryLink& link = g_geometry_links[((geometry >> 4) ^ (geometry >> 19)) & ((1U << 15) - 1)];
    if (link.geometry == geometry && FindRoot(link.root) == static_cast<int>(link.figure) && link.figure != 0) return static_cast<int>(link.figure);
    const auto* node = reinterpret_cast<const std::uint8_t*>(static_cast<std::uintptr_t>(geometry));
    for (int depth = 0; depth < 24 && node != nullptr; ++depth)
    {
        const int figure = FindRoot(Word(node));
        if (figure >= 0)
        {
            link = {geometry, Word(node), static_cast<std::uint32_t>(figure)};
            return figure;
        }
        node = *reinterpret_cast<const std::uint8_t* const*>(node + 0x24);
    }
    link = {geometry, 0, 0};
    return -1;
}

struct Projected { float x, y, z, w, half_x, half_y; };

bool Project(const std::uint8_t* renderer, const std::uint8_t* root, Projected& out)
{
    const auto* const bound = reinterpret_cast<const float*>(root + 0x28);
    const auto* const position = reinterpret_cast<const float*>(root + 0x90);
    float center[3] = {bound[0], bound[1], bound[2]};
    float radius = bound[3];
    const float dx = center[0] - position[0];
    const float dy = center[1] - position[1];
    const float dz = center[2] - position[2];
    if (!(radius > 20.0f && radius < 400.0f) || dx * dx + dy * dy + dz * dz > 400.0f * 400.0f)
    {
        center[0] = position[0];
        center[1] = position[1];
        center[2] = position[2];
        radius = 110.0f;
    }
    float clip[16] = {center[0], center[1], center[2], 1.0f};
    MultiplyInPlace(clip, reinterpret_cast<const float*>(renderer + 0x6D0));
    MultiplyInPlace(clip, reinterpret_cast<const float*>(renderer + 0x710));
    if (clip[3] < 1.0f) return false;
    const auto* const projection = reinterpret_cast<const float*>(renderer + 0x710);
    const float margin = radius * 1.15f;
    out = {clip[0] / clip[3], clip[1] / clip[3], clip[2] / clip[3], clip[3],
        margin * std::max(projection[0], -projection[0]) / clip[3], margin * std::max(projection[5], -projection[5]) / clip[3]};
    return true;
}

void QueueQuad(const std::uint8_t* renderer, Impostor& impostor, const std::uint8_t* root)
{
    Projected p;
    if (!Project(renderer, root, p)) return;
    if (p.x + p.half_x < -1.0f || p.x - p.half_x > 1.0f || p.y + p.half_y < -1.0f || p.y - p.half_y > 1.0f) return;
    const float width = static_cast<float>(g_track_viewport.Width);
    const float height = static_cast<float>(g_track_viewport.Height);
    const float left = static_cast<float>(g_track_viewport.X) + (p.x - p.half_x + 1.0f) * 0.5f * width;
    const float right = static_cast<float>(g_track_viewport.X) + (p.x + p.half_x + 1.0f) * 0.5f * width;
    const float top = static_cast<float>(g_track_viewport.Y) + (1.0f - (p.y + p.half_y)) * 0.5f * height;
    const float bottom = static_cast<float>(g_track_viewport.Y) + (1.0f - (p.y - p.half_y)) * 0.5f * height;
    const float u0 = static_cast<float>((impostor.cell % kCellColumns) * kCellSize) / kAtlasWidth;
    const float v0 = static_cast<float>((impostor.cell / kCellColumns) * kCellSize) / kAtlasHeight;
    const float u1 = u0 + static_cast<float>(kCellSize) / kAtlasWidth;
    const float v1 = v0 + static_cast<float>(kCellSize) / kAtlasHeight;
    const float rhw = 1.0f / p.w;
    const Vertex a{left - 0.5f, top - 0.5f, p.z, rhw, u0, v0};
    const Vertex b{right - 0.5f, top - 0.5f, p.z, rhw, u1, v0};
    const Vertex c{left - 0.5f, bottom - 0.5f, p.z, rhw, u0, v1};
    const Vertex d2{right - 0.5f, bottom - 0.5f, p.z, rhw, u1, v1};
    g_quads.push_back(a);
    g_quads.push_back(b);
    g_quads.push_back(c);
    g_quads.push_back(b);
    g_quads.push_back(d2);
    g_quads.push_back(c);
}

void BeginRedirect(IDirect3DDevice9* device, Impostor& impostor, const std::uint8_t* renderer, const std::uint8_t* root)
{
    const std::uint32_t dev = Word(device);
    if (!impostor.cleared)
    {
        Projected p{};
        if (Project(renderer, root, p))
        {
            std::memset(impostor.crop, 0, sizeof(impostor.crop));
            impostor.crop[0] = 1.0f / p.half_x;
            impostor.crop[5] = 1.0f / p.half_y;
            impostor.crop[10] = 1.0f;
            impostor.crop[12] = -p.x / p.half_x;
            impostor.crop[13] = -p.y / p.half_y;
            impostor.crop[15] = 1.0f;
        }
    }
    auto* const target = Reserve(kRenderTarget, 16);
    target[1] = dev; target[2] = 0; target[3] = Word(g_atlas_surface);
    auto* const depth = Reserve(kDepthStencil, 12);
    depth[1] = dev; depth[2] = Word(g_atlas_depth);
    D3DVIEWPORT9 view{};
    view.X = static_cast<DWORD>(impostor.cell % kCellColumns) * kCellSize;
    view.Y = static_cast<DWORD>(impostor.cell / kCellColumns) * kCellSize;
    view.Width = view.Height = kCellSize;
    view.MinZ = 0.0f;
    view.MaxZ = 1.0f;
    auto* const viewport = Reserve(kViewport, 8 + sizeof(D3DVIEWPORT9));
    viewport[1] = dev;
    std::memcpy(viewport + 2, &view, sizeof(view));
    if (!impostor.cleared)
    {
        impostor.cleared = true;
        auto* const clear = Reserve(kClear, 24);
        clear[1] = dev; clear[2] = D3DCLEAR_TARGET | D3DCLEAR_ZBUFFER; clear[3] = kAtlasClear;
        const float z = 1.0f;
        std::memcpy(clear + 4, &z, 4);
        clear[5] = 0;
    }
    g_redirect_crop = impostor.crop;
    if (g_have_projection)
    {
        auto* const w = Reserve(kTransform, 12 + 64);
        w[1] = dev; w[2] = D3DTS_PROJECTION;
        std::memcpy(w + 3, &g_track_projection, 64);
        MultiplyInPlace(reinterpret_cast<float*>(w + 3), impostor.crop);
    }
}

void EndRedirect(IDirect3DDevice9* device)
{
    const std::uint32_t dev = Word(device);
    g_redirect_crop = nullptr;
    auto* const target = Reserve(kRenderTarget, 16);
    target[1] = dev; target[2] = 0; target[3] = g_track_rt;
    auto* const depth = Reserve(kDepthStencil, 12);
    depth[1] = dev; depth[2] = g_track_ds;
    auto* const viewport = Reserve(kViewport, 8 + sizeof(D3DVIEWPORT9));
    viewport[1] = dev;
    std::memcpy(viewport + 2, &g_track_viewport, sizeof(g_track_viewport));
    if (g_have_projection)
    {
        auto* const w = Reserve(kTransform, 12 + 64);
        w[1] = dev; w[2] = D3DTS_PROJECTION;
        std::memcpy(w + 3, &g_track_projection, 64);
    }
}

template <typename Original, typename... Args>
void DrawFigurePart(Original original, std::uint8_t* renderer, void* geometry, Args... args)
{
    if (!g_impostors_ready || g_distance <= 0 || !Recording() || g_track_rt != g_main_target)
    {
        original(renderer, nullptr, geometry, args...);
        return;
    }
    if (g_setup_frame != g_frame) SetUpFrame(renderer);
    const int figure = g_any_far ? FigureOfGeometry(Word(geometry)) : -1;
    if (figure < 0 || g_impostors[figure].mode == kNormal)
    {
        original(renderer, nullptr, geometry, args...);
        return;
    }
    Impostor& impostor = g_impostors[figure];
    const auto* const root = reinterpret_cast<const std::uint8_t*>(static_cast<std::uintptr_t>(impostor.root));
    impostor.seen_frame = g_frame;
    if (impostor.mode == kSprite) return;
    auto* const device = static_cast<IDirect3DDevice9*>(g_device);
    BeginRedirect(device, impostor, renderer, root);
    original(renderer, nullptr, geometry, args...);
    EndRedirect(device);
    impostor.rendered = true;
}

// Whether this figure part belongs to a highlighted figure (SetFigureHighlight);
// keeps its bound on screen for the draws inside.
bool HighlightPart(std::uint8_t* renderer, void* geometry)
{
    if (g_highlight_query == nullptr || geometry == nullptr || !OnPrimaryTarget()) return false;
    if (g_setup_frame != g_frame) SetUpFrame(renderer);
    const int figure = FigureOfGeometry(Word(geometry));
    if (figure <= 0 || figure >= kMaxFigures || !g_highlight_query(figure)) return false;
    const std::uint8_t* const root = FigureRootTable()[figure];
    Projected p;
    if (root == nullptr || !Project(renderer, root, p)) return false;
    g_highlight_screen[0] = p.x;
    g_highlight_screen[1] = p.y;
    g_highlight_screen[2] = p.half_x;
    g_highlight_screen[3] = p.half_y;
    g_highlight_figure = figure;
    const auto* const position = reinterpret_cast<const float*>(root + 0x90);
    g_highlight_world[0] = position[0];
    g_highlight_world[1] = position[1];
    g_highlight_world[2] = position[2];
    g_highlight_world[3] = reinterpret_cast<const float*>(root + 0x28)[3];
    std::memcpy(g_highlight_vp, renderer + 0x6D0, sizeof(g_highlight_vp));
    MultiplyInPlace(g_highlight_vp, reinterpret_cast<const float*>(renderer + 0x710));
    return true;
}

void __fastcall SkinnedDrawHook(std::uint8_t* renderer, void*, void* geometry, void* data, void* skin, void* state, void* bound)
{
    probe::Scope probe_scope(probe::kSkinnedDraw);
    struct InFigure
    {
        InFigure() { ++g_in_figure; }
        ~InFigure() { --g_in_figure; }
    } in_figure;
    struct InHighlight
    {
        bool on;
        explicit InHighlight(bool picked) : on(picked) { if (on) ++g_in_highlight; }
        ~InHighlight() { if (on) --g_in_highlight; }
    } in_highlight(HighlightPart(renderer, geometry));
    DrawFigurePart(reinterpret_cast<void(__fastcall*)(std::uint8_t*, void*, void*, void*, void*, void*, void*)>(g_skinned_draw), renderer, geometry, data, skin, state, bound);
}

void __fastcall RigidDrawHook(std::uint8_t* renderer, void*, void* geometry, void* a, void* b, void* c, void* e, void* f)
{
    probe::Scope probe_scope(probe::kRigidDraw);
    // Name plates hang under the figure too, and are the rigid parts with no
    // shader of their own. They stay in the scene and keep drawing every frame.
    if (geometry == nullptr || *reinterpret_cast<void* const*>(static_cast<std::uint8_t*>(geometry) + 0xE0) == nullptr)
    {
        // A name plate when it hangs under a figure (any: a creature drawn
        // through the rigid path, an invisible portal NPC); WantsPlateMark
        // then keeps only those facing the camera.
        bool plate = false;
        if (geometry != nullptr && g_plate_marks && Recording() && OnPrimaryTarget())
        {
            if (g_setup_frame != g_frame) SetUpFrame(renderer);
            const int figure = FigureOfGeometry(Word(geometry));
            plate = figure > 0 && figure < kMaxFigures;
        }
        if (plate) ++g_in_plate;
        reinterpret_cast<void(__fastcall*)(std::uint8_t*, void*, void*, void*, void*, void*, void*, void*)>(g_rigid_draw)(renderer, nullptr, geometry, a, b, c, e, f);
        if (plate) --g_in_plate;
        return;
    }
    // Shields, weapons and other rigid parts of a figure count as the figure
    // for the marks (world objects draw through here too, and do not).
    bool part = false;
    if (g_figure_marks && Recording() && OnPrimaryTarget())
    {
        if (g_setup_frame != g_frame) SetUpFrame(renderer);
        const int figure = FigureOfGeometry(Word(geometry));
        // Any figure: creatures like drakes draw through the rigid path.
        // (Glows are blended and never marked, so a book-holder's glow is safe.)
        part = figure > 0 && figure < kMaxFigures;
    }
    if (part) ++g_in_figure;
    const bool highlight = HighlightPart(renderer, geometry);
    if (highlight) ++g_in_highlight;
    DrawFigurePart(reinterpret_cast<void(__fastcall*)(std::uint8_t*, void*, void*, void*, void*, void*, void*, void*)>(g_rigid_draw), renderer, geometry, a, b, c, e, f);
    if (highlight) --g_in_highlight;
    if (part) --g_in_figure;
}


void RestoreRender(std::uint32_t device, std::uint32_t state, std::uint32_t fallback)
{
    PutRender(device, state, g_track_render[state] != kUnknown ? g_track_render[state] : fallback);
}

void DrawQuads(IDirect3DDevice9* device_object)
{
    const std::uint32_t device = Word(device_object);
    const auto count = static_cast<std::uint32_t>(g_quads.size());
    const std::uint32_t bytes = 12 + count * sizeof(Vertex);
    { auto* const w = Reserve(kVertexShader, 12); w[1] = device; w[2] = 0; }
    { auto* const w = Reserve(kPixelShader, 12); w[1] = device; w[2] = Word(g_key_shader); }
    { auto* const w = Reserve(kFvf, 12); w[1] = device; w[2] = D3DFVF_XYZRHW | D3DFVF_TEX1; }
    { auto* const w = Reserve(kTexture, 16); w[1] = device; w[2] = 0; w[3] = Word(g_atlas); }
    const auto sampler = [&](std::uint32_t type, std::uint32_t value) {
        auto* const w = Reserve(kSampler, 20);
        w[1] = device; w[2] = 0; w[3] = type; w[4] = value;
    };
    sampler(D3DSAMP_MINFILTER, D3DTEXF_POINT);
    sampler(D3DSAMP_MAGFILTER, D3DTEXF_POINT);
    sampler(D3DSAMP_MIPFILTER, D3DTEXF_NONE);
    sampler(D3DSAMP_ADDRESSU, D3DTADDRESS_CLAMP);
    sampler(D3DSAMP_ADDRESSV, D3DTADDRESS_CLAMP);
    PutRender(device, D3DRS_ZENABLE, TRUE);
    PutRender(device, D3DRS_ZWRITEENABLE, TRUE);
    PutRender(device, D3DRS_ZFUNC, D3DCMP_LESSEQUAL);
    PutRender(device, D3DRS_CULLMODE, D3DCULL_NONE);
    PutRender(device, D3DRS_ALPHATESTENABLE, FALSE);
    PutRender(device, D3DRS_ALPHABLENDENABLE, FALSE);
    PutRender(device, D3DRS_FOGENABLE, FALSE);
    PutRender(device, D3DRS_COLORWRITEENABLE, 0xF);
    auto* const w = Reserve(kDrawUp, bytes);
    w[1] = device; w[2] = count / 3;
    std::memcpy(w + 3, g_quads.data(), count * sizeof(Vertex));
    g_quads.clear();
    RestoreRender(device, D3DRS_ZENABLE, D3DZB_TRUE);
    RestoreRender(device, D3DRS_ZWRITEENABLE, TRUE);
    RestoreRender(device, D3DRS_ZFUNC, D3DCMP_LESSEQUAL);
    RestoreRender(device, D3DRS_CULLMODE, D3DCULL_CCW);
    RestoreRender(device, D3DRS_ALPHATESTENABLE, FALSE);
    RestoreRender(device, D3DRS_ALPHABLENDENABLE, FALSE);
    RestoreRender(device, D3DRS_FOGENABLE, FALSE);
    RestoreRender(device, D3DRS_COLORWRITEENABLE, 0xF);
    const auto restore_sampler = [&](std::uint32_t type, std::uint32_t fallback) {
        sampler(type, g_track_sampler[type] != kUnknown ? g_track_sampler[type] : fallback);
    };
    restore_sampler(D3DSAMP_MINFILTER, D3DTEXF_POINT);
    restore_sampler(D3DSAMP_MAGFILTER, D3DTEXF_POINT);
    restore_sampler(D3DSAMP_MIPFILTER, D3DTEXF_NONE);
    restore_sampler(D3DSAMP_ADDRESSU, D3DTADDRESS_WRAP);
    restore_sampler(D3DSAMP_ADDRESSV, D3DTADDRESS_WRAP);
    { auto* const t = Reserve(kTexture, 16); t[1] = device; t[2] = 0; t[3] = g_track_texture0; }
    { auto* const t = Reserve(kVertexShader, 12); t[1] = device; t[2] = g_track_vs; }
    { auto* const t = Reserve(kPixelShader, 12); t[1] = device; t[2] = g_track_ps; }
    if (g_track_uses_fvf) { auto* const t = Reserve(kFvf, 12); t[1] = device; t[2] = g_track_fvf; }
    else if (g_track_decl != 0) { auto* const t = Reserve(kDeclaration, 12); t[1] = device; t[2] = g_track_decl; }
}

}  // namespace

bool InstallImpostors(LogFunction log)
{
    static Patcher patcher("d3d-queue-impostors", log);
    patcher.Hook(game1127::sym::SkinnedDraw, &SkinnedDrawHook, &g_skinned_draw);
    patcher.Hook(game1127::sym::RigidDraw, &RigidDrawHook, &g_rigid_draw);
    return patcher.Commit();
}

void SetImpostors(int distance, int refresh_frames)
{
    if (distance >= 0) g_distance = distance;
    if (refresh_frames > 0) g_refresh = refresh_frames;
}

bool Install(LogFunction log, void** vtable, bool hook_present)
{
    g_log = log;
    if (g_panel.set_sampler_state == nullptr || vtable == nullptr) return false;
    std::copy_n(vtable, kDeviceSlots, g_inner_vtable);
    g_ring = static_cast<std::uint8_t*>(VirtualAlloc(nullptr, kRingBytes, MEM_COMMIT | MEM_RESERVE, PAGE_READWRITE));
    g_wake = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    if (g_ring == nullptr || g_wake == nullptr) return false;
    if (!hook_present) return true;
    // Only to learn the game's device from its first Present.
    static Patcher patcher("d3d-queue-start", log);
    patcher.HookExternal("IDirect3DDevice9::Present", vtable[17], &PresentHook, &g_inner_present);
    return patcher.Commit();
}
}  // namespace btmod::d3d_queue
