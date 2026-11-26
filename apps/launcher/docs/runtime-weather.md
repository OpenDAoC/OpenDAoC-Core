# Weather effects (btmod weather)

Bigger weather in the server's own storms, inspired by WoW Forever's weather and fog update:
heavy rain, snow and blizzards, storm haze that cuts visibility, lightning with thunder, and a
volumetric-style fog with sun shafts. Always on (the launcher's
**Storm effects** on/off was removed 2026-11-25; old saved values are ignored). It draws through btmod's D3D worker (`d3d_queue`), which the DLL's
shared startup installs for the Stats panel or for weather, so it works with **Resizable inventory
window** off too (until 2026-11-22 it needed that panel: players who turned it off lost weather, trees
and water with no hint). Without the panel, `d3d_queue::HookDeviceWithoutPanel` puts pass-through
hooks on SetSamplerState / SetTexture / SetPixelShader, the three methods the panel hooks and the
queue records through.
`BT_LAUNCHER_DISABLE_WEATHER=1` turns it off.

Code: `native/btui-ingame/include/btmod/weather.h`, `src/btmod/weather_win.cpp`,
`src/btmod/weather_audio_win.cpp`; export `BtuiStartWeather` in `btui_stats_panel.dll`.

`/weatherfx` is for GM accounts only. The launcher calls the extra export `BtuiAllowWeatherCommands`
when the account that logged in has privilege level 2 or more (`weatherCommandsAllowed` on
`run_command`; `BT_LAUNCHER_WEATHER_COMMANDS=1` for the Linux helper). Without it the client does
not answer the command: the line goes to the server, which says there is no such command. Players
set their weather with the launcher toggle.

## Where the numbers come from

The server's 0x92 Weather packet (x, width, fog ramp, speed, intensity) is handled at 0x412b3f and
stored in both sky objects (`[0x1495954]`, `[0x1495958]`) at +0x2c: on +0x2c, front +0x30,
width +0x34, speed +0x38, intensity +0x3c, ramp +0x40. Each frame the client computes, at the
player (0x58e6xx, 0x598252, 0x5982e1): storm +0x1a2c, fog +0x1a34, rain +0x1a38, snow +0x1a3c.
Climate +0x48 picks rain or snow: 41..60 rain, 31..40 a mix, 30 or less snow, 70+ none. Weather is
off while `[0x1495950]` is null or mode `[0x1495824]` is 3 or 4. Fog colour is the first three
floats of the lighting block 0xf50b58. All of this was read live in a storm (rain 1.2 at intensity
120, climate 40 at Cotswold and Mularn).

## How it draws

The native UI draw 0x4cf18f calls the UI scene begin 0x575ff7 at 0x4cf19a. That call is
redirected: the world is finished, its depth buffer still bound. On the game thread the feature
eases the storm amounts, schedules lightning and thunder, snapshots the world's view and
projection (d3d_queue tracks them in its SetTransform hook) and records
`SetClipPlane(d3d_queue::kTagBase | slot)`. d3d_queue runs the tag handler where the call lands in
the stream, on its worker, so all drawing uses the real device between the world and the UI. A
D3DSBT_ALL state block is captured and applied around it.

Fog uses the world's real depth. The game's depth surface is swapped for an INTZ depth texture
(d3d_queue::RedirectDepth: every SetDepthStencilSurface of the game's surface binds the readable
one), so one ps_2_b pass turns each pixel back into a world position and applies exponential height
fog: an even haze (mist, the storm's rain or snow) plus banks lying in low ground (dawn fog, the
server's fog band), integrated exactly along the ray, broken up by world-anchored drifting noise and
brighter toward the sun. Fog starts ~380 units out, so your own character stays clear. Its colour
starts from the game's FOGCOLOR, which the game keeps matched to the sky. Blended draws that write no
depth (terrain where two zones meet, among others) are recorded a second time into depth only (no
colour, alpha tested at 0x10), with the five render states that changes saved and restored exactly by a
state block on the device thread (kSaveStatesTag / kRestoreStatesTag). The world fades fully into
the fog over the last seventh of the draw distance, so the storm's short draw distance shows no edge.
Needs INTZ and a back buffer without multisampling; otherwise fog is off.

Dead ends, kept here so nobody retries them: camera-facing sheets band where they cut the terrain;
forcing the game's table fog (it runs vertex fog) burns multi-pass terrain white; treating
"shaderless rigid parts" as name plates also caught terrain and alpha-tested it away; restoring
render states to guessed defaults breaks states the game set once before the hooks.

The weather pass's tag is held until the interface really starts drawing (the first draw with no depth
test under the interface's camera, a view near the origin; or Present), with any clip-plane calls after it (BTUI's draw tag) held in order behind it: the
game still draws some world after the UI scene begins (lit ground under items, glow sprites), and that
showed as unsnowed, unfogged squares.

