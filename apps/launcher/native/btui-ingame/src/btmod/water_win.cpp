// btmod water (see btmod/water.h and docs/runtime-water.md).
//
// Device thread, at d3d_queue's water tags:
//   kWaterBegin (before the frame's first water draw): copy the back buffer
//   and the readable depth, so the pass knows what lies under the water;
//   kWaterDrawn (right after each water draw): the same geometry again with
//   this feature's shaders, blended premultiplied over the game's water.
#include "btmod/water.h"

#include "btmod/chat.h"
#include "btmod/d3d_queue.h"
#include "btmod/weather.h"

#include <windows.h>

#include <d3d9.h>
#include <d3dcompiler.h>

#include <algorithm>
#include <atomic>
#include <cctype>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <filesystem>
#include <fstream>
#include <iterator>
#include <sstream>
#include <string>
#include <vector>

namespace btmod::water
{
namespace
{
constexpr wchar_t kSettingsFile[] = L"btmod-water.txt";

struct Settings
{
    bool enabled{true};
    float edge{1.0f};      // soft shoreline
    float foam{1.0f};
    float caustics{1.0f};
    float clarity{1.0f};   // see-through shallows
    float glints{1.0f};    // the sun on the ripples
    float ripples{1.0f};   // rain rings
    float reflections{1.0f};  // banks and trees mirrored
    int debug{};           // 1: log; 2..: debug views
};

LogFunction g_log{};
Settings g_settings{};
LARGE_INTEGER g_frequency{};
LARGE_INTEGER g_start{};

void LogLine(const std::wstring& text)
{
    if (g_log != nullptr) g_log((L"[water] " + text).c_str());
}

std::filesystem::path SettingsPath()
{
    wchar_t path[MAX_PATH]{};
    if (GetModuleFileNameW(GetModuleHandleW(L"game1127.dll"), path, MAX_PATH) == 0) return {};
    return std::filesystem::path(path).parent_path() / kSettingsFile;
}

bool ParseBool(const std::string& word, bool* value)
{
    if (word == "on" || word == "1" || word == "true") *value = true;
    else if (word == "off" || word == "0" || word == "false") *value = false;
    else return false;
    return true;
}

bool ApplySetting(Settings& s, const std::string& key, const std::string& value)
{
    if (key == "enabled") return ParseBool(value, &s.enabled);
    char* end{};
    const float number = std::strtof(value.c_str(), &end);
    if (end == value.c_str() || !std::isfinite(number)) return false;
    const float amount = std::clamp(number, 0.0f, 2.0f);
    if (key == "edge") s.edge = amount;
    else if (key == "foam") s.foam = amount;
    else if (key == "caustics") s.caustics = amount;
    else if (key == "clarity") s.clarity = amount;
    else if (key == "glints") s.glints = amount;
    else if (key == "ripples") s.ripples = amount;
    else if (key == "reflections") s.reflections = amount;
    else if (key == "debug") s.debug = std::clamp(static_cast<int>(number), 0, 9);
    else return false;
    return true;
}

void LoadSettings()
{
    std::ifstream in(SettingsPath());
    Settings s;
    for (std::string line; std::getline(in, line);)
    {
        if (line.empty() || line[0] == '#') continue;
        std::istringstream words(line);
        std::string key, value;
        words >> key >> value;
        ApplySetting(s, key, value);
    }
    g_settings = s;
}

void SaveSettings()
{
    std::ofstream out(SettingsPath(), std::ios::trunc);
    const Settings& s = g_settings;
    out << "# btmod water: soft shorelines, reflections, clear shallows, foam, caustics, sun glints, rain rings. /waterfx in game changes these.\n"
        << "enabled " << (s.enabled ? "on" : "off") << "\n"
        << "edge " << s.edge << "\n"
        << "foam " << s.foam << "\n"
        << "caustics " << s.caustics << "\n"
        << "clarity " << s.clarity << "\n"
        << "glints " << s.glints << "\n"
        << "ripples " << s.ripples << "\n"
        << "reflections " << s.reflections << "\n"
        << "debug " << s.debug << "\n";
}

// ---- shaders ---------------------------------------------------------------

// The game's water vertex shader (fingerprint d42b27c1bddf3984, vs_1_1)
// redone in HLSL on the game's own constants, still bound after its draw:
// c2..c5 the transform, c6 the camera, c21.z the water height, c17/c19/c20/c28
// and texcoord1.x the waves. So the surface lands exactly where the game's did.
constexpr char kSurfaceShader[] = R"(
float4 one : register(c1);
float4 m0 : register(c2);
float4 m1 : register(c3);
float4 m2 : register(c4);
float4 m3 : register(c5);
float4 poly : register(c17);
float4 shift : register(c19);
float4 wrap : register(c20);
float4 height : register(c21);
float4 scale : register(c28);
struct In
{
    float4 pos : POSITION;
    float2 uv : TEXCOORD0;
    float2 wave : TEXCOORD1;
};
struct Out
{
    float4 pos : POSITION;
    float4 world : TEXCOORD0;  // surface point, view depth
    float3 clip : TEXCOORD1;   // x, y, w
};
float Wave(float a)
{
    float s = frac(a * wrap.z + wrap.w) * wrap.y - wrap.x;
    float s2 = s * s;
    float4 p = float4(s, s2 * s, s2 * s2 * s, s2 * s2 * s2 * s);
    return dot(p * poly, one);
}
Out main(In v)
{
    float2 at = v.pos.xy * scale.yw + shift.xy;
    float4 p = float4(v.pos.xyz, 1);
    p.z = height.z + (Wave(at.x) * scale.x + Wave(at.y) * scale.z) * v.wave.x;
    Out o;
    o.pos = float4(dot(p, m0), dot(p, m1), dot(p, m2), dot(p, m3));
    o.world = float4(p.xyz, o.pos.w);
    o.clip = o.pos.xyw;
    return o;
}
)";

// Premultiplied over the game's water (ONE, INVSRCALPHA).
constexpr char kWaterShader[] = R"(
sampler bed_depth : register(s0);   // depth under the water (R32F copy of the readable depth)
sampler bed_colour : register(s1);  // the back buffer before the water
sampler noise : register(s2);       // r caustic web, g foam noise, b ripple seeds
float4 screen : register(c0);       // 1/width, 1/height, seconds, rain
float4 fade : register(c1);         // clarity, 1/clear depth, distance the detail starts fading, 1/fade length
float4 tint : register(c2);         // the colour the bed takes on through deeper water, w: base see-through
float4 amounts : register(c3);      // edge, foam, caustics, ripples
float4 light : register(c4);        // foam colour (the world's light)
float4 sun : register(c5);          // caustic colour (sunlight, day only)
float4 shape : register(c6);        // edge depth, foam depth, caustic depth, debug view
float4 scale : register(c7);        // uv per world unit at view depth 1 (x, y)
float4 inv0 : register(c13);        // the water's clip space back to its own space (rows)
float4 inv1 : register(c14);
float4 inv2 : register(c15);
float4 inv3 : register(c16);
float4 views : register(c10);       // debug views: depth, masks, slope, caustics
float4 drift_foam : register(c11);  // the foam noises' drift (two uv offsets)
float4 drift_web : register(c12);   // the caustic webs' drift
float4 tiles : register(c17);       // per world unit: foam noises, caustic webs
float4 rings_tile : register(c18);  // per world unit: two ring grids; noise cells
float4 sun_dir : register(c19);     // toward the sun (the water's space, up is -z), glint strength
float4 drift_glint : register(c20); // the glint ripples' drift (two uv offsets)
// The ground under a screen point, from the copied depth, in the water's space.
float3 Bed(float2 uv)
{
    float4 q = float4(uv.x * 2 - 1, 1 - uv.y * 2, tex2Dlod(bed_depth, float4(uv, 0, 0)).r, 1);
    float4 h = float4(dot(inv0, q), dot(inv1, q), dot(inv2, q), dot(inv3, q));
    return h.xyz / h.w;
}
float Ring(float2 g, float t, float seed)
{
    float2 cell = floor(g);
    float2 f = frac(g);
    float4 r = tex2Dlod(noise, float4((cell + seed) * rings_tile.z, 0, 0));
    float phase = frac(t * (0.7 + 0.3 * r.b) + r.r);
    float d = length(f - (0.25 + 0.5 * r.rg));
    float radius = phase * 0.42;
    float x = (d - radius) * 26;
    // Fades as it widens; only some cells drop at a time.
    return exp(-x * x) * (1 - phase) * step(0.35, r.b);
}
float4 main(float4 world : TEXCOORD0, float3 clip : TEXCOORD1) : COLOR
{
    float2 uv = clip.xy / clip.z * float2(0.5, -0.5) + 0.5;
    float2 p = world.xy;
    float3 bed = Bed(uv);
    // Texture gradients taken before any branch (noise is mipmapped).
    float2 dpx = ddx(p), dpy = ddy(p);
    float2 dbx = ddx(bed.xy), dby = ddy(bed.xy);
    // Far water stays the game's (the detail would only shimmer there), and
    // costs nothing.
    [branch] if (world.w > fade.z + 1 / fade.w) return 0;
    float3 under = tex2Dlod(bed_colour, float4(uv, 0, 0)).rgb;
    // The bed's slope from two neighbours two pixels away: caustics and most
    // of the foam belong on gently sloping ground, not up a steep bank.
    float3 n = cross(Bed(uv + float2(screen.x * 2, 0)) - bed, Bed(uv + float2(0, screen.y * 2)) - bed);
    float flat = abs(n.z) / max(length(n), 0.0001);
    float vz = world.w;
    float depth = abs(bed.z - world.z);
    float t = screen.z;

    // A shore is where land comes out of the water. River bed meshes reach up
    // to the surface in mid stream without breaking it (the game's water hides
    // them): eight taps about a foam's width away look for ground above the
    // surface (up is -z), and only then is there a shoreline.
    float reach = shape.y * (0.35 + 0.65 * flat);
    float2 r = clamp(reach * scale.xy / vz, screen.xy * 3, 0.06);
    float above = 0;
    float contact = 0;
    float3 h;
    // Each tap: how far ground there stands above the surface, and whether it
    // is low ground meeting the water (a bank's lip, a rock, a swimmer), not a
    // bridge or a hillside far above it.
    h = world.z - float3(Bed(uv + float2(r.x, 0)).z, Bed(uv - float2(r.x, 0)).z, Bed(uv + float2(0, r.y)).z);
    above = max(above, max(h.x, max(h.y, h.z)));
    h = smoothstep(shape.x * 0.25, shape.x, h) * (1 - smoothstep(shape.y * 3, shape.y * 6, h));
    contact = max(contact, max(h.x, max(h.y, h.z)));
    h = world.z - float3(Bed(uv - float2(0, r.y)).z, Bed(uv + r * 0.6).z, Bed(uv - r * 0.6).z);
    above = max(above, max(h.x, max(h.y, h.z)));
    h = smoothstep(shape.x * 0.25, shape.x, h) * (1 - smoothstep(shape.y * 3, shape.y * 6, h));
    contact = max(contact, max(h.x, max(h.y, h.z)));
    float2 hd = world.z - float2(Bed(uv + float2(r.x, -r.y) * 0.6).z, Bed(uv + float2(-r.x, r.y) * 0.6).z);
    above = max(above, max(hd.x, hd.y));
    hd = smoothstep(shape.x * 0.25, shape.x, hd) * (1 - smoothstep(shape.y * 3, shape.y * 6, hd));
    contact = max(contact, max(hd.x, hd.y));
    float shore = saturate(above * 0.5) * smoothstep(0.1, 0.35, flat);

    // Soft edge: the shallowest water gives the ground back.
    float edge = saturate((1 - smoothstep(0, shape.x, depth)) * amounts.x) * shore;

    // Foam: patches a little way out from the waterline, broken by two
    // drifting noises and pulsing slowly outward like a lapping wash.
    float noise_a = tex2Dgrad(noise, p * tiles.x + drift_foam.xy, dpx * tiles.x, dpy * tiles.x).g;
    float noise_b = tex2Dgrad(noise, p * tiles.y + drift_foam.zw, dpx * tiles.y, dpy * tiles.y).g;
    float nf = noise_a * 0.55 + noise_b * 0.45;
    float band = smoothstep(0, reach * 0.08, depth) * (1 - smoothstep(reach * 0.18, reach * 0.7, depth));
    // Where the bed drops away under a steep bank, the wash still laps against it.
    band = max(band * shore, contact * 0.3);
    float wash = 0.5 + 0.5 * sin(depth / reach * 14.0 - t * 1.1);
    float foam = saturate((nf - 0.47) * 4.0 + band * 0.25 - 0.1) * band * (0.6 + 0.4 * wash) * amounts.y;
    foam *= 0.42;

    // Caustics on flat shallow beds in daylight: two slow webs added.
    float c = tex2Dgrad(noise, bed.xy * tiles.z + drift_web.xy, dbx * tiles.z, dby * tiles.z).r +
              tex2Dgrad(noise, bed.xy * tiles.w + drift_web.zw, dbx * tiles.w, dby * tiles.w).r;
    c = smoothstep(0.7, 1.7, c);
    float shallow = (1 - smoothstep(shape.z * 0.15, shape.z, depth)) * smoothstep(shape.x * 0.5, shape.x * 1.5, depth);
    float3 caustic = sun.rgb * (c * shallow * smoothstep(0.85, 0.98, flat) * amounts.z * 0.35);

    // Rain rings.
    float rings = 0;
    [branch] if (screen.w > 0.01)
    {
        rings = Ring(p * rings_tile.x, t, 0) + Ring(p * rings_tile.y + 0.5, t * 1.13, 17);
        rings *= saturate(screen.w) * amounts.w;
    }
    float3 ripple = light.rgb * (rings * 0.22);

    // Small ripples on the surface (a slope from the noise): they bend the
    // view of the bed and catch the sun.
    float k = tiles.y * 2.3;
    float2 gp = p * k + drift_glint.xy;
    float2 gdx = dpx * k, gdy = dpy * k;
    float g0 = tex2Dgrad(noise, gp, gdx, gdy).g;
    float gx = tex2Dgrad(noise, gp + float2(0.004, 0), gdx, gdy).g;
    float gy = tex2Dgrad(noise, gp + float2(0, 0.004), gdx, gdy).g;
    float3 gn = normalize(float3((gx - g0) * 9, (gy - g0) * 9, -1));

    // Sun glints: the sun caught on those ripples, a sparkle, never a mirror.
    float3 sparkle = 0;
    [branch] if (sun_dir.w > 0.001)
    {
        float3 view = normalize(world.xyz - bed);
        float3 mirror = reflect(-view, gn);
        sparkle = sun.rgb * (pow(saturate(dot(mirror, sun_dir.xyz)), 480) * sun_dir.w);
    }

    // Refraction: the bed seen through the shallows wavers with the ripples,
    // more where the water is deeper. Never from ground above the surface
    // (a bank or a reed would bleed into the water).
    float bend = min(depth, shape.y * 0.5);
    float2 uv_r = uv + gn.xy * (bend * 0.8) * scale.xy / vz;
    float below = step(world.z, Bed(uv_r).z);
    float3 under_r = lerp(under, tex2Dlod(bed_colour, float4(uv_r, 0, 0)).rgb, below);

    // Clear shallows: the bed shows through, taking on the water's colour and
    // fading as the water deepens; clearest along the shore.
    float clear_t = exp(-depth * fade.y);
    // Seen from above the surface lets light through; at a grazing angle it
    // mirrors the sky (Fresnel), so far shallows stay the game's water.
    float3 ray = bed - world.xyz;
    float down = abs(ray.z) / max(length(ray), 0.0001);
    float through = 1 - 0.35 * pow(1 - down, 3);
    // Walls under water (a bridge pier, a sheer bank) stay mostly hidden: seen
    // unrefracted through clear water they read as pale panels.
    float upright = 0.25 + 0.75 * smoothstep(0.15, 0.6, flat);
    float see = saturate(clear_t * fade.x * (tint.w + (1 - tint.w) * shore * 0.6) * through * upright);
    float3 colour = under_r * lerp(tint.rgb, 1, clear_t) * see;
    float a = see;
    // Deep water darkens: light is absorbed on its way down and back, so a
    // channel reads deeper than the shallows beside it (under the game's own
    // reflection, which keeps its brightness on top only where it is opaque).
    float deep = (1 - exp(-depth * fade.y * 0.12)) * 0.28 * fade.x * through;
    colour += tint.rgb * 0.12 * deep * (1 - a);
    a = 1 - (1 - a) * (1 - deep);
    colour = colour * (1 - edge) + under * edge;
    a = 1 - (1 - a) * (1 - edge);
    colour = colour * (1 - foam) + light.rgb * foam;
    a = 1 - (1 - a) * (1 - foam);
    colour += (caustic + ripple + sparkle) * (1 - edge);

    // Far water stays the game's: the detail would only shimmer there.
    float near = 1 - saturate((vz - fade.z) * fade.w);
    colour *= near;
    a *= near;
    float4 result = float4(colour, a);
    result = lerp(result, float4(saturate(depth / shape.y).xxx, 1), views.x);
    result = lerp(result, float4(edge, foam, rings, 1), views.y);
    result = lerp(result, float4(shore, contact, flat, 1), views.z);
    result = lerp(result, float4(caustic * 4, 1), views.w);
    return result;
}
)";

