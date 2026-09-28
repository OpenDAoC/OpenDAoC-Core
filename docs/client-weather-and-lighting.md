# game1127.dll: weather, sky, lighting and fog

This chapter traces the installed 1.127 client from server time/weather packets
through sky selection, moving storm fronts, precipitation, lighting tables and
scene-light updates. It complements [zone construction](client-loading-architecture.md)
and [packet routing](client-runtime-and-networking.md).

**Build boundary:** all addresses below are preferred virtual addresses in
`C:\games\btnew\game1127.dll`, SHA-256
`3dd78dbb8be06b0bcbcd55f96bce4c28d3d852b618de2d5310d4c43587d79833`,
5,910,528 bytes, x86, image base `0x400000`. Earlier chapters also contain
evidence for a different build. Subtract `0x400000` to obtain an RVA.

Evidence labels used here are **client** (decoded instructions), **asset**
(installed DAT payloads extracted with tiny-mpk), **server** (this repository),
and **inference**. No client was executed, and no game/archive files were changed.
The [research bundle](research/client-weather-1127/README.md) preserves the
instructions, constants, packet-table lookup and all 25 installed sky DATs as
parsed key/value inventories. Gaps are listed explicitly at the end.

## 1. What controls the visible environment

Four inputs meet in the sky/environment update:

1. The server's time packet supplies a clock position and advancement rate.
2. Zone metadata selects a sky DAT, with a region/default fallback.
3. The weather packet supplies the position, width, speed, edge diffusion and
   intensity of a moving storm front. The client evaluates it locally.
4. Sky DAT tables supply clear/storm colors, lighting amounts, celestial assets,
   cloud settings, and rain/snow particle parameters.

```mermaid
flowchart TD
    Time[Time packet 0x7e] --> Clock[Client clock and day/night rate]
    Zone[Zone / region skydome selection] --> Slots[Two sky profile slots]
    DAT[sky.mpk DAT tables] --> Slots
    Weather[Weather packet 0x92] --> Front[Moving X-axis storm band]
    Position[Player/world X] --> Front
    Front --> Broad[Environment storm strength]
    Front --> Precip[Precipitation strength]
    Precip --> Split[Rain / snow split]
    Split --> Particles[Particle counts and geometry updates]
    Broad --> Mix[Clear / storm lighting and color mix]
    Slots --> Mix
    Clock --> Phase[Time-of-day interpolation]
    Mix --> Phase
    Phase --> Output[Ambient light, dynamic light, fog and sky colors]
    Slots --> Transition[Cross-zone profile transition]
    Transition --> Output
```

There are two different blends: clear versus stormy *within* a profile, and
old versus new sky profiles during a zone change. A weather packet does not
contain RGB lighting values or one particle position per drop.

## 2. Packet layouts and native handlers

The dispatcher reads selector bytes at `0x4115aa + opcode - 2`, then a target
from `0x4113ea + selector*4`. The current binary yields:

| Opcode | Selector | Case | Conversion | Handler |
|---|---:|---|---|---|
| `0x7e` time | 52 | `0x41074e` | `0x428a38` | `0x412acb` |
| `0x92` weather | 61 | `0x410761` | `0x428a4d` | `0x412b3f` |

These are confirmed table mappings, not names inferred solely from server enums.
Offsets below start at the payload; normal packet framing is separate. Multibyte
fields are written in network byte order and converted in place by the client.

| Time offset | Width | Server meaning | Native use |
|---|---:|---|---|
| `+0` | 4 | Current game time, milliseconds | Integer multiplied by `0.001`, stored at `0x999494` |
| `+4` | 4 | Day increment | Converted to float at `0x999498` |

`0x412acb` also checks a per-zone record field at `0xabc208 + index*0x4a8`.
When nonzero, that integer replaces the received clock value. It copies the
result to `0x999490` and calls `0x5888d4` to apply the environment immediately.
The exact metadata key that populates this override remains untraced.

| Weather offset | Width | Meaning |
|---|---:|---|
| `+0` | 4 | Front position X |
| `+4` | 4 | Band width |
| `+8` | 2 | Edge diffusion distance |
| `+0x0a` | 2 | Speed |
| `+0x0c` | 2 | Intensity |
| `+0x0e` | 2 | Reserved; server writes zero |