Passes, in order: storm gloom (multiply), wet ground and settled snow, fog, sun shafts (three half-size passes: a mask of
open-sky pixels glowing by closeness to the sun, so buildings, hills and trees cut it; a long radial
blur toward the sun, dithered per pixel against banding; a short second blur; added warm, strongest
with a low sun and in fog, and fading out over what is already near white (frame + rays - 0.6 x rays x frame,
`kShaftKnee`; the blizzard haze does the same in `ground.hlsl`), so the sky round the sun keeps its shading; still drawn with the sun up to about a screen off the edge, fading), lightning bolt, rain streaks (camera-wrapped box, wind
slant, ~1.6 px wide), snow flakes, flash. The sun is the game's NiDirectionalLight at 0x20892c8
(world direction +0x110, colour +0xf4). Some world frames have no interface pass; those draw at
Present instead, or the effects blink, but only when the world was drawn that frame (the game also
re-presents frames without redrawing them). Every state btmod changes is tagged thread-locally
(d3d_queue::SetExternalDraw) so it is never mistaken for the game's. The world camera is captured only while the back buffer is
the render target (shadow and portrait passes have world cameras too).

Climate comes from zones.dat `temperature=` per zone (default 40 = rain; 30 or less = snow; e.g.
Raumarik 33, Uppland 30, Kaldrheim 15). Snow needs a cold zone.

Sound: one 22 kHz waveOut stream, synthesised rain, wind and thunder (crack when close, delay
grows with distance). The device is opened only once there is weather. The weather pass runs only
in the world, so once 30 frames are presented without the world's interface (character select, the
login screen, a long load) the whole mix fades out in about half a second and the storm is
forgotten; back in the world it eases in again at whatever the sky has then (log lines
`out of the world: weather sound faded out` / `back in the world: ...`; with `debug` on, the sound
level is still logged every 5 s while out of the world). The separate weather stream follows the
game process's foreground/activation state, so it is muted with the native game audio when the
game loses focus or is minimized; the native `GameSound +0x10` multiplier is retained as a fallback
if Windows cannot report a foreground window.

Four sounds are mixed internally with a fixed balance: rain outdoors, rain on a roof, wind, and
thunder. Their master level comes from the game's **Ambient Sounds** option. The weather is silent
when that category is Off, when the game's sound system is off (`sound=0` in user.dat), or when
there is no sound driver. The setting is read every frame from the game's sound manager
(`GameSound` 0x2312948: focus multiplier +0x10, ambient-sounds flag +0x4 and volume +0x2c), and the log says
`game sound level n (Ambient Sounds)` when the level changes. The launcher has no weather sound
controls and does not write sound volume keys into `btmod-weather.txt`.

## Wet ground

Rain wets the ground over ~25 s and it dries over ~2 minutes after (eased on the game thread from
the rain amount, so it lingers once a storm passes). One full-screen pass before the fog: normals
from the depth buffer (each pixel's world position against its neighbours, taking the side that
crosses no edge), so only surfaces facing up (terrain, roads, roofs, crate tops) take it. They darken
evenly and pick up a sky sheen at low angles, and the sun glints off it once the rain stops. (Noise
puddles were tried and looked like ugly patches; left out.) Blend
ONE / SRCALPHA: one multiply and one add. No measurable cost.

