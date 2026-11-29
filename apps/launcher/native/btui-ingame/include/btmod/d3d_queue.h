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

// With the Stats panel off (weather, trees and water still on): pass-through
// hooks of the queue's own on the same three device methods. Before Install;
// nothing to do when the panel's hooks are already in.
bool HookDeviceWithoutPanel(LogFunction log, void** device_vtable);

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

// Whether a world draw has written depth into the readable depth surface
// (RedirectDepth's target) since it was last cleared. Without it the surface
// reads as open sky everywhere, and a pass reading it would fog the whole
// world. elsewhere: world draws that wrote depth into another surface since
// that clear. Game thread.
bool WorldDepthDrawn(std::uint32_t* elsewhere);

// The game's device once the worker hooked it, else null.
IDirect3DDevice9* GameDevice();

// The view and projection the world was drawn with (game thread, as set):
// this frame's first world draw that wrote depth, else the last world view set.
bool WorldMatrices(D3DMATRIX* view, D3DMATRIX* projection);
// Depth-writing world draws since the last call that used another camera than
// the frame's first one (a 3D scene drawn after the world). Game thread.
std::uint32_t OtherDepthCameraDraws();

// Whether the draw currently being replayed targets the presentable back
// buffer. Device-thread filters must not replace geometry in reflections,
// shadow maps, or other off-screen passes with a main-world shader.
bool DeviceOnPrimaryTarget();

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
// While on, name plates (the text over figures) go to the plate layers (see
// SetPlateLayers) and are laid over the finished weather exactly as drawn.
// Plates whose blend the layers can't take write no depth and set stencil
// bit kPlateStencil on their visible pixels instead. The pass clears it.
constexpr unsigned kPlateStencil = 0x40;
void SetPlateMarks(bool on);
// Diagnostics since the last call: plate draws sent to the plate layers, and
// plate draws that came after the weather pass had already run that frame.
void PlateRoutes(std::uint32_t* layered, std::uint32_t* late);
// While on, spell effects (blended world draws with the game's fog off and no
// depth write) are drawn into the layers set by SetEffectLayers instead of
// the back buffer: the colour layer (cleared to black, alpha 1) gathers what
// they add, the transmittance layer (white) how much of the scene shows
// through, per channel. The owner lays scene x T + C over its finished frame,
// so the effects look exactly as with no weather. Game thread.
void SetEffectMarks(bool on);
// Device thread: the layers (back-buffer size), or nullptr; resets the count
// of effect draws gone to them (EffectsPending). EffectCopies: since the last
// call (diagnostics).
void SetEffectLayers(IDirect3DSurface9* colour, IDirect3DSurface9* transmittance);
std::uint32_t EffectsPending();
// The same for name plates (SetPlateMarks), in their own pair so the owner can
// lay them over everything it draws, the falling rain and snow included.
void SetPlateLayers(IDirect3DSurface9* colour, IDirect3DSurface9* transmittance);
std::uint32_t PlatesPending();
std::uint32_t EffectCopies();
// Effect and plate colour draws that could not go to their layer since the
// last call (drawn as the game drew them), and the last reason (1 no layers,
// 2 no render target, 3 size or multisampling, 4 SetRenderTarget failed).
std::uint32_t EffectMisses(std::uint32_t* reason);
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

