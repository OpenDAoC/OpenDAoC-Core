// Crash guards and frame-time telemetry for game1127.dll.
//
// Each guard closes one crash seen in the field (see stability_win.cpp).
// btmod-stability.txt next to game1127.dll turns features on or off, one
// `<feature> on|off` per line:
//
//   packet-guard   drop TCP/UDP frames too long for the client's buffers (on)
//   esc-guard      survive Esc on a screen whose window never loaded (on)
//   perf           write frame-time statistics to btmod-perf.log (off); with
//                  btmod-probes.txt (hex addresses) also per-function timings
//                  to btmod-probes.log
//   fps-cap <n>    world frame rate cap; 0 keeps the client's own 125 (1000)
//   sse-math       SSE versions of the scene graph's hottest math (on)
//   geometry-fastpath  skip the Stats panel's lock for scene geometry (on)
//   crowd-lod      update far figures' skeletons less often in crowds (on)
//   bound-defer    merge a crowd's bounds once per frame instead of per figure (on)
//   place-defer    figure jobs: animation, clock and world update of every figure
//                  run together after the object loop, the placement world update
//                  dropped (on)
//   props-skip     with place-defer, skip a figure's per-frame effects update
//                  (0x656650, which hands each part the lights and projected
//                  textures reaching it) unless it was re-parented or its node
//                  count changed, refreshing 1 frame in 8 (off: parts kept a stale
//                  light set and flashed)
//   figure-threads <n>  worker threads for figure jobs; -1 picks from the CPU,
//                  0 runs them on the game thread (-1)
//   bone-palettes  compute figure-shader bone matrices in the figure jobs (on)
//   d3d-thread     run Direct3D calls on a second thread (on)
//   crowd-cap <n>  draw only the nearest n figures; 0 draws them all (0)
//   impostor-dist <n>  draw figures past n units from the camera as sprites; 0 is off (0)
//   impostor-refresh <n>  redraw a sprite every n frames (4)
#pragma once

#include "btmod/game.h"

namespace btmod::stability
{
// device_vtable: the IDirect3DDevice9 vtable. May be null, which only disables
// perf. MinHook must be initialized.
bool Install(LogFunction log, void** device_vtable);

// Whether figure `index` advanced its skeleton this frame: 1 yes, 0 no, -1 unknown.
int FigureUpdateState(int index);

// The local player's figure index, 0 until it is known.
int PlayerFigure();

// True unless btmod-stability.txt turns d3d-thread off.
bool WantsD3dQueue();

// True when perf is on: the telemetry owns the Present hook.
bool OwnsPresent();

// False only when btmod-stability.txt turns geometry-fastpath off.
bool FastGeometryHook();
}  // namespace btmod::stability