## Settled snow

In the same pass: snow settles over ~45 s of snowfall and melts over ~4 minutes after. It is thick:
anything facing even somewhat up (smoothstep 0.1..0.4 of the normal against world up) is buried at
90%, so the game's big terrain triangles all saturate to the same white instead of showing as facets;
only steep faces show through. 10% of the frame's own shading stays (building and tree shadows), with
soft drifts, a fine grain and sparkles close by, lit like the sky. Leaves on trees that face up take it.
`/weatherfx cover <0..1>`. No measurable cost.

Snow's own surface direction comes from a wide baseline (8 px each way) on steep or sloped faces,
so flat-shaded low-poly models (the bindstone, rocks) take one smooth snow shape instead of a
different amount per triangle; ground already facing up keeps its per-pixel normal (near characters
the wide taps land on them), and outlines (taps on other objects) keep theirs. The wide direction is used only
where all four taps lie within ~30 degrees of the pixel's own plane: a tap on a post or beam in front
of a wall tilted it toward the eye, and a strip of wall beside every post took snow that changed shape
every frame as the taps crossed the post's edge (Cotswold timber houses "flashing" while walking).
Name plates are drawn exactly as with weather off. They go to their own pair of layers (the effect
layers' method, below: colour C and transmittance T, `d3d_queue::SetPlateLayers`) instead of the back
buffer. At the start of the pass the back buffer, which then holds the scene the plates were drawn
over and no weather yet, is copied (`CopyPlateClear`). After everything else the pass draws, falling
rain and snow and lightning flash included, `DrawPlates` lays them over it with `plate_over.hlsl`:
C + T x a background that is the clear scene in proportion to the plate's own coverage (1 - T) and
the weathered scene for the rest. Solid letters and their outline come out as with weather off; the
soft edge fades into the weather around the plate. (Switching to the clear scene wherever a plate
touched at all, as #1385 did, left dark, blocky rims round every letter at night in snow: the clear
scene there is much darker than the haze around it. Player report 2026-11-24.) Opaque
(alpha-tested) plate draws give T = 0; a plate that writes depth draws its T copy LESSEQUAL with no
depth write. Plates are routed whenever the pass draws at all (`figures` setting).
Checked 2026-11-23 in a 6-minute blizzard at Cotswold and Raumarik against `/weatherfx off` with the
server weather clear: plate pixels within 0-2 of 255 (letters exactly equal); the stencil-mask way
before it left snowflakes over names and white fringes on snow. `debug on` logs how many plate draws
went to the layers and how many came after the pass (should be 0). Plate blends outside C + scene x T
keep the old stencil mark (bit 0x40). A plate is a shaderless rigid part under any figure (creatures drawn through the rigid
path, invisible-model NPCs like the Darkness Falls portal) whose world x view transform keeps every
axis within ~4 degrees of a view axis (a billboard), and whose vertices carry no normal (plates are
pre-lit text quads, FVF XYZ|DIFFUSE|TEX1); a book NPC's glow on the ground fails the billboard test.
The old way (plate depth plus the figure bit, only under
figures seen with a skinned body in the last 2 frames) frosted creature and portal names into white
boxes and grain, greyed every name by its distance, and let a plate drawn after a nearer one lose its
letters where the two overlapped (2026-11-20 player report). Glows drawn with
DESTBLEND DESTALPHA (a town guide's floating book marker, 128x128 on 2 triangles; plate glows) or
ONE get no depth at all: the marker had cleared a green square of snow behind it.

Spell effects (blended world draws with the game's own fog off and no depth write: auras, buff
swirls, glows) get no depth either, and no stencil mark. Magic Shield's swirl is a lit mesh
(FVF with normals, 512 triangles) hung under the caster like a plate, so it was marked as one: the
weather then skipped its whole alpha-tested footprint, a hard-edged slab of unfogged, unsnowed
water or ground round the caster (2026-11-23 player report). Given depth instead, at any alpha
cut-off, it cut the same hard edge into the haze; thinning the weather by the effect's coverage
still mixed the effect with the snow and haze. So effects are laid over the finished weather, exactly
as the game draws them (`d3d_queue::SetEffectMarks` / `SetEffectLayers`). Every blend an effect uses
is out = C + scene x T per channel (source factors, constants, the destination colour as source
factor, destination alpha, which reads 1 on the game's X8R8G8B8 back buffer), and a run of them
composes into one such pair. While the weather draws, each effect goes to two back-buffer-size layers
instead of the back buffer, with the world's depth: the colour layer (cleared black, alpha 1) takes
the draw with the game's blend and gathers C; the transmittance layer (cleared white) takes it again
with the source factor zero (kept when it is the destination colour) and gathers T. After the fog,
snow and shafts, the weather draws scene x T, then + C, under the falling rain and snow. Effects are
unfogged, as the game draws them. Blends outside that set (INVDESTCOLOR, a destination-colour
destination factor) stay in place, under the weather. If the layers can't be used (size, multisampling)
the effect draws in place. After each effect's two draws the recorded stream sets the game's own
values of the six states they change back (EndEffectCopy); no device state block. (A state block made
before a device Reset went stale after it: Capture failed, no draw reached the layers, and the copy's
colour writes stayed off, so after a relog or zone change the world went black or dark.)
`/weatherfx effects off` turns it off. No measurable cost (one extra draw
per effect draw, two clears and two full-screen passes only on frames with effects; ~250-268 fps
either way in a blizzard at 3440x1440). The wide normals are not used where
a tap lands on a figure (the wall behind a character took a snow halo in its shape).
Figures (players, NPCs) get no settled snow (every attempt showed their low-poly facets).
Steep faces (walls, trunks, outward leaves) get soft patches of snow from world noise laid on the
wall (along its main horizontal axis and up it; a sheared mapping stretched patches into diagonal
streaks, and a per-pixel wall direction turned into speckle). To tell them
apart: their pixels are marked in the depth buffer's stencil (bit 0x80) while the game's
skinned draw (0x664440) runs, and while its rigid draw (0x6641e0) draws a part of a figure (shields,
weapons: FigureOfGeometry); the stencil states are saved and restored exactly by a state block
(kSaveStencilTag / kRestoreStencilTag). Before the ground pass the marks become a full-size mask
texture and the stencil is cleared. Without that, cloaks and armour showed their polygons in white.

ps_2_b allows constant registers up to c31, literals included: the ground shader reuses its numbers
(a new literal pushed it to c32 once and the shader silently failed to compile). Check the shaders
offline with d3dcompiler_47 (`D3DCompile(..., "ps_2_b")`) after editing them.

Light and shadow (removed: dark characters near the camera shaded the snow around them into a halo;
`snow-shade` now only skips the downsizes): the frame before the snow is shrunk to 1/4, 1/16 and 1/64 size (StretchRect,
linear), and snow is white where the 1/16 copy is as bright as the 1/64 one around it and blue-grey
where it is darker (building and tree shadows; the brightest of five taps 48 px apart, so a
dark narrow character doesn't shade the snow around it into a halo), with faces toward the sun a little brighter. The
rain and snow ground shaders are one source compiled twice (SNOW 0/1), since ps_2_b has too few
constant registers for both.

World up is -z, fixed (not guessed from the camera's up: looking steeply down along x or y picked a
horizontal axis). Every world draw that writes no depth gets the depth-only redraw, not only blended
ones: opaque hill and terrain pieces around towns write none, and settled snow left whole hills bare
in some headings. The redraw zeroes DEPTHBIAS / SLOPESCALEDEPTHBIAS (saved and restored with the
other states). `/weatherfx debug-normals 1` shows the normals the ground pass sees (6: roof-map coverage).

Falling snow: a 128 px atlas of four 64 px flake shapes (overlapping discs, crisp anti-aliased edge,
no glow; mipmapped), each flake its own shape and a slow tumble, ~3..11 px across at 1080p whatever
the distance, near white. (The first flake was a 32 px round blob with a soft halo: near flakes read as
blurry orbs.) Each flake its own brightness, stretched along its path in strong wind (up to 2.5x). 9000 flakes. The cost was all CPU on the D3D worker,
building the quads (4.3 ms a frame, ~480 ns a flake: three fmod, the stretch axis normalised per
flake); the stretch axis is shared by every flake (wind and fall scale together with speed), so it is
worked out once a frame, Around() wraps with floor, and vertices are written in place: 0.8 ms. A
blizzard now runs at about the frame rate of no weather. The debug log has "snow draw" timings.
That turned out to be ~1 ms in a peak blizzard (and rain, 12000 drops, ~2 ms), on the render thread
with the GPU idle meanwhile; since 2026-11-22 rain and snow move on the GPU (see Cost below).

Sheltered ground: a roof map built from the client's own line of sight (game thread). A 32x32 grid of
60-unit cells around the player (+-960 units); per cell one vertical ray down the whole column, then
an 8-step binary search for the height of the first thing it meets: the ground in the open, a roof,
an eave or a lintel over a floor. Uploaded as an R32F texture (linear), the snow shader leaves a point
bare where the map's height is 150+ units above it (soft over 40), and only where there is open air
under that cover: after the first hit a second probe starts 60 units below it, and unless 150+ units
are clear before the next surface, that surface counts as the ground. (House collision blocks are
solid and often bigger than the house; without this they cleared a wide strip in front of Master
Sorac's house in Cotswold.) The bare edge can reach one 60-unit cell past a real overhang, softly.
So the floor of an open building,
a porch step under its roof and the strip under an eave stay bare, ending in a clean line under the
roof's edge. Each ray scans the scene (~30 us), so the map is built 2 cells a frame and only when the
player has moved 3+ cells from the last map's centre (or it is 30 s old): no measurable cost standing
still. `/weatherfx shelter off` turns it off; `/weatherfx debug-normals 6` paints covered ground red.
A first try in screen space (looking up the screen for an overhang) left stepped halos around
buildings and was dropped.

Checked 2026-11-19: 13 fresh sessions in a row snowed all four headings of Cotswold square alike; no
flicker; settled snow has no measurable cost.

## Under a roof

Every 0.25 s the feature asks the client's own line of sight (0x465b4b, the function behind the
server's 0xD0 CheckLOS; it returns a bool in AL, so mask the result) from the camera: straight up
1800 units, and if that is blocked, 45 degrees out to four sides. Indoors only when all five are
blocked (a tree or an eave blocks the straight-up ray alone), twice in a row (a camera brushing a
wall sees every ray blocked for a moment). Under a roof (eased over 0.3 s): no
rain or snow drops and no wet floor within 550 units (the room; walls hide the rest, so rain still
shows through a door), and the sound changes: the open-air hiss fades to a deep drumming on the roof
with soft thuds, and wind and thunder are low-passed and quieter (measured: above 2 kHz 43% of the
energy outdoors, 9% indoors).

Rain streaks are soft (bright down the middle, clear at the edges and tail), each drop with its own
brightness; splashes are drawn in the wet-ground pass: per 28-unit world cell a dot then a spreading
ring, two offset layers, only on surfaces facing up and within ~1100 units.

`/weatherfx record [name]` saves the next 8 s of the weather sound to `<name>.wav` beside the game.

## No weather in dungeons

A dungeon has no weather of any kind: no rain, snow, storm haze, mist, fog banks, sun shafts,
wet or snowy ground and trees, lightning or weather sound, and `/weatherfx preview` shows only
outside. The test is the client's own world type: SkyMode [0x1495824] is 3 when the dungeon world
loader (0x469c0c, world type [0xabbe10] = 2) built the zone, 4 for the tiled one (0x46ad55); the
game draws no weather in either. Every dungeon has it whatever the server thinks of its region
(checked 2026-11-26: Tomb of Mithra, Keltoi Fogou, Coruscating Mine, Darkness Falls, Nisse's Lair,
Spindelhalla, Tur Suil, Catacombs of Cardova, Hall of the Corrupt: all 3). On the way in everything
is zeroed at once (the load screen hid the way in); outside it comes back as anywhere (~10 s for
the storm, settled snow over 45 s). Logs: "in a dungeon: no weather ..." / "out of the dungeon".
`debug on` lines show "(dungeon)" and the mixer's rain and wind levels (before the volume and the
focus gate, so a background test client still shows the sound stopping).

Before 2026-11-26 the always-on mist (0.12), sun shafts, the preview and slowly melting snow and
wet ground carried on in dungeons, and the server sent nothing on entering one (dungeon regions are
never registered with WeatherManager), so the client kept the last region's fog bank, lightning
seed and snow bit. Now entering a region without weather sends clear weather.

## Server-driven: everyone gets the same weather

The server decides it all; clients only draw it. The Weather packet's spare last short (stock
client ignores it; byteswap 0x428a4d leaves it in network order) carries Blackthorn's effects:
byte 14 the region's fog bank level (0..255), byte 15 the storm's lightning seed in the low 7 bits
(1..127, 0 = none) and 0x80 for snow. The client reads it in a hook on the 0x92 handler 0x412b3f
(payload in ESI).

- Storms: WeatherManager as before (position, width, speed, intensity per region).
- Lightning: RegionWeather.Lightning, rolled when a storm is made (intensity 70+, 75% of the time).
  Strikes come from the seed and the game clock (synced from the server; two clients measured
  0.1 real s apart): one chance per 24 game seconds, hash of (seed, slot); the hash also gives the
  compass direction, distance and bolt shape. Two clients logged the same 7 strikes.
- Fog banks: RegionWeather.Fog, set by WeatherManager's dawn fog (rolled per region each night,
  40%, thickest before sunrise, gone by mid-morning, checked every 20 s) or a GM.
- GM: `/weather fog <0-255>`, `/weather lightning <on|off>`.
- Rain or snow comes from zones.dat in everyone's client, except in a blizzard.
- Blizzards: each region in `blizzard_regions` (default 239, 240, 241: each realm's lands) gets one
  every `blizzard_interval_min`..`max` minutes (180..240), worked out from UTC alone
  (BlizzardSchedule: realms a third of a period apart, each start jittered by a quarter of the
  spread either way, so restarts and every server agree). 10 min warning in chat, then
  `blizzard_duration` (45 min): build-up 40 -> 90 intensity in steps of 10, peak 100, taper
  90 -> 30. (The game's storm, rain/snow and fog amounts are intensity / 100; its draw distance in
  a storm: clear 16000, 60: 8900, 80: 6500, 100: 4000, 120: 1700 units, measured 2026-11-20. Past
  100 the fog closes in on everything, so blizzards and random storms stop at 100.) One storm over the whole region (east edge + 20000, width region + 40000, speed 1),
  no lightning, snow bit set. Random storms stay away from an hour before until the end.
  `blizzard_region_rarity` (default `241:2`) keeps only every Nth slot of a region: Hibernia gets
  a blizzard half as often (6..8 h apart); the slot index decides, so it stays restart-proof.
  The frontier shares the realm's region and gets the blizzard too (until 2026-11-21 it stayed
  clear). No blizzard in the zones of `blizzard_clear_zones` (default 104, Muspelheim: snow lay
  on its lava) (WeatherManager.StaysClear): players there are sent
  clear weather with the snow bit set and no storm, which tells the client to melt settled snow in
  about 3 s (it otherwise melts over 4 minutes). Crossing the border re-sends at once
  (GamePlayer.OnZoneChanged); the 10 s tick catches anything else. Blizzard messages go only to
  players outside those zones. The client sets the sky objects' climate (+0x48) to 20 while
  the snow bit is on and puts the zone's own back after, so the game itself snows (flakes, settled
  snow, haze) in rain zones. Clients without the launcher see the zone's own storm (rain).
  The game's own falling snow (round soft particles that read as blurry orbs next to btmod's
  flakes) is hidden while btmod's passes draw and `snow` > 0: the weather update's call to the
  game's snowfall setter (0x58f1a7 -> 0x598126, amount pushed as a float, EAX = the sky's snow
  system at +0x28, ret 4; amount 0 clears and hides its particles) goes through a stub that
  passes 0. The stored amount (+0x1a3c, which btmod reads) is untouched. The game only calls
  the setter while the weather changes, so when hiding starts btmod calls it once itself with 0
  for both sky objects (a player logging in mid-blizzard). A client whose D3D worker never draws
  keeps the game's snow.
  Players: `/forecast`. GM: `/weather blizzard [now|skip]`.
