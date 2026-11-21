// Runs the game's Direct3D work on a second thread.
//
// In a crowd about a third of the game thread's frame is spent inside d3d9.dll
// and the driver, setting state one call at a time. State changes and draws are
// recorded into a ring buffer instead, and a worker replays them in order. Any
// other device or resource call (Lock, Get*, Release, Reset...) first waits for
// the worker to catch up, so it sees the same device the game would have.
#pragma once

#include "btmod/game.h"

#include <d3d9.h>

#include <cstdint>

namespace btmod::d3d_queue
{
struct PanelPassthroughs
{
    void** set_sampler_state;
    void** set_texture;
    void** set_pixel_shader;
    void* sampler_hook;
    void* texture_hook;
    void* pixel_shader_hook;
};

// Records through the Stats panel's own device hooks, which keep doing their
// work on the game thread. Before Install.
void AdoptPanelHooks(const PanelPassthroughs& passthroughs);

// hook_present: false when the caller owns the Present hook and calls
// BeforePresent itself. Needs AdoptPanelHooks to have run.
bool Install(LogFunction log, void** device_vtable, bool hook_present);

// At the top of Present, on the thread that renders.
void BeforePresent(void* device);

// Far figures drawn as sprites from a texture atlas. Needs Install to have run.
bool InstallImpostors(LogFunction log);
void SetImpostors(int distance, int refresh_frames);

// Takes effect at once; only call right after BeforePresent's Present returned.
void SetEnabled(bool enabled);
bool Enabled();

// Camera position then forward axis (world space), null before the first 3D frame.
const float* Camera();

// Whether the world camera was set since the last Present: the game re-presents
// some frames without drawing the world again. Game thread.
bool WorldDrawnThisFrame();

// The game's device once the worker hooked it, else null.
IDirect3DDevice9* GameDevice();

// The view and projection the world was last drawn with (game thread, as set).
bool WorldMatrices(D3DMATRIX* view, D3DMATRIX* projection);

// The last fog colour the game set; it keeps it matched to the sky.
DWORD GameFogColour();

// Every SetDepthStencilSurface(from) the game makes binds `to` instead, so the
// world's depth lands in a surface a pass can read. Null `to` stops it. The
// caller keeps both alive while redirected.
void RedirectDepth(IDirect3DSurface9* from, IDirect3DSurface9* to);

// Blended world draws that write no depth (terrain where zones meet, among
// others) are recorded again into depth only (no colour, alpha tested), so a
// depth-reading pass doesn't see sky through them. Game thread.
void SetBlendDepth(bool on);
// While on, figures (characters, creatures: the game's skinned draws) also
// set stencil bit kFigureStencil, so a pass can leave them alone (settled
// snow and wet ground stay off cloaks and armour). The pass clears it.
constexpr unsigned kFigureStencil = 0x80;
void SetFigureMarks(bool on);
// While on, name plates (the text over figures) write no depth and set
// stencil bit kPlateStencil on their visible pixels instead, so the passes
// leave them alone: no fog, snow or wet over a name, and plates don't cut
// pieces out of each other. The pass clears it.
constexpr unsigned kPlateStencil = 0x40;
void SetPlateMarks(bool on);
// Diagnostics since the last call: draws and triangles given depth; name plate
// draws marked, and plate-like draws left alone as not facing the camera.
void BlendDepthStats(std::uint32_t* draws, std::uint32_t* triangles, std::uint32_t* plates, std::uint32_t* not_plates);

// Around a pass btmod draws itself: the states it sets are not recorded as the
// game's (its fog colour).
void SetExternalDraw(bool external);

// SetClipPlane(kTagBase | n) from the game thread is not a clip plane: it runs
// handler(device, n) where the call lands in the stream, on whichever thread
// drives the device then, so a pass can draw between the game's own draws.
inline constexpr DWORD kTagBase = 0x57455400U;  // 'WET'
inline constexpr DWORD kTagMask = 0xFFU;
using TagHandler = void (*)(IDirect3DDevice9* device, DWORD n);
void SetTagHandler(TagHandler handler);

// Runs before the device is reset (free state blocks and default-pool resources).
using ResetHandler = void (*)();
void SetResetHandler(ResetHandler handler);

// On the game thread just before each Present (frames the game draws without
// its interface still end here).
using PresentHandler = void (*)();
void SetPresentHandler(PresentHandler handler);

struct Counters
{
    std::uint32_t draws;
    std::uint32_t triangles;
    std::uint32_t syncs;
    std::uint32_t waited_syncs;
};
Counters TakeCounters();
}  // namespace btmod::d3d_queue
