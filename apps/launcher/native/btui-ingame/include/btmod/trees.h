// btmod trees: the classic (non-Atlantis) trees drawn with a modern material.
//
// game1127 draws its classic tree NIFs through the fixed-function pipeline
// with flat, arbitrary normals, an alpha test and no motion. Each game draw
// whose stage-0 texture is a classic tree texture (fingerprints in
// tree_textures.generated.h) is drawn by d3d_queue's draw filter with btmod's
// own shaders instead:
// - wind: the whole tree bends from its base, branches bob, leaves flutter,
//   each tree on its own phase; stronger in a storm (weather::WindNow);
// - leaves lit as a round crown (soft wrapped sun, sky and ground light,
//   shade inside and under the crown), sunlight shining through them when
//   backlit, relief from the leaf artwork, a little colour variety per tree;
// - soft anti-aliased leaf edges, canopies kept full in the distance, cards
//   faded when seen edge-on.
// Anything drawn differently (reflections, other setups) keeps the original.
// Settings live in btmod-trees.txt beside game1127.dll; /treefx in chat shows
// and changes them. See docs/runtime-trees.md.
#pragma once

#include "btmod/game.h"

namespace btmod::trees
{
// Installs the draw filter and claims /treefx. Needs d3d_queue.
bool Install(LogFunction log);
}  // namespace btmod::trees