- Per player, only as an accessibility choice: the launcher toggle (and `/weatherfx` strengths for GMs).

## Cost

Measured 2026-11-22 at 3440x1440 on an RTX 5070 (another client running beside it), Cotswold at
noon, `preview blizzard` / `preview storm` on top of a server blizzard, `debug on`
(GPU time per pass from D3D9 timestamp queries, the "debug gpu" line every 5 s; fps from
`perf on` in btmod-stability.txt):

- Rain and snow were the cost: building the quads on the CPU took the D3D worker ~1 ms a frame in a
  peak blizzard and ~2 ms in a thunderstorm, and the GPU waited for it (a GPU timestamp gap that is
  really CPU time). Now every flake and drop lives in a static vertex buffer and a vs_2_0 shader
  moves it: fall at its own speed for the shared fall time, wind at its own speed times the shared
  wind integral, the wobble as the integral of the old sin / cos, all relative to the eye (wrapped by
  the box in double on the CPU), so the motion and look are the CPU's. The integrals restart while
  nothing falls and after an hour. Peak blizzard 136..164 -> 194..221 fps, thunderstorm 136..156 ->
  182..238 fps (no weather: ~205). `gpu-particles off` brings back the CPU path (debug).
- The full-screen passes cost 0.37..0.45 ms together: wet ground / settled snow 0.23..0.30, fog
  0.08, figure mask 0.03, gloom 0.03 (sun shafts ~0.25 when the sun is on screen, measured
  earlier). The settled-snow shader is 396 of ps_2_b's 512 instruction slots per pixel.