// Reflections of what stands above the water (banks, trees, piers, people),
// found by marching the mirrored view ray through the copied depth. Drawn
// before the main pass, premultiplied over the game's water; where the ray
// finds nothing (the sky, or off screen) the game's own reflection stays.
constexpr char kReflectShader[] = R"(
sampler bed_depth : register(s0);
sampler bed_colour : register(s1);
sampler noise : register(s2);
float4 screen : register(c0);       // 1/width, 1/height, seconds, rain
float4 tint : register(c2);
float4 tiles : register(c17);
float4 drift_glint : register(c20);
float4 inv0 : register(c13);        // clip back to the water's space (rows); inv3 gives 1 / view depth
float4 inv1 : register(c14);
float4 inv2 : register(c15);
float4 inv3 : register(c16);
float4 m0 : register(c21);          // the game's transform rows (water space to clip)
float4 m1 : register(c22);
float4 m2 : register(c23);
float4 m3 : register(c24);
float4 eye : register(c25);         // w: the water height
float4 reach : register(c26);       // strength, ray length, view depth the fade starts, 1/fade length
float4 views : register(c27);       // debug view: hits (strength, fades, Fresnel); misses: ran out (red), off screen (green), passed behind something (blue)
float3 Unproject(float2 ndc, float z)
{
    float4 q = float4(ndc, z, 1);
    float4 h = float4(dot(inv0, q), dot(inv1, q), dot(inv2, q), dot(inv3, q));
    return h.xyz / h.w;
}
float4 main(float4 world : TEXCOORD0, float3 clip : TEXCOORD1) : COLOR
{
    float2 uv = clip.xy / clip.z * float2(0.5, -0.5) + 0.5;
    float2 p = world.xy;
    float k = tiles.y * 2.3;
    float2 gp = p * k + drift_glint.xy;
    float2 gdx = ddx(p) * k, gdy = ddy(p) * k;
    [branch] if (world.w > reach.z + 1 / reach.w) return 0;
    // The same small ripples the main pass bends the bed with: they waver the
    // mirror image, more so in the rain.
    float g0 = tex2Dgrad(noise, gp, gdx, gdy).g;
    float gx = tex2Dgrad(noise, gp + float2(0.004, 0), gdx, gdy).g;
    float gy = tex2Dgrad(noise, gp + float2(0, 0.004), gdx, gdy).g;
    float rough = 1.6 + 2.5 * saturate(screen.w);
    float3 n = normalize(float3((gx - g0) * rough, (gy - g0) * rough, -1));
    // The view ray from the transform itself (the game's c6 gave rays that missed).
    float2 own = clip.xy / clip.z;
    float3 view = normalize(Unproject(own, 1) - Unproject(own, 0));
    float3 ray = reflect(view, n);
    ray.z = min(ray.z, -0.02);  // always up and away from the surface (up is -z)
    // March: steps growing with distance, then a few halvings at the first
    // step that went behind the scene.
    float jitter = tex2Dlod(noise, float4(uv / (screen.xy * 256), 0, 0)).b;
    float last = 0, found = 0, at = 0, why = 0, thick = 0;
    float2 hit_uv = 0;
    [loop] for (int i = 1; i <= 18; ++i)
    {
        float s = (i + jitter - 0.5) / 18.0;
        float d = reach.y * s * s;
        float4 q = mul(float4x4(m0, m1, m2, m3), float4(world.xyz + ray * d, 1));
        if (q.w <= 1) { why = 1; break; }
        float2 ndc = q.xy / q.w;
        if (abs(ndc.x) > 1 || abs(ndc.y) > 1) { why = 2; break; }
        float2 suv = ndc * float2(0.5, -0.5) + 0.5;
        float scene = tex2Dlod(bed_depth, float4(suv, 0, 0)).r;
        float ws = 1 / dot(inv3, float4(ndc, scene, 1));
        // Behind the scene by about a step: the ray went into it. Far behind:
        // something stands between it and the camera (reeds, a figure); the
        // ray goes on past it.
        float behind = q.w - ws;
        if (behind > 0) thick = 1;
        if (behind > 0 && behind < 25 + (d - last) * 1.2) { found = 1; at = d; break; }
        last = d;
    }
    [branch] if (found < 0.5) return views.x * float4(why == 0, why == 2, thick, 1);
    float lo = last, hi = at;
    [unroll] for (int j = 0; j < 4; ++j)
    {
        float mid = (lo + hi) * 0.5;
        float4 q = mul(float4x4(m0, m1, m2, m3), float4(world.xyz + ray * mid, 1));
        float2 ndc = q.xy / q.w;
        float scene = tex2Dlod(bed_depth, float4(ndc * float2(0.5, -0.5) + 0.5, 0, 0)).r;
        float ws = 1 / dot(inv3, float4(ndc, scene, 1));
        if (q.w > ws) hi = mid; else lo = mid;
    }
    float4 q = mul(float4x4(m0, m1, m2, m3), float4(world.xyz + ray * hi, 1));
    hit_uv = q.xy / q.w * float2(0.5, -0.5) + 0.5;
    // Only things above the water are mirrored (the copy holds the bed under it).
    float3 hp = world.xyz + ray * hi;
    float above = smoothstep(2, 12, eye.w - hp.z);
    float3 c = tex2Dlod(bed_colour, float4(hit_uv, 0, 0)).rgb;
    // Fades: toward the screen's edges (the rest of the mirror image is off
    // screen), with the ray's length, and with distance from the camera.
    float2 edge = smoothstep(0, 0.08, hit_uv) * smoothstep(0, 0.08, 1 - hit_uv);
    float f = edge.x * edge.y * (1 - smoothstep(0.55, 1, hi / reach.y)) * above;
    f *= 1 - saturate((world.w - reach.z) * reach.w);
    // How much the surface mirrors: little looking straight down, most at a
    // grazing angle (Schlick, water's 0.02 at normal incidence), and less in
    // the rain's broken surface.
    float cosv = saturate(-dot(view, n));
    float fresnel = 0.02 + 0.98 * pow(1 - cosv, 5);
    float w = saturate((0.32 + 0.68 * fresnel) * reach.x * f * (1 - 0.35 * saturate(screen.w)));
    // The mirror image is a little darker and takes on the water's colour.
    c *= lerp(float3(1, 1, 1), tint.rgb, 0.25) * 0.88;
    float4 result = float4(c * w, w);
    result = lerp(result, float4(w, f, fresnel, 1), views.x);
    return result;
}
)";

