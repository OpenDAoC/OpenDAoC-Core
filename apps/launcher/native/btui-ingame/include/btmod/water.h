// btmod water: lakes and rivers that meet the land.
//
// DAoC's Shrouded Isles water is a flat sheet blended over the ground with a
// hard line where it cuts the shore. Right after each of the game's water draws
// this feature draws the same surface again (the game's own wave motion,
// reproduced from its vertex shader constants) and, from the depth of the
// ground under it, adds:
// - reflections of what stands above the water (banks, trees, piers);
// - a soft edge: the last few units of depth fade back to the ground itself;
// - foam along the shore, broken up and drifting;
// - faint caustics on shallow beds in daylight;
// - rain rings on the surface while it rains.
//
// It draws through btmod's D3D worker (d3d_queue's water tags) and needs the
// weather feature's readable depth. Settings live in btmod-water.txt beside
// game1127.dll; /waterfx in chat shows and changes them.
// See docs/runtime-water.md.
#pragma once

#include "btmod/game.h"

namespace btmod::water
{
// Claims /waterfx and the water draws. After weather::Install.
bool Install(LogFunction log);
// Before the device is reset (from the weather's reset handler).
void OnReset();
// Whether the water pass wants the world's readable depth this frame (it is
// on and water was drawn lately): the weather keeps its depth in place for it
// even with no weather to draw. Game thread.
bool WantsDepth();
}  // namespace btmod::water
