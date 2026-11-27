# Trees (btmod)

`btmod::trees` (`include/btmod/trees.h`, `src/btmod/trees_win.cpp`,
`src/btmod/trees_shader.h`) draws game1127's trees with btmod's own shaders:

- **Wind.** Trees lean downwind from their base (more with height) as gust
  fronts roll across the land (a wave along the wind, about 3000 units long,
  crossing at about 430 units a second), with a little sway of their own;
  branches bob and leaves flutter harder in the gusts. The strength follows the
  weather: `weather::WindNow()` gives the eased storm strength, wind direction,
  rain and snow, so trees bend much harder in a storm (about 5x the calm
  lean, capped at about a quarter of a tree's height; calm lean and branch bob
  cut by about a third on 2026-11-22, players found the sway too much). One function
  (`TreeWind`) moves every piece of a tree, so they stay together. The
  frequencies are fixed and only the amounts follow the storm: scaling time
  by the storm swept every phase whenever the storm eased, and the trees
  thrashed. All tree motion runs on one time scale (`c14.z`, 0.7 since
  2026-11-25, was 1: players found the trees moving too fast, most of all
  in blizzards), so the slow sway takes about 10 s per cycle, the storm's
  whip about 5.3 s, gust fronts about 6.9 s, branch bob about 6 s and leaf
  flutter about 2.5 s. Atlantis leaf cards use one rigid per-tree offset so
  their alpha-tested overlap cannot reorder as the wind moves. Atlantis leaves
  intentionally omit the per-branch bob component: the client submits separate
  card batches with different matrices, so that component can reorder
  overlapping cut-outs at a billboard angle and make individual leaf pieces
  pop. Bark and classic-tree parts still use the configured branch bob.
- **Grass.** The ground's grass batches (fixed-function, vertex colours, one
  uv, alpha tested and blended, an unrotated unscaled matrix, quads) sway
  from the blade tops (texture v near 0), with the same gust fronts, through
  the bark's fixed-function vertex stage (`GRASS`). The big tufts right at the
  camera are drawn another way and stay still. Off by default since 2026-11-22
  (players found moving grass distracting): setting `grass-sway` (0 = still); the old
  `grass` key, saved as 1 in every existing file, is ignored.
- **Leaves lit as a round crown.** The sunny side and the outside of the crown
  are brighter, the inside and the side away from the sun darker. Sunlight
  shines through the leaves with world-space, camera-independent lighting, so
  turning the view does not brighten or darken every crown at once. Each tree
  gets a slightly different shade of green.
  Atlantis leaf alpha stays a plain binary cut-out. Its alpha mip is chosen
  from camera distance rather than screen-space derivatives, while RGB keeps
  normal filtering. The wind offset also goes through the game's per-draw
  camera-facing WVP, so a far billboard cannot switch coordinate systems at a
  view angle and flash its leaf cards.
- **Weather.** Leaves and bark darken when wet (about 5 s to get wet, a minute
  to dry), wet leaves get a soft sheen; in snowfall snow settles on the tops of
  the crowns over about 30 s and melts over about 2 minutes.
- **Bark** looks exactly as the game draws it: `BARK_VS` is the game's
  fixed-function vertex stage (lighting, fog) plus the wind, in `vs_2_0`, and
  the game's own texture stages, blending and later passes stay.

It starts with the weather (`BtuiStartWeather`, always on) and has its own
on/off in `btmod-trees.txt`.

## How the draws are found

d3d_queue has a draw filter (`d3d_queue::SetDrawFilter`). It sees every game
draw on the device thread (the worker while recording), with the game's state
set, and can draw it itself and put the state back. Raw depth/plate copies use
the separate `SetRawDrawFilter` path so an Atlantis leaf copy can reuse the
same winded geometry without being mistaken for a second game draw.

game1127 draws two kinds of trees:

- **Atlantis (SpeedTree) trees**, the default in this client. The trunk and
  fronds are fixed-function draws; the leaves are a game `vs_1_1` billboard
  shader (FNV-1a of its bytecode `2c1040a04a9d4db5`):
  c0-c3 world·view·projection (= `GetTransform` world·view·proj), `c4[v5.z*64]`
  card corner offsets, `c76[v5.x*64]` cluster offset (xyz) and scale (w),
  c71 light direction (model space), c72 ambient, c73 light colour, c74 fog
  start/range. Positions are flipped `(x, -y, -z)` before the cluster offset.
  `LEAF_VS` repeats that maths in `vs_3_0` (btmod's constants in c200-c215)
  and adds the wind; `LEAF_PS` keeps the game's per-leaf light and shapes it.
  Leaves keep the plain alpha test: blended soft edges showed the sky through
  every leaf as a pale fringe.
- **Classic trees** (the "Use Atlantis Trees" option off, and some zones):
  fixed-function, flat arbitrary normals. Found by the stage-0 texture's
  fingerprint (`tree_textures.generated.h`, from lighting-next
  `tree_assets.py list`: FNV-1a over the first mip no wider than 8 texels).
  `TREE_VS`/`TREE_PS` are the classic tree material from the old lighting-next
  proxy (crown volume from the draw's bounds, relief, translucency, soft
  edges, edge-on card fade).

Fixed-function parts of an Atlantis tree whose textures are not in the table
(birch trunks) are found by the tree's world position, remembered from its leaf
draws for ten seconds, and drawn as bark. The cache is a 65,536-entry
allocation-free table so the expanded Very Far/Extreme Far vegetation pool
does not evict nearby trees. Only leaf draws register a position: a classic
tree's matrix can be shared with other things. Draws with the identity world
matrix (the game's CPU-skinned figures, whose cloak texture can share a
fingerprint) are never taken.

Lights: the game's D3D lights never pass through d3d_queue's SetLight hooks
and `GetLight` does not answer on this device, so the trunks' extra light is
not readable. Measured against the original at noon in Mag Mell, it is about
0.11 white on top of emissive + ambient; `BARK_VS` adds that, scaled by the
scene's ambient level (bark within 1-3 % of the original at noon, about 90 %
at dusk). d3d_queue still tracks any lights that do pass
(`d3d_queue::DeviceLights`).

Compile at the default optimisation level: level 3 took about 7 s per tree
shader on the device thread, the game stopped sending positions and the server
called the player link dead. Now all shaders build in about 0.6-1 s.

game1127 keeps a user clip plane enabled for world draws. A vertex shader's
clip planes are in clip space, so each enabled world-space plane is moved
through inverse(view·projection) for the draw and put back after.

## Settings and commands

`btmod-trees.txt` beside game1127.dll: `enabled`, `wind`, `branches`,
`flutter`, `storm` (how much a storm adds), `translucency`, `shading`
(0 = the game's own leaf light), `variety`, `soft-edges` (classic trees' blended
leaf edges, off by default since 2026-11-22: they outlined leaves and trunks with pale or
dark lines; the old `smooth` key, saved as on in every existing file, is ignored), `snow`
(snow on the crowns).

`/treefx` shows the settings and counters (trees drawn, parts matched by
position, Atlantis leaf draws, draws left alone and why). `/treefx on|off`,
`/treefx <key> <value>` (saved), `/treefx try <key> <value>` (not saved),
`/treefx try debug 1|2|3|4` (normals, shade, per-tree colour, lighting).
`/treefx reload` recompiles from `btmod-trees.hlsl` in the game folder when
that file exists (for tuning), else the built-in source. `/treefx probe` logs
the next alpha-tested world draws (texture fingerprint, FVF, states) to
`btui-stats-panel.log` and dumps unknown game vertex shaders as
`btmod-trees-vs-<hash>.bin` (+ `.txt` with constants and declaration).

## Measured (2026-11-20, kiki env `tree-fx`, 3440x1440)

- Mag Mell: all trees and their leaves taken, nothing skipped; no flicker
  (14 frames against their median: under 0.9 % of pixels differ, all motion).
- Cost: before caching texture lookups, 190 → 158 fps in one A/B run. With
  the cache, on/off was within the noise of other test clients sharing the GPU.
- Round 2: storm motion about 10 % of pixels per frame against about 4 %
  calm; snow on the crowns in a `/weather blizzard now`; flicker under 0.35 %;
  fps on/off within a few percent (noisy, other clients on the GPU).
- Round 3 (2026-11-21, master merged): grass batches taken in Mag Mell
  (about 6000 draws in a minute); grass within a few percent of the original
  brightness. Cost with grass: about 0.6 ms a frame calm (p50 6.0 → 6.6 ms,
  ~150 → ~140 fps); in a storm on/off were within the noise. Storm motion
  under 1 % of pixels per frame step (smooth) where the time-scaled version
  jumped to 15-30 %.
- Not checked: device Reset, the real launcher build, classic trees in game
  (this client draws Atlantis trees), the water's reflection pass.