constexpr char kCopyDepthShader[] = R"(
sampler depth_map : register(s0);
float4 main(float2 uv : TEXCOORD0) : COLOR
{
    return tex2D(depth_map, uv).rrrr;
}
)";

using CompileFn = decltype(&D3DCompile);

ID3DBlob* Compile(const char* source, const char* name, const char* profile)
{
    static const HMODULE compiler = LoadLibraryW(L"d3dcompiler_47.dll");
    static const auto compile = compiler != nullptr ? reinterpret_cast<CompileFn>(GetProcAddress(compiler, "D3DCompile")) : nullptr;
    ID3DBlob* code{};
    ID3DBlob* errors{};
    if (compile == nullptr || FAILED(compile(source, std::strlen(source), name, nullptr, nullptr, "main", profile,
                                  D3DCOMPILE_OPTIMIZATION_LEVEL3, 0, &code, &errors)))
    {
        std::string message = std::string("shader ") + name + " unavailable";
        if (errors != nullptr) message += std::string(": ") + static_cast<const char*>(errors->GetBufferPointer());
        LogLine(std::wstring(message.begin(), message.end()));
        if (code != nullptr) code->Release();
        code = nullptr;
    }
    if (errors != nullptr) errors->Release();
    return code;
}

// ---- device objects ----------------------------------------------------------