The native conversion routine processes the first five fields; this weather
handler does not consume the reserved word. Beware the server method signature:
`SendWeather(x, width, speed, fogdiffusion, intensity)` writes **diffusion before
speed** on the wire.

The handler ignores weather when `0x104b3f8 == 27`, or when the result of
`0x457ba5` followed by `0x45922a` is `209`. These are literal observed gates;
this chapter does not assign them an unverified region name.

For nonzero speed it calls `0x5895d7` with floating-point parameters, resets
the front timestamps with `0x589691`, and enables weather via `0x589660`.
Zero speed instead sends zero parameters and disables it. The wrapper requires
an active sky, skips environment modes 3 and 4, and updates both existing sky
slots at globals `0x1495954` and `0x1495958`. Thus the stop condition is speed,
not merely a zero intensity.

Sources: [native packet evidence](research/client-weather-1127/network.txt),
[server packet writer](../GameServer/packets/Server/PacketLib168.cs),
[opcode declarations](../GameServer/packets/Server/IPacketLib.cs).

## 3. Moving fronts and the two strength curves

Each sky object embeds a front at `+0x2c`. The front setter is `0x5981e8`:

| Front-relative offset | Meaning |
|---|---|
| `+0` | Enabled byte |
| `+4` | Current front X |
| `+8` | Width |
| `+0x0c` | Speed |
| `+0x10` | Intensity |
| `+0x14` | Diffusion distance |
| `+0x18` | Previous update timestamp |

`0x59820d` advances position by elapsed time times speed and records the new
timestamp. A zero previous timestamp initializes the clock without advancing
the band. Its backward-time branch uses the new time rather than a negative
elapsed interval. The clock reset on packet receipt prevents an old timestamp
from immediately advancing a newly supplied position.

For ordinary nonnegative finite input, define:

```text
R = front position
L = R - width
d = min(R - playerX, playerX - L)
D = diffusion distance
I = intensity * 0.01
```

Both evaluators return zero if disabled, if `D == 0`, or outside `[L, R]`.
Inside the band:

```text
environment strength B = I * min(d / D, 1)

precipitation strength P = 0                       when d / D <= 0.25
                          I * (d / D - 0.25) * 4/3 when 0.25 < d / D < 1
                          I                       when d / D >= 1
```

`0x598252` evaluates B; `0x5982e1` evaluates P. The constants are float32
`0.25` at `0x967488` and approximately `1.33333337` at `0x967484`.
This is a **quarter-edge precipitation delay**, not a halfway delay.
The general environment can therefore change before precipitation becomes
visible. Neither evaluator clamps I to 1; later color interpolation has its
own bounds. Do not assume intensity values above 100 are normalized here.

Example: width 60,000, diffusion 16,000 and intensity 80:

| Distance inward from nearest band edge | B | P |
|---:|---:|---:|
| 0 | 0 | 0 |
| 4,000 | 0.20 | 0 |
| 8,000 | 0.40 | about 0.267 |
| 12,000 | 0.60 | about 0.533 |
| 16,000 or more | 0.80 | 0.80 |

If width is smaller than twice diffusion, the two edge ramps meet before full
intensity is reached. For positive diffusion, width at most half diffusion
never reaches a nonzero precipitation factor. These are consequences of the
decoded equations, not live-client observations.

`0x58e5b2` updates each slot's front, stores B at sky `+0x1a2c`, and P at
`+0x1a34`. [Front evidence](research/client-weather-1127/front.txt) and
[environment update](research/client-weather-1127/lighting.txt) show the chain.

## 4. Rain, snow and particle density

The update subsequently splits P using integer field `sky+0x48`, called T in
this table. The thresholds resemble a temperature policy, but the field's
producer and units have not been connected conclusively; do not label them
degrees Fahrenheit in tooling based only on this trace.