// Sees every game draw on the device thread right before it reaches the
// device (the worker while recording, else the game thread), with the game's
// state set. Returning true means the filter drew it itself (with its own
// shaders, say) and put the state back; false lets the draw through as it is.
// Not called for btmod's own passes or the raw copies described below.
struct DrawCall
{
    bool indexed;
    D3DPRIMITIVETYPE type;
    INT base;
    UINT minimum;
    UINT vertices;
    UINT start;
    UINT count;
};
using DrawFilter = bool (*)(IDirect3DDevice9* device, const DrawCall& call);
void SetDrawFilter(DrawFilter filter);
// Sees the raw copies the queue inserts for depth/plate/effect handling. The
// device state is already set for the copy. Returning true suppresses that raw
// draw. This is intentionally separate from DrawFilter: a copy must not be
// reclassified as a new game draw.
using RawDrawFilter = bool (*)(IDirect3DDevice9* device, const DrawCall& call);
void SetRawDrawFilter(RawDrawFilter filter);
// Draws the call as given, unfiltered (for a filter that changed the state).
HRESULT DrawUnfiltered(IDirect3DDevice9* device, const DrawCall& call);
// Highlighted figures: every solid draw of a figure the query picks (game
// thread, figure = the object's +0x1764) gets the handler called right before
// it, on the device thread, with the game's state for that draw bound. wvp is
// the draw's c0-c3 (transpose(world * view * projection)); center/half are the
// figure's bound on screen in NDC. The handler draws what it likes and must put
// back every state it changes. Needs InstallImpostors (its figure draw hooks).
// figure/frame tell the handler which body and frame a draw belongs to (a
// figure draws in several parts each frame); position is the figure root's
// world translation (render space, up is -z), radius its bound radius, and
// view_projection the world camera (row vectors: clip = [x y z 1] * vp).
struct Highlight
{
    DrawCall call;
    float wvp[16];
    float center_x, center_y, half_x, half_y;
    int figure;
    std::uint32_t frame;
    float position[3];
    float radius;
    float view_projection[16];
};
using FigureQuery = bool (*)(int figure);
using HighlightHandler = void (*)(IDirect3DDevice9* device, const Highlight& highlight);
void SetFigureHighlight(FigureQuery query, HighlightHandler handler);
// The game's lights 0..n-1 as the device has them (GetLight does not answer
// on this device). Only valid on the device thread, inside a draw filter.
int DeviceLights(const D3DLIGHT9** lights, const BOOL** enabled);

// Runs before the device is reset (free state blocks and default-pool resources).
// Each feature adds its own (up to four).
using ResetHandler = void (*)();
void SetResetHandler(ResetHandler handler);

// On the game thread just before each Present (frames the game draws without
// its interface still end here).
using PresentHandler = void (*)();
void SetPresentHandler(PresentHandler handler);

// Logs the next `frames` frames' draws and render targets (game thread).
void ProbeWater(int frames);

// Water: the game's Shrouded Isles water (vertex shader fingerprint
// kWaterShader, blended, no depth write) on the back buffer. Before the
// frame's first water draw the handler gets kWaterBegin (the world's opaque
// part is drawn: copy what lies under the water); right after each water draw
// it gets kWaterDrawn with that draw, its geometry and the game's vertex
// shader constants still bound, so it can draw the same surface again. On the
// thread that drives the device, where the draw lands in the stream.
inline constexpr unsigned long long kWaterShader = 0xd42b27c1bddf3984ULL;
struct WaterDraw
{
    D3DPRIMITIVETYPE type;
    INT base;
    UINT minimum, vertices, start, count;
    bool indexed;
    float proj11, proj22;  // the world projection's scale: screen size of a unit at a distance
};
enum WaterEvent
{
    kWaterBegin,
    kWaterDrawn,
};
using WaterHandler = void (*)(IDirect3DDevice9* device, int event, const WaterDraw* draw);
void SetWaterHandler(WaterHandler handler);
// Whether figures are being marked (for the weather's or the water's sake):
// whoever draws at the world's end clears the stencil then. Game thread.
bool FigureMarksOn();
// Whether the game drew water in the last few frames. Game thread.
bool WaterDrawnLately();
// Water draws seen since the last call (game thread), for diagnostics.
std::uint32_t TakeWaterDraws();
// The readable depth surface world depth is redirected to (RedirectDepth), or null.
IDirect3DSurface9* ReadableDepth();

struct Counters
{
    std::uint32_t draws;
    std::uint32_t triangles;
    std::uint32_t syncs;
    std::uint32_t waited_syncs;
};
Counters TakeCounters();
}  // namespace btmod::d3d_queue