- `quality low` (launcher: Settings > Gameplay > Weather > Low-cost storm effects) for old GPUs:
  settled snow without the wide normals and the wall patches (241 slots), wet ground without
  splashes (153 instead of 266), fog without its noise (76 instead of 94), no sun shafts. Passes
  0.27..0.31 ms here, about a third less; the look on open ground is the same.
- The roof map traced all 2304 cells again each time the player moved 5 cells: 0.3..0.6 ms a frame
  on the game thread while walking in snow. A re-centre now keeps the cells the last map has (same
  heights, same rays) and traces only the new strips: 20..50 us a frame. The 30 s refresh and a
  climb of 400+ units still rebuild it all.
- A player's GPU use jumping in storms (27% -> 93% on an RTX 3080) did not show here: GPU use stayed
  near 40% in every case, while fps fell with the CPU-built rain and snow. With `fps-cap 1000`
  (effectively uncapped) a fast GPU draws as many frames as the CPU allows, so anything that
  changes the frame rate changes its use (a storm also shortens the game's draw distance). A default
  cap belongs to the stability layer, not to the weather.

## Settings

`btmod-weather.txt` beside game1127.dll (re-read every 2 s): `enabled`, `rain`, `snow`, `haze`,
`fog`, `mist` (always-on outdoor haze, default 0.12), `shafts`, `wet`, `cover`,
`lightning`, `debug` (pass counters and Ambient Sounds level in the log every 5 s),
`preview off|rain|storm|snow|blizzard|fog`, `quality high|low` (see Cost), `gpu-particles` (debug). In game: `/weatherfx` (status), `/weatherfx on|off`,
`/weatherfx <key> <value>`, `/weatherfx strike`, `/weatherfx cost` (GPU time per effect over 5 s, printed in chat: for players to report without digging in the log; `debug on` only writes to btui-stats-panel.log). `/weatherfx` is handled in the client: in the typed-line
hook and, for lines that reach the network another way, in a hook on SendTcp (0x42828e, opcode 0xAF).

## Testing

kiki seed `weather-fx` (env `btui-hide-ui`): GM Armsman at Cotswold with actions Thunderstorm here,
Light rain here, Stop weather, Go to West Downs / Snowdonia / Mularn / Cotswold, Turn 90 degrees,
Morning / Afternoon (`/time`, whole server), Weather info. `btmod-ui.cmd` with `chat /weatherfx ...`
drives the client side.

Checked in the real client (2026-11-18/19): rain, thunderstorm, snow (Raumarik), blizzard, fog bank;
depth fog with name plates and zone-border terrain intact; no flicker (0 odd frames in 120-150,
compared pixel by pixel); two clients drew identical server-driven strikes and fog. Not yet seen:
how the sound sounds (the mixer's output was measured: RMS ~0.08-0.10 in a storm or blizzard),
device Reset with the readable depth (a window resize does not reset this client; a fullscreen
switch would). Sun shafts were seen at sunrise, streaming past a roof edge and through a tree, and (2026-11-19,
the three-pass version) through a tree canopy with the sun above the screen: no flicker in 40 frames,
~0.25 ms a frame at 3440x1440 (306 vs 332 fps). Then softened (dimmer, tighter glow, shorter
rays) and moved to half size: same cost (310 vs 331 fps), no flicker.
In fog, distant fog (past ~900 units, by depth) lights the shaft mask too, so trees and hills
cut rays through a fog bank (god rays at dawn); the fog's own sun glow has a tight core and a soft
lobe, capped below white, so a thick bank near the sun keeps its shape.
Toned down (2026-11-23) after players called the glare insane. Measured in West Downs at 3440x1440, mean
luminance (0-255) in a box round the sun added by the shafts, and the share of that box clipped to white:
clear sky, sun ~20 degrees up: +21.8 (82% clipped) before, +12.8 (0%) after; clear midday looking up: +22.5
(100%) before, +8.0 (0%) after; full blizzard, sun ~20 degrees up: +34.2 (99% clipped, 14% of the frame)
before, +27.6 (49%, 4% of the frame) after (gain 0.4 -> 0.28, cap 0.5 -> 0.35). That was still too bright, so the gain was cut
another 30% the same day (0.196, cap 0.245), about half the first version: the light the rays add scales
with the gain (clear sky, sun ~20 degrees up: +12.8 -> +8.7, still 0% clipped). Over dark ground the rays
are now ~45% dimmer than the first version; over bright sky they lose more, through the fade above. The mist and fog glows were measured too and
are not the cause: with shafts off the box never clipped.
The sun behind hills (2026-11-26, a player at dawn in Connacht: "the sun kinda comes through the hills"):
the fog's and haze's sun glow (`fog.hlsl`, `ground.hlsl` Haze) was drawn toward the sun's direction over
every pixel, whatever stood in front of it, and the game reports a sun direction at night too. At
`/time 24 190` the sun is ~19 degrees under the horizon, yet the morning fog lit up in a bright patch on
the far bank right where the sun hides, as if the hills were not there; the shaft mask let fogged ground
stand in for sky the same way. Now `UpdateSunOpen` measures, before the fog, how much of the sun's disc
and a ring round it (17 depth taps out to 2.5 degrees, `sun_vis.hlsl`) is open sky, ignoring blockers
nearer than 450 units (your own character) and ground past 90% of the draw distance, into a 1x1 target
blended over last frame's (a quarter-second ease on screen; taps off the screen drift slowly to open). Red
scales the glow's tight core and the shaft mask's disc glow and fogged-ground "sky"; green the wide lobe
(35% of it stays beside a hill). Both go to 0 from 2 degrees above to 3 degrees under the horizon. At the
report spot the patch over the bank went from +51 to about -10 luminance against the bank beside it (the
same as with `/weatherfx off`); with the sun up and open the glow is unchanged.

Lightning bolts are drawn pulled in toward the eye (scaled to cover the same part of the screen),
because a storm cuts the draw distance to ~1700 units and strikes are up to 10000 away; widths are
in screen pixels. Fog banks lean toward a daylight-lit pale grey by sun height, so they stay pale at
noon however dark the game's fog colour runs after a storm.