| T | Rain factor at `+0x1a38` | Snow factor at `+0x1a3c` |
|---|---|---|
| Below 30 | 0 | P |
| 30 through 40 | `P*(T-30)/10` | `P*(1-(T-30)/10)` |
| Above 40 through 60 | P | 0 |
| Above 60, below 70 | `P*(70-T)/10` | 0 |
| 70 or above | 0 | 0; B and P are also cleared |

This branch is at `0x58f0ed..0x58f188`. Rain and snow have separate objects
at sky `+0x24` and `+0x28`; those are distinct from the two profile slots.
The factors go to `0x58c94d` and `0x598126`. Rain multiplies its configured
maximum count by the factor, converts to an integer and stores a 16-bit count.
The zero-count path clears particle color data, dirties geometry, hides the
scene object and clears its previous update time; the nonzero path unhides it.
Snow has a corresponding count/visibility path. This is a density control,
not merely a whole-screen opacity adjustment.

Active rain then updates through `0x58c74d`, and snow through `0x597f28`.
The rain geometry updater uses random values, sine/cosine placement, configured
radii and vertical parameters, and pairs of vertices. The snow updater is
separate. Complete roof occlusion, collision and splash placement are not
established by these functions.

The installed `sky_default.dat` provides:

| Setting | Rain | Snow |
|---|---|---|
| Maximum | 1,000 drops | 1,000 flakes |
| Velocity | 500 | 25 |
| Ceiling / floor | 400 / -200 | 400 / -200 |
| Inner / outer radius | 40 / 800 | 40 / 300 |
| Shape | Drop length 20 | Length 0, radius 0.5 |
| Color | Top `(160,160,160,0)`, bottom `(160,160,160,64)` | `(255,255,255,255)` |
| Texture / drift | No rain texture key in this section | `snowflake.tga`; chance 50, amount 0.5, period 5 |

These are asset values, not universal client constants. All 25 profiles have
been inventoried: Deadlands and Kobold Frontlines specify only 100 maximum
raindrops; several profiles specify 500 rather than 1,000 snowflakes.
The DAT parser details are not a guarantee that every parameter is exercised
in every environment mode. See [particle evidence](research/client-weather-1127/particles.txt).

## 5. Sky selection and transitions

`0x58af2e` opens `zones/zones.mpk` entry `zones.dat`, selects `zone%03d`, and
tries `skydome` with `sky_default.dat` as the default string. If that lookup
fails it reads `region`, switches to `region%03d`, and retries. It also reads
`groundheight` from the resulting section into `0xf8dbc8`.

`0x5888d4` notices a changed resolved zone, obtains the filename, compares it
with the cached name at `0x1495850`, and loads a changed profile through
`sky.mpk`. The installed archive is `zones/sky/sky.mpk`.
`0x58ad59` loads the inactive slot through `0x58f81c` and starts a transition
timestamp at `0x1495848` using `timeGetTime`. A transition already in progress
prevents another one from being started by this helper.

`0x58f81c` applies the shared profile loaders, refreshes sky data, then reloads
the existing rain and snow objects through `0x58c119` and `0x597821` when they
exist. Both profile slots continue to receive environment updates.

Color/amount blending uses elapsed milliseconds multiplied by `0.0001`, a
nominal 10-second ramp. The operand order reverses according to which slot
is active. This duration describes the observed interpolation scale; it is
not a promise about disk loading latency or every visual transition.

The inventory contains 25 named profiles including default, the three realms,
their frontier variants, Atlantis environments, otherworld, the veil, siege,
and special zones. Three DATs have substantially more sections than the basic
10-section layout. Treat additional sections as profile-specific data until
their parser/consumer has been identified. [Sky evidence](research/client-weather-1127/sky.txt).

## 6. Day/night clock and synchronization

The client clock update slice at `0x48e5f2` checks a nonzero increment and an
additional enable global `0x99949c`. It converts current seconds to hours with
`1/3600`, advances at the supplied increment between 06:00 and 18:00, and
multiplies the rate by **1.25 outside that interval**. It wraps at 86,400 seconds.
The immediate clock handler and subsequent update also consult the per-zone
override described above. There is further display-clock smoothing following
the captured update slice; its complete correction policy is not reconstructed.

