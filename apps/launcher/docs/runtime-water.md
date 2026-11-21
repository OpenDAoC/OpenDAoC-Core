# Water effects (btmod water)

Lakes and rivers that meet the land: banks, trees, piers and people mirrored in the water, a soft shoreline instead of the hard line where DAoC's water
sheet cuts the ground, clear shallows where the bed shows through (wavering with the ripples) and takes on the water's colour
as it deepens (clearer looking down than at a grazing angle), deep channels darker than the shallows, broken foam along the shore, faint
caustics on shallow beds in daylight, the sun glittering on the ripples, and rain rings on the
surface while it rains. All of it stays subtle and lit like the world (dim foam at
night, no caustics after dark). It is part of the weather feature (same launcher setting, **Storm
effects**) and needs its readable depth, so it is off when weather drawing is off.
`btmod-water.txt` beside game1127.dll holds the settings; `/waterfx` in chat shows and changes them:

```
/waterfx [on|off|status]
/waterfx <edge|reflections|clarity|foam|caustics|glints|ripples> <0..2>
/waterfx debug <0..6>   (1 log, 2 depth under the water, 3 edge/foam/rings, 4 shore/contact/slope, 5 caustics, 6 reflection rays)
/waterfx probe [frames] (logs every draw of the next frames: state, textures, shaders)
/waterfx reload         (compiles btmod-water.hlsl / btmod-water-reflect.hlsl beside game1127.dll in place of the built-in pixel shaders)
```

Code: `native/btui-ingame/include/btmod/water.h`, `src/btmod/water_win.cpp`; the draw hooks are in
`d3d_queue` (water tags), installed by `BtuiStartWeather` in `btui_stats_panel.dll`.

## How the game draws water

With "Shrouded Isles Water" (what the live clients use) each zone's water is one indexed draw with a
vertex shader whose fingerprint is `d42b27c1bddf3984` (vs_1_1; the FNV-1a fingerprint over its
instruction words that the earlier lighting proxy used), alpha blended (SRCALPHA/INVSRCALPHA), depth
tested, **no depth write**, after the opaque world, the figures and most foliage. The shader puts
every vertex at the water height `c21.z` plus two waves (`c17`, `c19`, `c20`, `c28`, amplitude in
texcoord1.x) and transforms with `c2..c5` (clip = M p, rows); `c6` is the camera. The water's own
space is not the world view's: positions must come from inverting `c2..c5`, not from the view
matrix. The world's up is -z there too (camera above the water: `c6.z < c21.z`).

Reflective and Classic water are fixed-function draws and are not handled (the old lighting proxy
notes have their state signatures).

## How it draws

d3d_queue fingerprints each vertex shader the first time the game binds it. On the back buffer a
draw with the water shader and no depth write is a water draw: before the frame's first one it
records `SetClipPlane(kWaterTagBase | 0xFF)` and right after each one `kWaterTagBase | slot`. These
tags are never held (unlike the weather's), so the handler runs on the worker exactly between the
game's draws:

- **begin**: the back buffer is copied (StretchRect) and the readable INTZ depth is drawn into an
  R32F copy with the depth unbound. Both hold the world under the water.
- **after each water draw**, first the reflections: the same geometry with a pixel shader that
  mirrors the view ray about the (rippled) surface and marches it through the copied depth (18
  steps growing with distance up to 6500 units, then 4 halvings). Where it goes into the scene
  above the water, the copied colour there is blended in, by Fresnel (0.32 + 0.68 Schlick), fading
  toward the screen's edges, with the ray's length and past 5000 units from the camera. Where it
  finds nothing (the sky, off screen, only behind something nearer) the game's own reflection
  stays. The view ray comes from unprojecting the pixel with the inverse of `c2..c5`: rays built
  from `c6` as the camera missed everything.
- **then the main pass**: the same geometry again (its stream, indices and the game's constants
  still bound) with a vs_2_0 that redoes the game's wave motion exactly and a ps_2_b that blends
  premultiplied (ONE, INVSRCALPHA) over the game's water. A D3DSBT_ALL state block is captured and
  applied around it. It runs before the depth-only copy the weather's blend-depth makes of the
  water, so the depth test still sees the ground.

The pixel shader turns the copied depth back into the bed position (inverse of `c2..c5`), so the
water depth along the vertical is exact. Two neighbours give the bed's slope. Eight taps about a
foam's width away look for ground standing above the surface: river bed meshes rise to the surface
in mid stream without breaking it (hidden by the game's water) and must not get a shoreline. Taps
that find low ground just above the water (a bank's lip, a rock, a swimmer, but not a bridge or a
hillside) add a little "contact" foam where the bed drops off steeply. Detail fades out from 2600
to 4200 units. The camera under the surface leaves the game's underwater look alone.

Figures are marked in the stencil (`kFigureStencil`) whenever water was drawn in the last frames
(d3d_queue), and the pass skips them, so a swimmer's legs keep the game's water. Water pixels get the
bit too, so the weather's wet sheen and settled snow stay off lakes. The weather pass clears the
stencil at the world's end.

## Limits and costs

- The weather pass owns the readable depth, and only runs while there is weather to draw. While
  water was drawn in the last 30 frames it also runs with nothing to draw (`water::WantsDepth`),
  only keeping the depth in place and clearing the stencil; before that, clear skies with mist set
  to 0 (or no sky) silently turned the water effects off.

- The water shaders are vs_3_0/ps_3_0 (the pass draws with its own vertex shader, so it can; ps_2_b
  ran out of constant registers once its own literals were counted). Check edits offline with
  `D3DCompile` at those profiles before building; the pixel shader is near 480 instruction slots.
- Far water returns at once (a dynamic branch past the fade distance), as do glints with no sun and
  rain rings with no rain; mipmapped noise is read with gradients taken before the branches.
- Cost, 3440x1440, swimming in the Cotswold river (debug 1 logs GPU timestamps): 0.17 to 0.6 ms a
  frame from the copies to the last water pass, the game's own water draw included, depending on
  the GPU's clock state between runs; refraction and depth darkening add about 0.06 ms of it. Away
  from water it costs nothing (no water draw, no copies).
- Reflections cost about 0.2 ms more at 3440x1440 with a lake filling the view. They can only
  show what is on screen: a tree whose top is above the screen's edge mirrors without it (faded
  toward the edge).
- Submerged walls (bridge piers, sheer banks) are mostly kept hidden: seen unrefracted through the
  clear shallows they read as pale panels.
- Needs INTZ and no multisampling (as the fog).

## Testing

kiki env `water-fx`, seed `water-fx` (starts swimming in the river by Cotswold; buttons for Lough
Derg, Avalon Marsh, Llyn Barfog, rain, turning and stepping). The game clock float at 0x999494
(seconds) can be written to see midday or night. In Avalon Marsh, a little east of the bridge,
facing the pool: a gentle beach shows the soft edge best.