struct DeviceState
{
    IDirect3DDevice9* device{};
    bool failed{};
    IDirect3DVertexShader9* surface_vs{};
    IDirect3DPixelShader9* water_ps{};
    IDirect3DPixelShader9* reflect_ps{};
    IDirect3DPixelShader9* copy_ps{};
    IDirect3DTexture9* noise{};
    IDirect3DStateBlock9* block{};
    // Default pool: freed before a reset.
    IDirect3DTexture9* depth_copy{};
    IDirect3DSurface9* depth_copy_surface{};
    IDirect3DTexture9* colour_copy{};
    IDirect3DSurface9* colour_copy_surface{};
    UINT width{}, height{};
    // The readable depth's texture, for the surface it was taken from.
    IDirect3DSurface9* depth_surface{};
    IDirect3DTexture9* depth_texture{};
    bool ready{};  // copies taken this frame
    // GPU time from the copies to the frame's last water pass (debug 1+).
    IDirect3DQuery9* frequency{};
    IDirect3DQuery9* time_begin{};
    IDirect3DQuery9* time_end{};
    bool timing{}, timed{};
    double gpu_ms{};
    int gpu_samples{};
};
DeviceState g_state{};
std::atomic<std::uint32_t> g_drawn{}, g_begun{}, g_skipped{};

template <class T>
void Drop(T*& p)
{
    if (p != nullptr) p->Release();
    p = nullptr;
}

void FreeDefault()
{
    DeviceState& s = g_state;
    Drop(s.depth_copy_surface);
    Drop(s.depth_copy);
    Drop(s.colour_copy_surface);
    Drop(s.colour_copy);
    Drop(s.depth_texture);
    Drop(s.block);
    Drop(s.frequency);
    Drop(s.time_begin);
    Drop(s.time_end);
    s.timing = s.timed = false;
    s.depth_surface = nullptr;
    s.width = s.height = 0;
    s.ready = false;
}

void FreeAll()
{
    FreeDefault();
    Drop(g_state.surface_vs);
    Drop(g_state.water_ps);
    Drop(g_state.reflect_ps);
    Drop(g_state.copy_ps);
    Drop(g_state.noise);
}

inline std::uint32_t Hash(std::uint32_t x)
{
    x ^= x >> 16;
    x *= 0x7feb352dU;
    x ^= x >> 15;
    x *= 0x846ca68bU;
    x ^= x >> 16;
    return x;
}

// 256x256, tileable: r a caustic web (cellular F2 - F1 edges), g value-noise
// fBm for foam, b and a per-texel random (ripple seeds).
IDirect3DTexture9* MakeNoise(IDirect3DDevice9* device)
{
    constexpr int kSize = 256;
    IDirect3DTexture9* texture{};
    if (FAILED(device->CreateTexture(kSize, kSize, 0, 0, D3DFMT_A8R8G8B8, D3DPOOL_MANAGED, &texture, nullptr))) return nullptr;
    std::vector<float> web(kSize * kSize), fbm(kSize * kSize);
    // Caustic web.
    constexpr int kCells = 9;
    float px[kCells][kCells], py[kCells][kCells];
    for (int j = 0; j < kCells; ++j)
        for (int i = 0; i < kCells; ++i)
        {
            px[j][i] = (i + 0.1f + 0.8f * (Hash(j * 131 + i) & 0xFFFF) / 65535.0f) / kCells;
            py[j][i] = (j + 0.1f + 0.8f * (Hash(j * 131 + i + 7777) & 0xFFFF) / 65535.0f) / kCells;
        }
    for (int y = 0; y < kSize; ++y)
        for (int x = 0; x < kSize; ++x)
        {
            const float u = (x + 0.5f) / kSize, v = (y + 0.5f) / kSize;
            float f1 = 9, f2 = 9;
            const int ci = static_cast<int>(u * kCells), cj = static_cast<int>(v * kCells);
            for (int dj = -2; dj <= 2; ++dj)
                for (int di = -2; di <= 2; ++di)
                {
                    const int i = ci + di, j = cj + dj;
                    const int wi = (i % kCells + kCells) % kCells, wj = (j % kCells + kCells) % kCells;
                    const float cx = px[wj][wi] + static_cast<float>(i - wi) / kCells;
                    const float cy = py[wj][wi] + static_cast<float>(j - wj) / kCells;
                    const float d = std::sqrt((u - cx) * (u - cx) + (v - cy) * (v - cy));
                    if (d < f1)
                    {
                        f2 = f1;
                        f1 = d;
                    }
                    else if (d < f2)
                        f2 = d;
                }
            const float edge = (f2 - f1) * kCells;
            web[y * kSize + x] = std::pow(std::max(0.0f, 1.0f - edge * 1.3f), 1.6f);
        }
    // Value-noise fBm.
    auto lattice = [](int x, int y, int period, int seed) {
        x = (x % period + period) % period;
        y = (y % period + period) % period;
        return (Hash(static_cast<std::uint32_t>(x * 73856093) ^ static_cast<std::uint32_t>(y * 19349663) ^ static_cast<std::uint32_t>(seed)) & 0xFFFF) / 65535.0f;
    };
    for (int y = 0; y < kSize; ++y)
        for (int x = 0; x < kSize; ++x)
        {
            float sum = 0, weight = 0, amplitude = 1;
            for (int octave = 0; octave < 5; ++octave)
            {
                const int period = 8 << octave;
                const float fx = static_cast<float>(x) * period / kSize, fy = static_cast<float>(y) * period / kSize;
                const int ix = static_cast<int>(std::floor(fx)), iy = static_cast<int>(std::floor(fy));
                float tx = fx - ix, ty = fy - iy;
                tx = tx * tx * (3 - 2 * tx);
                ty = ty * ty * (3 - 2 * ty);
                const float a = lattice(ix, iy, period, octave), b = lattice(ix + 1, iy, period, octave);
                const float c = lattice(ix, iy + 1, period, octave), d = lattice(ix + 1, iy + 1, period, octave);
                sum += amplitude * ((a + (b - a) * tx) * (1 - ty) + (c + (d - c) * tx) * ty);
                weight += amplitude;
                amplitude *= 0.55f;
            }
            fbm[y * kSize + x] = sum / weight;
        }
    // Upload with box-filtered mips (random channels kept per texel, not averaged into grey).
    const DWORD levels = texture->GetLevelCount();
    for (DWORD level = 0; level < levels; ++level)
    {
        const int size = std::max(1, kSize >> level);
        const int f = kSize / size;
        D3DLOCKED_RECT rect{};
        if (FAILED(texture->LockRect(level, &rect, nullptr, 0))) continue;
        for (int y = 0; y < size; ++y)
        {
            auto* row = reinterpret_cast<DWORD*>(static_cast<std::uint8_t*>(rect.pBits) + y * rect.Pitch);
            for (int x = 0; x < size; ++x)
            {
                float w = 0, g = 0;
                for (int j = 0; j < f; ++j)
                    for (int i = 0; i < f; ++i)
                    {
                        w += web[(y * f + j) * kSize + x * f + i];
                        g += fbm[(y * f + j) * kSize + x * f + i];
                    }
                w /= static_cast<float>(f * f);
                g /= static_cast<float>(f * f);
                const std::uint32_t r = Hash(static_cast<std::uint32_t>(x * 977 + y * 131 + 5));
                auto q = [](float v) { return static_cast<DWORD>(std::clamp(v, 0.0f, 1.0f) * 255.0f + 0.5f); };
                row[x] = (r & 0xFF000000U) | (q(w) << 16) | (q(g) << 8) | (r & 0xFFU);
            }
        }
        texture->UnlockRect(level);
    }
    return texture;
}