On the server, [DayNightCycleTimer](../GameServer/world/DayNightCycleTimer.cs)
uses the same 24-hour millisecond day and 1.25 night multiplier. It clamps
the day increment to at least 1, targets two updates per in-game minute, and
resynchronizes eligible players every 15 real minutes. Its integer night
increment is truncated; the source comment recommends multiples of four.
Only players whose current region uses the time manager receive that periodic
resynchronization. This is current source behavior, not proof of a live server's
configured increment or region settings.

The packet supplies time and rate; it does not send successive dawn/dusk colors.
The sky update computes celestial angles (`0x58d392` calls in `0x58e5b2`) and
passes the resulting phase to `0x595c2f` for lighting interpolation.

## 7. Clear/storm lighting tables

`0x58f84f` parses two sets of canopy, cloud, and lighting data. For lighting,
it selects `[lights_and_fog_clear]` and `[lights_and_fog_stormy]`, then reads
dawn/day/dusk/night variants of:

- `*_ambient_light` and `*_dynamic_light`: RGB triples.
- `*_ambient_light_amount` and `*_dynamic_light_amount`: separate scalars.
- `*_distance_fog`: **an RGB color**, despite the word distance in the key.

RGB values are multiplied by `1/255`. The parser places phase data through
`0x595b1e`. Runtime clear/storm mixing calls `0x59611c` on profile tables at
sky `+0x1714` and `+0x181c`; the resulting lighting block is at `+0x1924`.
Time-of-day processing is then applied with `0x595c2f`. Canopy and cloud color
tables have their own blend calls to `0x5952d7`.

Selected `sky_default.dat` values demonstrate the intended separation:

| Phase | Clear ambient RGB / amount | Clear dynamic RGB / amount | Clear fog RGB | Storm ambient amount / dynamic amount / fog RGB |
|---|---|---|---|---|
| Dawn | 128,161,255 / 0.45 | 255,102,0 / 0.65 | 131,100,104 | 0.35 / 0 / 96,96,96 |
| Day | 178,208,255 / 0.50 | 255,225,178 / 0.60 | 141,170,217 | 0.60 / 0 / 128,128,128 |
| Dusk | 166,166,255 / 0.45 | 255,150,0 / 0.65 | 115,113,127 | 0.35 / 0 / 96,96,96 |
| Night | 76,76,191 / 0.35 | 255,255,255 / 0.10 | 6,20,38 | 0.20 / 0 / 32,32,32 |

All default storm ambient/dynamic RGB triples are white; the amount fields
produce the actual change in strength. Full storm suppresses the configured
dynamic component, but it does not zero all ambient illumination. A white RGB
with zero amount is not a bright light.

Profiles matter independently of time/weather. For example, Midgard's clear
day ambient amount is 0.60 and dynamic amount 0.50, while default uses 0.50
and 0.60. Midgard storm-day fog is `(194,194,194)` versus default `(128,128,128)`.
Therefore changing a global weather intensity cannot reproduce every region's
appearance. The [data inventory](research/client-weather-1127/data.json) records
the other profiles without assuming they are identical.

## 8. Scene lights, fog and sky appearance

The output application in `0x5888d4` reads the active sky's dynamic RGB at
`+0x193c` and amount at `+0x1974`, and ambient RGB at `+0x1924` and amount at
`+0x196c`. During transitions it blends corresponding values from both slots.
It writes the dynamic light referenced by `0x20892c8` and the ambient light
referenced by `0x20892cc`, increments their dirty counters at `+0xc0`, and
writes brightness at `+0xe4`. Dynamic RGB is written at `+0xf4`, ambient RGB
at `+0xe8`. These are observed roles and offsets; no complete engine class
layout is implied. Direction-related updates also reach the scene node at
`0x20892e0` through `0x46b74c`.

There are context-dependent branches: state at `0x104a7fc`, including `+0x50`,
`+8` and `+0x68`, can alter the applied result; another branch assigns fixed
values. It would be inaccurate to describe every indoor/underwater/special
view as simply the outdoor DAT color. Those flag meanings need caller tracing.

