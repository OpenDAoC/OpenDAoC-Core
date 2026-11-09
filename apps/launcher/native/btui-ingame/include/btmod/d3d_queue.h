// Runs the game's Direct3D work on a second thread.
//
// In a crowd about a third of the game thread's frame is spent inside d3d9.dll
// and the driver, setting state one call at a time. State changes and draws are
// recorded into a ring buffer instead, and a worker replays them in order. Any
// other device or resource call (Lock, Get*, Release, Reset...) first waits for
// the worker to catch up, so it sees the same device the game would have.
#pragma once

#include "btmod/game.h"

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

struct Counters
{
    std::uint32_t draws;
    std::uint32_t triangles;
    std::uint32_t syncs;
    std::uint32_t waited_syncs;
};
Counters TakeCounters();
}  // namespace btmod::d3d_queue