// For tuning: btmod-water.hlsl beside game1127.dll, when present, replaces the
// built-in water pixel shader; /waterfx reload compiles it again.
std::atomic<bool> g_reload{};

std::string OverrideSource(const wchar_t* name)
{
    std::ifstream in(SettingsPath().parent_path() / name, std::ios::binary);
    return std::string(std::istreambuf_iterator<char>(in), {});
}

bool PrepareShaders(IDirect3DDevice9* device)
{
    DeviceState& s = g_state;
    if (g_reload.exchange(false))
    {
        Drop(s.water_ps);
        Drop(s.reflect_ps);
        s.failed = false;
    }
    if (s.water_ps != nullptr && s.reflect_ps != nullptr && s.surface_vs != nullptr && s.copy_ps != nullptr) return true;
    ID3DBlob* vs = s.surface_vs != nullptr ? nullptr : Compile(kSurfaceShader, "water surface", "vs_3_0");
    const std::string custom = OverrideSource(L"btmod-water.hlsl");
    if (!custom.empty()) LogLine(L"pixel shader from btmod-water.hlsl");
    ID3DBlob* ps = s.water_ps != nullptr ? nullptr : Compile(custom.empty() ? kWaterShader : custom.c_str(), "water", "ps_3_0");
    if (ps == nullptr && s.water_ps == nullptr && !custom.empty()) ps = Compile(kWaterShader, "water", "ps_3_0");
    const std::string custom_reflect = OverrideSource(L"btmod-water-reflect.hlsl");
    if (!custom_reflect.empty()) LogLine(L"reflection shader from btmod-water-reflect.hlsl");
    ID3DBlob* reflect = s.reflect_ps != nullptr ? nullptr :
        Compile(custom_reflect.empty() ? kReflectShader : custom_reflect.c_str(), "water reflections", "ps_3_0");
    if (reflect == nullptr && s.reflect_ps == nullptr && !custom_reflect.empty()) reflect = Compile(kReflectShader, "water reflections", "ps_3_0");
    ID3DBlob* copy = s.copy_ps != nullptr ? nullptr : Compile(kCopyDepthShader, "water depth copy", "ps_2_0");
    bool ok = (s.surface_vs != nullptr || (vs != nullptr &&
                  SUCCEEDED(device->CreateVertexShader(static_cast<const DWORD*>(vs->GetBufferPointer()), &s.surface_vs)))) &&
        (s.water_ps != nullptr || (ps != nullptr &&
            SUCCEEDED(device->CreatePixelShader(static_cast<const DWORD*>(ps->GetBufferPointer()), &s.water_ps)))) &&
        (s.reflect_ps != nullptr || (reflect != nullptr &&
            SUCCEEDED(device->CreatePixelShader(static_cast<const DWORD*>(reflect->GetBufferPointer()), &s.reflect_ps)))) &&
        (s.copy_ps != nullptr || (copy != nullptr &&
            SUCCEEDED(device->CreatePixelShader(static_cast<const DWORD*>(copy->GetBufferPointer()), &s.copy_ps))));
    if (vs != nullptr) vs->Release();
    if (ps != nullptr) ps->Release();
    if (reflect != nullptr) reflect->Release();
    if (copy != nullptr) copy->Release();
    if (!ok)
    {
        Drop(s.surface_vs);
        Drop(s.water_ps);
        Drop(s.reflect_ps);
        Drop(s.copy_ps);
        s.failed = true;
        LogLine(L"shaders unavailable: water off");
    }
    return ok;
}

// The copies and the readable depth texture for this back buffer.
bool PrepareTargets(IDirect3DDevice9* device, const D3DSURFACE_DESC& target)
{
    DeviceState& s = g_state;
    IDirect3DSurface9* const readable = d3d_queue::ReadableDepth();
    if (readable == nullptr) return false;
    if (s.depth_surface != readable || s.width != target.Width || s.height != target.Height) FreeDefault();
    if (s.depth_copy != nullptr) return true;
    if (FAILED(readable->GetContainer(__uuidof(IDirect3DTexture9), reinterpret_cast<void**>(&s.depth_texture))) ||
        FAILED(device->CreateTexture(target.Width, target.Height, 1, D3DUSAGE_RENDERTARGET, D3DFMT_R32F, D3DPOOL_DEFAULT,
            &s.depth_copy, nullptr)) ||
        FAILED(s.depth_copy->GetSurfaceLevel(0, &s.depth_copy_surface)) ||
        FAILED(device->CreateTexture(target.Width, target.Height, 1, D3DUSAGE_RENDERTARGET, target.Format, D3DPOOL_DEFAULT,
            &s.colour_copy, nullptr)) ||
        FAILED(s.colour_copy->GetSurfaceLevel(0, &s.colour_copy_surface)) ||
        FAILED(device->CreateStateBlock(D3DSBT_ALL, &s.block)))
    {
        FreeDefault();
        LogLine(L"could not make the water's copies: water off this frame");
        return false;
    }
    s.depth_surface = readable;
    s.width = target.Width;
    s.height = target.Height;
    LogLine(L"copies in place");
    return true;
}

// Reads the last frame's timestamps if the GPU has them (never waits), then
// starts this frame's.
void StartTiming(IDirect3DDevice9* device)
{
    DeviceState& s = g_state;
    if (s.frequency == nullptr &&
        (FAILED(device->CreateQuery(D3DQUERYTYPE_TIMESTAMPFREQ, &s.frequency)) ||
            FAILED(device->CreateQuery(D3DQUERYTYPE_TIMESTAMP, &s.time_begin)) ||
            FAILED(device->CreateQuery(D3DQUERYTYPE_TIMESTAMP, &s.time_end))))
    {
        Drop(s.frequency);
        Drop(s.time_begin);
        Drop(s.time_end);
        return;
    }
    if (s.timing)
    {
        if (!s.timed) return;  // no water pass yet since the begin
        UINT64 frequency = 0, begin = 0, end = 0;
        if (s.frequency->GetData(&frequency, sizeof(frequency), 0) != S_OK || s.time_begin->GetData(&begin, sizeof(begin), 0) != S_OK ||
            s.time_end->GetData(&end, sizeof(end), 0) != S_OK)
            return;  // still in flight: measure a later frame
        if (frequency > 0 && end > begin)
        {
            s.gpu_ms += static_cast<double>(end - begin) * 1000.0 / static_cast<double>(frequency);
            if (++s.gpu_samples == 300)
            {
                wchar_t line[120];
                swprintf_s(line, L"debug: gpu %.3f ms a frame from the copies to the last water pass (300 frames)", s.gpu_ms / 300.0);
                LogLine(line);
                s.gpu_ms = 0;
                s.gpu_samples = 0;
            }
        }
    }
    s.frequency->Issue(D3DISSUE_END);
    s.time_begin->Issue(D3DISSUE_END);
    s.timing = true;
    s.timed = false;
}