`0x58adfa` obtains fog RGB from sky `+0x1954`, blends both slots during a
transition, and applies an additional context-dependent color blend. Its
caller in `0x5888d4` copies the result to `0x245bb40`.
This establishes fog **color production**. It does not establish every final
GPU fog equation, visibility cutoff, density state or underwater override.
Likewise, the weather packet's diffusion is proven to control the storm's
spatial ramp; it should not be documented as a direct fog-end distance.

The default asset also supplies sun disk/flare/glow textures and scales, moon
and moon-back textures/colors, ecliptic angle 15, up to 500 stars, and four
cloud texture layers with separate tiling/speed settings. Canopy and cloud
sections contain clear/storm phase colors with zenith/nadir/east/west entries.
These are separate contributors to the background. The sun disk's color is
not interchangeable with the dynamic light's RGB.

## 9. Zone-authored local lights

Sky illumination is not the only lighting data source. `0x4965cd` iterates
zone records with stride `0x4a8` and reads local light data:

- A loose-data path constructs `terrain/lights.csv`.
- The archive path tries `csv%03d.mpk`, falls back to `dat%03d.mpk` when opening
  the first archive fails, and opens the `lights.csv` entry.
- The archive-row path reads four integer fields, skips a row whose fourth
  field is `-1`, allocates a `0x14`-byte record and links records via `+0x10`.
- The per-zone list head is at record-relative global `0xabc1f0`; the loader
  also sets a flag at `0xabc204` when starting the list.

This confirms a separate zone-authored light list. The complete four-column
schema, realization into engine lights, range/attenuation, object-attached
lights, shadows and the maximum active-light selection are not proven here.
Do not infer a complete `lights.csv` schema from four integer reads.
[Local-light evidence](research/client-weather-1127/local-lights.txt).

## 10. Server storm lifecycle and dungeon boundary

[WeatherManager](../GameServer/managers/worldmanager/WeatherManager.cs) registers
non-dungeon regions with zones, sends current weather when a player enters,
and broadcasts on storm start/stop. A late arrival receives the advanced
current front position, not the original starting position. When stopped,
the manager sends five zeros; that reaches the client's speed-zero stop path.

[RegionWeather](../GameServer/managers/worldmanager/RegionWeather.cs) represents
a band spanning the region along Y and moving west to east along X. Its
position advances by elapsed seconds times speed. The scheduled duration
accounts for the front plus its width leaving the region's X extent.
Random creation currently chooses width 25,000–90,000, speed 100–700,
intensity 30–110, and diffusion 16,000–32,000. Parameterized overloads apply
different lower bounds; use their source rather than assuming random ranges
are protocol limits.

The manager's check interval is at least 1,000 ms and its configured chance
is capped at 99. Weather checks either create another storm or clear an active
one and schedule the next check. These are scheduled region updates; the
client supplies the continuous local animation between packets.

`[storm_system]` sections in the sky DATs also contain period/chance/speed/
width/intensity fields. Their presence alone does not prove that multiplayer
storms are generated autonomously by the client. The server packet route is
proven; the separate DAT storm generator's active callers are not.

The server's non-dungeon registration rule and the client's environment-mode
gates are separate mechanisms. Neither establishes every dungeon's lighting:
local lights, zone overrides, scene assets and special view branches remain
relevant to interiors.

## 11. Practical investigation order and remaining gaps

For a weather/lighting discrepancy, follow the inputs in order:

1. Match the binary hash and inspect the actual time/weather payload.
2. Check speed-zero stop, handler exclusion gates and active sky mode.
3. Resolve `zone -> region -> skydome` and the installed profile.
4. Evaluate band position, diffusion and both strength curves at player X.
5. Check the rain/snow split and configured maximum particle counts.
6. Compare clear/storm RGB **and** amounts at the current phase.
7. Account for the profile transition and context overrides before blaming
   terrain materials or local lights.

Still unresolved: the full bootstrap/teardown ownership graph; the producer
and units of the rain/snow control field; exact phase boundaries in celestial
angle space; complete display-clock smoothing; sky extension sections; the
DAT storm generator; rain splashes and roof occlusion; final fog render states;
light attenuation, shadows and object-attached lights; shader/material and
SpeedTree consumers. The evidence supports the pipelines above, not a claim
that the entire renderer or every weather effect has been decompiled.