struct QuadVertex
{
    float x, y, z, rhw;
    float u, v;
};

void Begin(IDirect3DDevice9* device)
{
    DeviceState& s = g_state;
    s.ready = false;
    if (!g_settings.enabled || s.failed) return;
    IDirect3DSurface9* target{};
    if (FAILED(device->GetRenderTarget(0, &target)) || target == nullptr) return;
    D3DSURFACE_DESC desc{};
    target->GetDesc(&desc);
    if (!PrepareShaders(device) || !PrepareTargets(device, desc))
    {
        target->Release();
        return;
    }
    if (s.noise == nullptr) s.noise = MakeNoise(device);
    IDirect3DSurface9* depth{};
    device->GetDepthStencilSurface(&depth);
    if (s.noise == nullptr || depth != s.depth_surface || FAILED(s.block->Capture()))
    {
        // The world is not drawing into the readable depth (fog off, or not yet).
        if (depth != nullptr) depth->Release();
        target->Release();
        ++g_skipped;
        return;
    }
    d3d_queue::SetExternalDraw(true);
    if (g_settings.debug >= 1) StartTiming(device);
    bool ok = SUCCEEDED(device->StretchRect(target, nullptr, s.colour_copy_surface, nullptr, D3DTEXF_NONE));
    D3DVIEWPORT9 viewport{};
    device->GetViewport(&viewport);
    if (ok)
    {
        // The depth can't be read while bound: draw it into the copy, unbound.
        device->SetDepthStencilSurface(nullptr);
        device->SetRenderTarget(0, s.depth_copy_surface);
        const D3DVIEWPORT9 full{0, 0, desc.Width, desc.Height, 0.0f, 1.0f};
        device->SetViewport(&full);
        device->SetVertexShader(nullptr);
        device->SetPixelShader(s.copy_ps);
        device->SetFVF(D3DFVF_XYZRHW | D3DFVF_TEX1);
        device->SetTexture(0, s.depth_texture);
        device->SetSamplerState(0, D3DSAMP_MINFILTER, D3DTEXF_POINT);
        device->SetSamplerState(0, D3DSAMP_MAGFILTER, D3DTEXF_POINT);
        device->SetSamplerState(0, D3DSAMP_MIPFILTER, D3DTEXF_NONE);
        device->SetSamplerState(0, D3DSAMP_ADDRESSU, D3DTADDRESS_CLAMP);
        device->SetSamplerState(0, D3DSAMP_ADDRESSV, D3DTADDRESS_CLAMP);
        device->SetSamplerState(0, D3DSAMP_SRGBTEXTURE, FALSE);
        device->SetRenderState(D3DRS_ZENABLE, FALSE);
        device->SetRenderState(D3DRS_ZWRITEENABLE, FALSE);
        device->SetRenderState(D3DRS_ALPHABLENDENABLE, FALSE);
        device->SetRenderState(D3DRS_ALPHATESTENABLE, FALSE);
        device->SetRenderState(D3DRS_STENCILENABLE, FALSE);
        device->SetRenderState(D3DRS_FOGENABLE, FALSE);
        device->SetRenderState(D3DRS_CULLMODE, D3DCULL_NONE);
        device->SetRenderState(D3DRS_COLORWRITEENABLE, 0xF);
        device->SetRenderState(D3DRS_SCISSORTESTENABLE, FALSE);
        device->SetRenderState(D3DRS_CLIPPLANEENABLE, 0);
        device->SetRenderState(D3DRS_SRGBWRITEENABLE, FALSE);
        const float w = static_cast<float>(desc.Width) - 0.5f, h = static_cast<float>(desc.Height) - 0.5f;
        const QuadVertex quad[4] = {{-0.5f, -0.5f, 0, 1, 0, 0}, {w, -0.5f, 0, 1, 1, 0}, {-0.5f, h, 0, 1, 0, 1}, {w, h, 0, 1, 1, 1}};
        ok = SUCCEEDED(device->DrawPrimitiveUP(D3DPT_TRIANGLESTRIP, 2, quad, sizeof(QuadVertex)));
        device->SetTexture(0, nullptr);
        device->SetRenderTarget(0, target);
        device->SetDepthStencilSurface(depth);
        device->SetViewport(&viewport);
    }
    s.block->Apply();
    d3d_queue::SetExternalDraw(false);
    depth->Release();
    target->Release();
    s.ready = ok;
    ++g_begun;
}

// out = rows of the inverse of the 4x4 whose rows are m[0..3] (clip = M p).
bool Invert(const float (*m)[4], float (*out)[4])
{
    const float* a = &m[0][0];
    float inv[16];
    inv[0] = a[5] * a[10] * a[15] - a[5] * a[11] * a[14] - a[9] * a[6] * a[15] + a[9] * a[7] * a[14] + a[13] * a[6] * a[11] - a[13] * a[7] * a[10];
    inv[4] = -a[4] * a[10] * a[15] + a[4] * a[11] * a[14] + a[8] * a[6] * a[15] - a[8] * a[7] * a[14] - a[12] * a[6] * a[11] + a[12] * a[7] * a[10];
    inv[8] = a[4] * a[9] * a[15] - a[4] * a[11] * a[13] - a[8] * a[5] * a[15] + a[8] * a[7] * a[13] + a[12] * a[5] * a[11] - a[12] * a[7] * a[9];
    inv[12] = -a[4] * a[9] * a[14] + a[4] * a[10] * a[13] + a[8] * a[5] * a[14] - a[8] * a[6] * a[13] - a[12] * a[5] * a[10] + a[12] * a[6] * a[9];
    inv[1] = -a[1] * a[10] * a[15] + a[1] * a[11] * a[14] + a[9] * a[2] * a[15] - a[9] * a[3] * a[14] - a[13] * a[2] * a[11] + a[13] * a[3] * a[10];
    inv[5] = a[0] * a[10] * a[15] - a[0] * a[11] * a[14] - a[8] * a[2] * a[15] + a[8] * a[3] * a[14] + a[12] * a[2] * a[11] - a[12] * a[3] * a[10];
    inv[9] = -a[0] * a[9] * a[15] + a[0] * a[11] * a[13] + a[8] * a[1] * a[15] - a[8] * a[3] * a[13] - a[12] * a[1] * a[11] + a[12] * a[3] * a[9];
    inv[13] = a[0] * a[9] * a[14] - a[0] * a[10] * a[13] - a[8] * a[1] * a[14] + a[8] * a[2] * a[13] + a[12] * a[1] * a[10] - a[12] * a[2] * a[9];
    inv[2] = a[1] * a[6] * a[15] - a[1] * a[7] * a[14] - a[5] * a[2] * a[15] + a[5] * a[3] * a[14] + a[13] * a[2] * a[7] - a[13] * a[3] * a[6];
    inv[6] = -a[0] * a[6] * a[15] + a[0] * a[7] * a[14] + a[4] * a[2] * a[15] - a[4] * a[3] * a[14] - a[12] * a[2] * a[7] + a[12] * a[3] * a[6];
    inv[10] = a[0] * a[5] * a[15] - a[0] * a[7] * a[13] - a[4] * a[1] * a[15] + a[4] * a[3] * a[13] + a[12] * a[1] * a[7] - a[12] * a[3] * a[5];
    inv[14] = -a[0] * a[5] * a[14] + a[0] * a[6] * a[13] + a[4] * a[1] * a[14] - a[4] * a[2] * a[13] - a[12] * a[1] * a[6] + a[12] * a[2] * a[5];
    inv[3] = -a[1] * a[6] * a[11] + a[1] * a[7] * a[10] + a[5] * a[2] * a[11] - a[5] * a[3] * a[10] - a[9] * a[2] * a[7] + a[9] * a[3] * a[6];
    inv[7] = a[0] * a[6] * a[11] - a[0] * a[7] * a[10] - a[4] * a[2] * a[11] + a[4] * a[3] * a[10] + a[8] * a[2] * a[7] - a[8] * a[3] * a[6];
    inv[11] = -a[0] * a[5] * a[11] + a[0] * a[7] * a[9] + a[4] * a[1] * a[11] - a[4] * a[3] * a[9] - a[8] * a[1] * a[7] + a[8] * a[3] * a[5];
    inv[15] = a[0] * a[5] * a[10] - a[0] * a[6] * a[9] - a[4] * a[1] * a[10] + a[4] * a[2] * a[9] + a[8] * a[1] * a[6] - a[8] * a[2] * a[5];
    const double det = static_cast<double>(a[0]) * inv[0] + static_cast<double>(a[1]) * inv[4] + static_cast<double>(a[2]) * inv[8] +
        static_cast<double>(a[3]) * inv[12];
    if (!std::isfinite(det) || std::fabs(det) < 1e-30) return false;
    const float k = static_cast<float>(1.0 / det);
    for (int i = 0; i < 16; ++i) out[i / 4][i % 4] = inv[i] * k;
    return true;
}

float g_rain{};
float g_fog[3]{0.5f, 0.5f, 0.5f};
float g_sun[3]{0.8f, 0.8f, 0.8f};
float g_toward_sun[3]{0.0f, 0.0f, -1.0f};
bool g_have_sun{};
std::uint32_t g_light_frame{};

void Drawn(IDirect3DDevice9* device, const d3d_queue::WaterDraw& draw)
{
    DeviceState& s = g_state;
    if (!s.ready || !g_settings.enabled) return;
    float game[22][4]{};
    if (FAILED(device->GetVertexShaderConstantF(0, &game[0][0], 22))) return;
    // Under the surface (the world's up is -z) the game's own underwater look stays.
    if (game[6][2] > game[21][2] - 2.0f) return;
    if (FAILED(s.block->Capture())) return;
    d3d_queue::SetExternalDraw(true);

    // The light, read from the game a few times a second (the worker reads game memory).
    if ((g_light_frame++ & 15U) == 0U)
    {
        g_rain = weather::RainNow();
        g_have_sun = weather::LightNow(g_fog, g_sun, g_toward_sun);
    }
    const Settings& set = g_settings;
    LARGE_INTEGER now{};
    QueryPerformanceCounter(&now);
    const float t = static_cast<float>(std::fmod(static_cast<double>(now.QuadPart - g_start.QuadPart) /
        static_cast<double>(g_frequency.QuadPart), 3600.0));
    // Daylight from the sky: night water gets dim foam and no caustics.
    const float sky = 0.3f * g_fog[0] + 0.59f * g_fog[1] + 0.11f * g_fog[2];
    const float day = std::clamp((sky - 0.12f) * 2.5f, 0.0f, 1.0f);
    const float sun_strength = std::clamp((0.3f * g_sun[0] + 0.59f * g_sun[1] + 0.11f * g_sun[2]) * 1.2f, 0.0f, 1.0f);
    float constants[28][4] = {
        {1.0f / static_cast<float>(s.width), 1.0f / static_cast<float>(s.height), t, g_rain},
        {set.clarity * 0.8f, 1.0f / 30.0f, 2600.0f, 1.0f / 1600.0f},
        {0.55f, 0.78f, 0.82f, 0.45f},
        {set.edge, set.foam, set.caustics, set.ripples},
        {0, 0, 0, 0},
        {0, 0, 0, 0},
        {9.0f, 40.0f, 35.0f, static_cast<float>(set.debug)},
        {0.5f * draw.proj11, 0.5f * draw.proj22, 0, 0},
        {0, 0, 0, 0},
        {0, 0, 0, 0},
        {set.debug == 2 ? 1.0f : 0.0f, set.debug == 3 ? 1.0f : 0.0f, set.debug == 4 ? 1.0f : 0.0f, set.debug == 5 ? 1.0f : 0.0f},
        {std::fmod(t * 0.006f, 1.0f), std::fmod(t * 0.004f, 1.0f), std::fmod(-t * 0.011f, 1.0f), std::fmod(t * 0.008f, 1.0f)},
        {std::fmod(t * 0.007f, 1.0f), std::fmod(t * 0.004f, 1.0f), std::fmod(-t * 0.005f, 1.0f), std::fmod(t * 0.008f, 1.0f)},
    };
    for (int k = 0; k < 3; ++k)
    {
        // Foam: a soft off-white lit like the world, never brighter than the sky.
        constants[4][k] = std::clamp(0.25f + g_fog[k] * 0.75f, 0.0f, 0.9f) * (0.45f + 0.55f * day);
        constants[5][k] = g_sun[k] * 0.22f * day * sun_strength;
    }

    device->SetVertexShader(s.surface_vs);
    if (!Invert(&game[2], &constants[13]))
    {
        s.block->Apply();
        d3d_queue::SetExternalDraw(false);
        return;
    }
    constants[17][0] = 1.0f / 190.0f;
    constants[17][1] = 1.0f / 61.0f;
    constants[17][2] = 1.0f / 260.0f;
    constants[17][3] = 1.0f / 190.0f;
    constants[18][0] = 1.0f / 38.0f;
    constants[18][1] = 1.0f / 26.0f;
    constants[18][2] = 1.0f / 64.0f;
    // Toward the sun, glints only with the sun up and clear air.
    const float sun_up = std::clamp((-g_toward_sun[2] - 0.05f) * 4.0f, 0.0f, 1.0f);
    constants[19][0] = g_toward_sun[0];
    constants[19][1] = g_toward_sun[1];
    constants[19][2] = g_toward_sun[2];
    constants[19][3] = g_have_sun ? 7.0f * sun_up * day * set.glints : 0.0f;
    constants[20][0] = std::fmod(t * 0.013f, 1.0f);
    constants[20][1] = std::fmod(t * 0.009f, 1.0f);
    constants[20][2] = std::fmod(-t * 0.011f, 1.0f);
    constants[20][3] = std::fmod(t * 0.015f, 1.0f);
    // The reflections' march: the game's transform forward, the water height, the reach.
    for (int row = 0; row < 4; ++row)
        for (int k = 0; k < 4; ++k) constants[21 + row][k] = game[2 + row][k];
    constants[25][3] = game[21][2];
    constants[26][0] = set.reflections;
    constants[26][1] = 6500.0f;
    constants[26][2] = 5000.0f;
    constants[26][3] = 1.0f / 2500.0f;
    constants[27][0] = set.debug == 6 ? 1.0f : 0.0f;
    device->SetPixelShaderConstantF(0, &constants[0][0], 28);
    IDirect3DBaseTexture9* const textures[3] = {s.depth_copy, s.colour_copy, s.noise};
    for (DWORD i = 0; i < 3; ++i)
    {
        device->SetTexture(i, textures[i]);
        const bool wrap = i == 2;
        device->SetSamplerState(i, D3DSAMP_ADDRESSU, wrap ? D3DTADDRESS_WRAP : D3DTADDRESS_CLAMP);
        device->SetSamplerState(i, D3DSAMP_ADDRESSV, wrap ? D3DTADDRESS_WRAP : D3DTADDRESS_CLAMP);
        // The noise is seen at grazing angles: anisotropic, or it streaks toward the horizon.
        device->SetSamplerState(i, D3DSAMP_MINFILTER, i == 0 ? D3DTEXF_POINT : wrap ? D3DTEXF_ANISOTROPIC : D3DTEXF_LINEAR);
        device->SetSamplerState(i, D3DSAMP_MAXANISOTROPY, wrap ? 8 : 1);
        device->SetSamplerState(i, D3DSAMP_MAGFILTER, i == 0 ? D3DTEXF_POINT : D3DTEXF_LINEAR);
        device->SetSamplerState(i, D3DSAMP_MIPFILTER, wrap ? D3DTEXF_LINEAR : D3DTEXF_NONE);
        device->SetSamplerState(i, D3DSAMP_SRGBTEXTURE, FALSE);
        device->SetSamplerState(i, D3DSAMP_MAXMIPLEVEL, 0);
    }
    for (DWORD i = 3; i < 8; ++i) device->SetTexture(i, nullptr);
    device->SetRenderState(D3DRS_ZENABLE, D3DZB_TRUE);
    device->SetRenderState(D3DRS_ZWRITEENABLE, FALSE);
    device->SetRenderState(D3DRS_ZFUNC, D3DCMP_LESSEQUAL);
    device->SetRenderState(D3DRS_ALPHABLENDENABLE, TRUE);
    device->SetRenderState(D3DRS_SEPARATEALPHABLENDENABLE, FALSE);
    device->SetRenderState(D3DRS_BLENDOP, D3DBLENDOP_ADD);
    device->SetRenderState(D3DRS_SRCBLEND, D3DBLEND_ONE);
    device->SetRenderState(D3DRS_DESTBLEND, D3DBLEND_INVSRCALPHA);
    device->SetRenderState(D3DRS_ALPHATESTENABLE, FALSE);
    device->SetRenderState(D3DRS_FOGENABLE, FALSE);
    device->SetRenderState(D3DRS_CULLMODE, D3DCULL_NONE);
    device->SetRenderState(D3DRS_COLORWRITEENABLE, D3DCOLORWRITEENABLE_RED | D3DCOLORWRITEENABLE_GREEN | D3DCOLORWRITEENABLE_BLUE);
    device->SetRenderState(D3DRS_SRGBWRITEENABLE, FALSE);
    device->SetRenderState(D3DRS_CLIPPLANEENABLE, 0);
    device->SetRenderState(D3DRS_DEPTHBIAS, 0);
    device->SetRenderState(D3DRS_SLOPESCALEDEPTHBIAS, 0);
    // Water is not ground: keep the weather's wet sheen and settled snow off
    // it (the bit the weather leaves figures alone by).
    device->SetRenderState(D3DRS_STENCILENABLE, TRUE);
    device->SetRenderState(D3DRS_TWOSIDEDSTENCILMODE, FALSE);
    // Not over figures (marked by d3d_queue while water is drawn): a swimmer's
    // legs keep the game's water, no foam or soft edge on them.
    device->SetRenderState(D3DRS_STENCILFUNC, D3DCMP_NOTEQUAL);
    device->SetRenderState(D3DRS_STENCILPASS, D3DSTENCILOP_REPLACE);
    device->SetRenderState(D3DRS_STENCILFAIL, D3DSTENCILOP_KEEP);
    device->SetRenderState(D3DRS_STENCILZFAIL, D3DSTENCILOP_KEEP);
    device->SetRenderState(D3DRS_STENCILREF, d3d_queue::kFigureStencil);
    device->SetRenderState(D3DRS_STENCILMASK, d3d_queue::kFigureStencil);
    device->SetRenderState(D3DRS_STENCILWRITEMASK, d3d_queue::kFigureStencil);
    auto draw_again = [&] {
        return draw.indexed ? device->DrawIndexedPrimitive(draw.type, draw.base, draw.minimum, draw.vertices, draw.start, draw.count)
                            : device->DrawPrimitive(draw.type, draw.start, draw.count);
    };
    // Reflections first (the main pass's soft edge and clear shallows then
    // show the bed through them), testing the figure bit without writing it.
    if (set.reflections > 0.001f)
    {
        device->SetPixelShader(s.reflect_ps);
        device->SetRenderState(D3DRS_STENCILPASS, D3DSTENCILOP_KEEP);
        draw_again();
        device->SetRenderState(D3DRS_STENCILPASS, D3DSTENCILOP_REPLACE);
    }
    device->SetPixelShader(s.water_ps);
    const HRESULT drawn = draw_again();
    if (s.timing && s.time_end != nullptr)
    {
        s.time_end->Issue(D3DISSUE_END);
        s.timed = true;
    }
    s.block->Apply();
    d3d_queue::SetExternalDraw(false);
    if (SUCCEEDED(drawn)) ++g_drawn;
    if (set.debug >= 1 && (g_drawn.load() % 600U) == 1U)
    {
        wchar_t line[200];
        swprintf_s(line, L"debug: camera %.0f %.0f %.0f, water height %.1f, rain %.2f, day %.2f, %u tris",
            game[6][0], game[6][1], game[6][2], game[21][2], g_rain, day, draw.count);
        LogLine(line);
    }
}

void __cdecl Handler(IDirect3DDevice9* device, int event, const d3d_queue::WaterDraw* draw)
{
    if (g_state.device != device)
    {
        FreeAll();
        g_state.failed = false;
        g_state.device = device;
    }
    if (event == d3d_queue::kWaterBegin) Begin(device);
    else if (draw != nullptr) Drawn(device, *draw);
}

void Status()
{
    const Settings& s = g_settings;
    char line[256];
    std::snprintf(line, sizeof(line),
        "Water effects %s: edge %.1f, reflections %.1f, clarity %.1f, foam %.1f, caustics %.1f, glints %.1f, rain rings %.1f. Drawn %u, frames %u, skipped %u.",
        s.enabled ? "on" : "off", s.edge, s.reflections, s.clarity, s.foam, s.caustics, s.glints, s.ripples, g_drawn.load(), g_begun.load(), g_skipped.load());
    chat::Print(line);
}

void Command(const std::string& arguments)
{
    std::istringstream words(arguments);
    std::string first, second;
    words >> first >> second;
    for (char& c : first) c = static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
    for (char& c : second) c = static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
    if (first.empty() || first == "status")
    {
        Status();
        return;
    }
    if (first == "reload")
    {
        g_reload = true;
        chat::Print("Water shader reloads on the next frame.");
        return;
    }
    if (first == "probe")
    {
        d3d_queue::ProbeWater(second.empty() ? 1 : std::clamp(std::atoi(second.c_str()), 1, 5));
        chat::Print("Water probe: the next frames' draws go to the log.");
        return;
    }
    bool ok = false;
    if (first == "on" || first == "off") ok = ApplySetting(g_settings, "enabled", first);
    else if (!second.empty()) ok = ApplySetting(g_settings, first, second);
    if (!ok)
    {
        chat::Print("Usage: /waterfx [on|off|status] or /waterfx <edge|reflections|clarity|foam|caustics|glints|ripples> <0..2>");
        return;
    }
    SaveSettings();
    Status();
}
}  // namespace

void OnReset()
{
    FreeDefault();
}

bool WantsDepth()
{
    return g_settings.enabled && d3d_queue::WaterDrawnLately();
}

bool Install(LogFunction log)
{
    g_log = log;
    QueryPerformanceFrequency(&g_frequency);
    QueryPerformanceCounter(&g_start);
    LoadSettings();
    if (!std::filesystem::exists(SettingsPath())) SaveSettings();
    d3d_queue::SetWaterHandler(&Handler);
    chat::Install(log);
    chat::RegisterCommand("waterfx", &Command);
    LogLine(g_settings.enabled ? L"installed (on)" : L"installed (off in btmod-water.txt)");
    return true;
}
}  // namespace btmod::water
