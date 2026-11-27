// The tree materials (see btmod/trees.h). One source in pieces (MSVC limits
// one literal to 16 KB), compiled per stage:
// TREE_VS (vs_3_0) and TREE_PS (ps_3_0). btmod-trees.hlsl beside
// game1127.dll replaces it when present (/treefx reload), for tuning.
#pragma once

namespace btmod::trees
{
inline constexpr char kTreeShader[] = R"HLSL(
#if defined(TREE_VS) || defined(LEAF_VS) || defined(BARK_VS)
// The wind, the same for every piece of a tree (trunk, fronds, leaves, far
// card), so they stay together: the tree leans downwind from its base, more
// with height, as gust fronts roll across the land (a wave along the wind,
// about 3000 units long, crossing at ~600 units a second), with a little sway
// of its own. In a storm (0..1) the lulls go deeper, the gusts harder and
// the crowns whip back and forth. Returns the offset; gust drives bob and flutter.
float3 TreeWind(float3 base, float3 wp, float3 up, float4 dir, float t, float phase, float amp, float storm, out float gust, out float h)
{
    float3 off = wp - base;
    h = max(dot(off, up), 0);
    float lift = h / 1000;
    float wave = sin(dot(base.xy, dir.xy) * 0.0021 - t * 1.3 + phase * 0.3);
    float front = saturate(wave * 0.5 + 0.5);
    gust = max(1 + (0.35 + 1.1 * front * front - 1) * dir.w, 0.05);
    // Fixed frequencies: the storm only changes how far trees move (scaling
    // time by the storm swept every phase whenever the storm eased, and the
    // trees thrashed).
    float sway = gust * (0.78 + 0.22 * sin(t * 0.9 + phase)) + (0.12 + 0.3 * storm) * sin(t * 1.7 + phase * 1.7);
    // Never more than about a quarter of the height (tall trees stay trees).
    float bend = clamp(amp * lift * lift * 1000 * sway, -0.27 * h, 0.27 * h);
    return dir.xyz * bend - up * (bend * bend / max(h * 2, 1));   // keep the trunk's length as it leans
}
#endif
)HLSL"
R"HLSL(
#ifdef TREE_VS
float4 W[4]       : register(c0);   // object -> world rows
float4 VP[4]      : register(c4);   // world -> clip rows
float4 Camera     : register(c8);   // xyz camera, w seconds
float4 Up         : register(c9);   // world up
float4 ObjUp      : register(c10);  // object-space up, w card-like geometry
float4 Crown      : register(c11);  // object-space crown centre, w horizontal radius
float4 Shape      : register(c12);  // vertical radius, lowest point along up, height, kind (1 leaves, 2 bark)
float4 Fog        : register(c13);  // start, end, density, mode (0 none, 1 exp, 2 exp2, 3 linear)
float4 Wind       : register(c14);  // range fog, sway amplitude, speed, flutter
float4 WindDir    : register(c15);  // xyz horizontal direction, w gustiness
float4 Source     : register(c16);  // vertex colour is diffuse, flat normals
float4 MatDiffuse : register(c17);
float4 Lights[12] : register(c18);  // 4 x (position+range, colour+on, attenuation)
float4 Extra      : register(c30);  // x: UV set of the stage-1 detail map, y: branch bob, z: storm 0..1
// The game's own fixed-function lighting, for bark: up to four directional
// lights (toward the light, colour) and the ambient term.
float4 DirLights[8] : register(c31);
float4 FFAmbient  : register(c39);  // emissive + material ambient x (global + lights' ambient); w normalise normals
float4 FFFlags    : register(c40);  // x ambient comes from the vertex colour (multiply by it)

struct VIn {
    float3 position : POSITION0;
    float3 normal : NORMAL0;
#ifdef VERTEX_COLOUR
    float4 colour : COLOR0;
#endif
    float2 uv : TEXCOORD0;
#ifdef SECOND_UV
    float2 uv1 : TEXCOORD1;
#endif
};
struct VOut {
    float4 position : POSITION;
    float4 uv : TEXCOORD0;      // xy base, zw detail map
    float4 crown : TEXCOORD1;   // world-space vector from crown centre in crown radii, w height fraction
    float4 world : TEXCOORD2;   // xyz world position, w fog factor
    float4 normal : TEXCOORD3;  // world vertex normal, w per-tree random
    float4 diffuse : TEXCOORD4;
    float3 local : TEXCOORD5;   // point lights
};
float Hash(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }

VOut main(VIn i) {
    VOut o;
    float3 p = i.position;
    float along = dot(p - Crown.xyz, ObjUp.xyz);
    float3 across = (p - Crown.xyz) - ObjUp.xyz * along;
    float3 q = across / max(Crown.w, 1) + ObjUp.xyz * (along / max(Shape.x, 1));
    float heightFraction = saturate((dot(p, ObjUp.xyz) - Shape.y) / max(Shape.z, 1));

    float3 base = W[3].xyz;
    float3 wp = p.x * W[0].xyz + p.y * W[1].xyz + p.z * W[2].xyz + base;
    float scale = max(length(W[0].xyz), 1e-4);
    float random = Hash(base.xy * 0.001);

    // Wind. Every draw of one tree (trunk, branches, leaves, far card) bends the
    // same way from the tree's origin, so the pieces stay together; only the
    // leaves add branch bob and flutter on top. Each tree has its own phase.
    float t = Camera.w * Wind.z;
    float3 off = wp - base;
    float phase = random * 6.2831853;
    float gust, h;
    wp += TreeWind(base, wp, Up.xyz, WindDir, t, phase, Wind.y, Extra.z, gust, h);
    if (Shape.w < 1.5) {
        float3 horiz = off - Up.xyz * dot(off, Up.xyz);
        float reach = saturate(length(horiz) / max(Crown.w * scale, 1));
        float bob = sin(t * 1.5 + phase * 2.3 + dot(wp.xy - base.xy, float2(0.004, 0.0035))) * Extra.y * reach * gust;
        wp += Up.xyz * bob + WindDir.xyz * (bob * 0.4);
        float flutter = sin(t * 3.6 + dot(wp, float3(0.011, 0.009, 0.007)) + phase) * Wind.w * heightFraction * gust;
        wp += (Up.xyz * 0.6 + WindDir.xyz) * flutter;
    }

    float3 crownWorld = q.x * W[0].xyz + q.y * W[1].xyz + q.z * W[2].xyz;
    crownWorld /= scale;
    float3 n = i.normal.x * W[0].xyz + i.normal.y * W[1].xyz + i.normal.z * W[2].xyz;
    n = normalize(n + 1e-6);

    float4 clip = mul(float4(wp, 1), float4x4(VP[0], VP[1], VP[2], VP[3]));
    o.position = clip;
#ifdef SECOND_UV
    o.uv = float4(i.uv, Extra.x > 0.5 ? i.uv1 : i.uv);
#else
    o.uv = i.uv.xyxy;
#endif
    o.crown = float4(crownWorld, heightFraction);

    // The game's fog, as the fixed-function pipeline would have applied it.
    float d = Wind.x > 0.5 ? distance(wp, Camera.xyz) : clip.w;
    float fog = 1;
    if (Fog.w > 2.5) fog = saturate((Fog.y - d) / max(Fog.y - Fog.x, 1));
    else if (Fog.w > 1.5) { float e = Fog.z * d; fog = exp(-e * e); }
    else if (Fog.w > 0.5) fog = exp(-Fog.z * d);
    o.world = float4(wp, fog);
    o.normal = float4(n, random);

#ifdef VERTEX_COLOUR
    o.diffuse = Source.x > 0.5 ? i.colour : MatDiffuse;
#else
    o.diffuse = MatDiffuse;
#endif

    // Point lights per vertex (torches, lamps), against the crown or the bark.
    float3 lightNormal = Shape.w < 1.5 || Source.y > 0.5 ? normalize(crownWorld + Up.xyz * 0.2 + 1e-5) : n;
    float3 local = 0;
    [unroll] for (int l = 0; l < 4; ++l) {
        float4 lp = Lights[l * 3], lc = Lights[l * 3 + 1], la = Lights[l * 3 + 2];
        if (lc.w > 0.5) {
            float3 v = lp.xyz - wp;
            float dist = length(v);
            float atten = dist < lp.w ? 1 / max(la.x + la.y * dist + la.z * dist * dist, 1e-3) : 0;
            float wrap = saturate((dot(lightNormal, v / max(dist, 1e-3)) + 0.6) / 1.6);
            local += lc.rgb * atten * wrap;
        }
    }
    o.local = local * o.diffuse.rgb;
    if (Shape.w > 1.5) {
        // Bark keeps the game's look: its fixed-function vertex lighting,
        // every light, normals as it would have them, clamped per vertex.
        float3 fn = i.normal.x * W[0].xyz + i.normal.y * W[1].xyz + i.normal.z * W[2].xyz;
        if (FFAmbient.w > 0.5) fn = normalize(fn + 1e-6);
        float3 lit = FFAmbient.rgb * (FFFlags.x > 0.5 ? o.diffuse.rgb : 1);
        [unroll] for (int k = 0; k < 4; ++k) lit += o.diffuse.rgb * DirLights[k * 2 + 1].rgb * max(dot(fn, DirLights[k * 2].xyz), 0);
        [unroll] for (int m = 0; m < 4; ++m) {
            float4 lp = Lights[m * 3], lc = Lights[m * 3 + 1], la = Lights[m * 3 + 2];
            if (lc.w > 0.5) {
                float3 v = lp.xyz - wp;
                float dist = length(v);
                float atten = dist < lp.w ? 1 / max(la.x + la.y * dist + la.z * dist * dist, 1e-3) : 0;
                lit += o.diffuse.rgb * lc.rgb * atten * max(dot(fn, v / max(dist, 1e-3)), 0);
            }
        }
        o.local = saturate(lit);
    }
    return o;
}
#endif

)HLSL"
R"HLSL(#ifdef LEAF_VS
// The game's Atlantis (SpeedTree) leaf shader: the same maths, plus the same
// wind as the trunk (TREE_VS) so the leaves stay on their branches, and what
// LEAF_PS needs to light the leaves as a round crown.
float4 C[200]     : register(c0);   // the game's: c0-c3 WVP, c4[] corners, c71-c74 light and fog, c76[] clusters
float4 LW[4]      : register(c200); // object -> world rows
float4 LVP[4]     : register(c204); // world -> clip rows
float4 LTime      : register(c208); // w seconds
float4 LWind      : register(c209); // y sway amplitude, z speed, w flutter
float4 LWindDir   : register(c210); // xyz direction, w gustiness
float4 LExtra     : register(c211); // y branch bob, z storm
float4 LWindVP[4]  : register(c216); // world wind delta through that same WVP
float4 LBaseWvp[4] : register(c212); // the game's per-draw WVP, as row vectors

struct LIn {
    float4 position : POSITION0;
    float3 normal : NORMAL0;
    float4 colour : COLOR0;
    float2 uv : TEXCOORD0;
};
struct LOut {
    float4 position : POSITION;
    float2 uv : TEXCOORD0;
    float4 world : TEXCOORD1;    // xyz world position, w fog factor
    float4 normal : TEXCOORD2;   // crown normal, w per-tree random
    float4 diffuse : COLOR0;     // fixed-function leaf lighting / alpha input
    float2 shape : TEXCOORD4;    // x how far out from the trunk (0..1), y height fraction
    float fog : FOG;             // fixed-function fog factor, as in the client draw
};
float LHash(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }

LOut main(LIn i) {
    LOut o;
    float4 r0 = float4(i.position.x, -i.position.y, -i.position.z, 1);
    // SpeedTree stores these as normalized indices. Far-card LOD vertices can
    // land exactly on 1 after conversion; never let one address the first
    // register of the next constant table.
    int cornerIndex = (int)(i.colour.z * 64.0);
    cornerIndex = min(max(cornerIndex, 0), 63);
    int clusterIndex = (int)(i.colour.x * 64.0);
    clusterIndex = min(max(clusterIndex, 0), 63);
    float4 corner = C[4 + cornerIndex];
    corner.yz = -corner.yz;
    r0 += corner;
    float4 cluster = C[76 + clusterIndex];
    r0.xyz = r0.xyz * cluster.w + cluster.xyz;
    float light = max(dot(i.normal, C[71].xyz), i.colour.w);
    o.diffuse = light * C[73] + C[72];
    o.uv = i.uv;
    float fog = saturate(1 - (dot(r0, C[2]) - C[74].x) / C[74].z);

    float3 up = float3(0, 0, -1);
    float3 base = LW[3].xyz;
    float3 staticWp = r0.x * LW[0].xyz + r0.y * LW[1].xyz + r0.z * LW[2].xyz + base;
    float3 wp = staticWp;
    float random = LHash(base.xy * 0.001);
    float3 off = wp - base;
    float h = max(dot(off, up), 0);
    float3 horiz = off - up * dot(off, up);
    float spread = length(horiz);
    // A round crown: out from the trunk and up; the inside is shaded.
    float reach = saturate(spread / (h * 0.55 + 60));
    o.normal = float4(normalize(horiz / (spread + 1) * (0.35 + reach) + up * 0.45 + 1e-5), random);
    o.shape = float2(reach, saturate(h / 1400));

    float t = LTime.w * LWind.z;
    float phase = random * 6.2831853;
    float gust, h2;
    // Atlantis leaf cards are alpha-tested and depth-unsorted. Move the whole
    // crown as one rigid unit: independent cluster offsets change the cards'
    // depth order and make overlapping cut-outs pop in and out. LExtra.y is
    // deliberately zero for this path; bark/classic parts may still use the
    // user-configured branch bob.
    float3 leafAnchor = base + up * 700;
    wp += TreeWind(base, leafAnchor, up, LWindDir, t, phase, LWind.y, LExtra.z, gust, h2);
    float bob = sin(t * 1.5 + phase * 2.3) * LExtra.y * gust;
    wp += up * bob + LWindDir.xyz * (bob * 0.4);
    float flutter = sin(t * 3.6 + phase) * LWind.w * 0.5 * gust;
    wp += (up * 0.6 + LWindDir.xyz) * flutter;
    o.world = float4(wp, fog);
    o.fog = fog;
    // Keep the un-winded position exactly on the game's LOD/draw transform;
    // the world-space wind delta is converted into that same draw transform.
    float4 staticClip = mul(float4(r0.xyz, 1), float4x4(LBaseWvp[0], LBaseWvp[1], LBaseWvp[2], LBaseWvp[3]));
    // The game WVP contains the Atlantis camera-facing billboard transform.
    // Apply the world-space wind through the same per-draw transform; using a
    // plain view-projection here makes far cards use a second coordinate system
    // and flash when the view crosses a billboard angle.
    float4 windClip = mul(float4(wp - staticWp, 0), float4x4(LWindVP[0], LWindVP[1], LWindVP[2], LWindVP[3]));
    o.position = staticClip + windClip;
    return o;
}
#endif

)HLSL"
R"HLSL(#ifdef LEAF_PS
sampler2D Leaves : register(s0);
float4 LSun      : register(c0);   // toward the sun, w present
float4 LSunCol   : register(c1);   // the game's leaf light colour, w translucency
float4 LAmbient  : register(c2);   // the game's leaf ambient, w wrap
float4 LEye      : register(c3);   // camera
float4 LFog      : register(c4);   // fog colour, w fog on
float4 LParams   : register(c5);   // alpha threshold, soft edges, crown shade, crown lighting mix
float4 LVariety  : register(c6);   // hue, brightness, saturation spread, debug view
float4 LTex      : register(c7);   // texture width, height, unused, wetness
float4 LSnow     : register(c8);   // x snow lying on the crown (0..1)

float LLuma(float3 c) { return dot(c, float3(0.299, 0.587, 0.114)); }

float4 main(float2 uv : TEXCOORD0, float4 world : TEXCOORD1, float4 crown : TEXCOORD2, float4 diffuse : COLOR0,
            float2 shape : TEXCOORD4) : COLOR {
    // Atlantis uses the fixed-function sampler for both colour and alpha.
    // Keep that exact implicit screen-space LOD: forcing an alpha mip from
    // world distance changes the binary alpha-test silhouette as a billboard
    // turns, which is the source of the angle-dependent leaf flashes.
    float4 tex = tex2D(Leaves, uv);
    float alpha = tex.a * saturate(diffuse.a);
    float3 albedo = tex.rgb;
    float random = crown.w;
    float r2 = frac(random * 7.31), r3 = frac(random * 13.7);
    float shift = (r2 - 0.5) * 2 * LVariety.x;   // a little toward yellow-green or deep green, per tree
    albedo *= lerp(1, shift > 0 ? float3(1.08, 1.05, 0.82) : float3(0.92, 1.0, 0.94), abs(shift));
    albedo = lerp(LLuma(albedo), albedo, 1 + (r3 - 0.5) * 2 * LVariety.z);
    albedo *= 1 + (random - 0.5) * 2 * LVariety.y;

    float3 up = float3(0, 0, -1);
    // Keep leaf lighting in world space.  Adding the camera vector here makes
    // every crown change its normal, and therefore its brightness, when the
    // camera turns even though the tree and the sun have not moved.  That is
    // especially visible on distant Atlantis cards, where one changed pixel
    // can make a whole cut-out appear to flash.
    float3 n = normalize(crown.xyz);
    float3 L = LSun.xyz;
    float wrap = LAmbient.w;
    float ndl = saturate((dot(n, L) + wrap) / (1 + wrap));
    float inner = lerp(1 - LParams.z, 1, saturate(shape.x * 1.3));           // inside the crown
    inner *= lerp(0.85, 1, saturate(shape.y * 2 + 0.2));                     // the underside
    // The game's own light for the leaf (its baked shade included), shaped by
    // the crown: the sunny side and the outside brighter, the inside and the
    // side away from the sun darker, the same on average.
    float sunny = LSun.w > 0 ? 0.5 + 0.5 * ndl : 0.8;
    float shape_light = clamp(sunny * inner / 0.6, 0.55, 1.6);   // about 1 on average over a crown
    // Wet in the rain: darker, with a soft sheen.
    float wet = LTex.w;
    albedo *= lerp(1, 0.78, wet);
    float3 lit = albedo * diffuse.rgb * shape_light;
    if (LSun.w > 0) {
        float3 hv = normalize(L + up);
        lit += LSunCol.rgb * pow(saturate(dot(n, hv)), 24) * 0.2 * wet * inner;   // only wet leaves shine
    }
    if (LSun.w > 0) {
        // Sunlight through the leaves: stable world-space back-lighting.  A
        // view-dependent term here makes all cards brighten/darken together as
        // the camera rotates, which reads as a flash rather than translucency.
        float through = saturate(dot(-n, L));
        lit += albedo * float3(1.1, 1.15, 0.55) * LSunCol.rgb * through * (0.35 + 0.65 * shape.x) * LSunCol.w * (1 - 0.6 * wet);
    }
    float3 colour = lerp(albedo * diffuse.rgb, lit, LParams.w);
    if (LSnow.x > 0.01) {
        // Snow on the tops of the crown, broken up by the leaf artwork, lit by
        // the same light as the leaves so it is not a glowing cap.
        float top = saturate((dot(n, up) - 0.15) * 2.2) * lerp(0.6, 1, shape.y);
        float grain = saturate(LLuma(tex.rgb) * 2.5 + 0.2);
        float cover = saturate(top * grain * LSnow.x * 1.3);
        float3 snowLit = float3(0.92, 0.95, 1.0) * saturate(diffuse.rgb * 1.35) * lerp(0.85, 1.1, inner);
        colour = lerp(colour, snowLit, cover);
    }
    if (LVariety.w > 0.5) colour = LVariety.w < 1.5 ? n * 0.5 + 0.5 : LVariety.w < 2.5 ? inner : frac(random * float3(1, 7.31, 13.7));
    if (LFog.w > 0) colour = lerp(LFog.rgb, colour, world.w);
    float outAlpha = alpha;
    if (LParams.y > 0.5) {
        float edge = max(fwidth(alpha), 1e-3);
        outAlpha = saturate((alpha - LParams.x) / edge + 0.5);
    }
    return float4(colour, outAlpha);
}
#endif

)HLSL"
R"HLSL(#ifdef BARK_VS
// Bark and other solid tree parts: the game's fixed-function vertex stage
// (lighting with every light, fog) plus the wind, in vs_2_0, so the game's
// own texture stages, blending and later passes stay exactly as they were.
float4 W[4]       : register(c0);
float4 VP[4]      : register(c4);
float4 Camera     : register(c8);   // xyz camera, w seconds
float4 Up         : register(c9);
float4 Fog        : register(c13);  // start, end, density, mode
float4 Wind       : register(c14);  // range fog, sway amplitude, speed
float4 WindDir    : register(c15);
float4 Source     : register(c16);  // x vertex colour is diffuse
float4 MatDiffuse : register(c17);
float4 Lights[12] : register(c18);
float4 Extra      : register(c30);  // w: wetness darkening (1 dry)
float4 DirLights[8] : register(c31);
float4 FFAmbient  : register(c39);  // w normalise normals
float4 FFFlags    : register(c40);  // x ambient from the vertex colour

struct BIn {
    float3 position : POSITION0;
    float3 normal : NORMAL0;
#ifdef VERTEX_COLOUR
    float4 colour : COLOR0;
#endif
    float2 uv : TEXCOORD0;
#ifdef SECOND_UV
    float2 uv1 : TEXCOORD1;
#endif
};
struct BOut {
    float4 position : POSITION;
    float4 diffuse : COLOR0;
    float2 uv0 : TEXCOORD0;
    float2 uv1 : TEXCOORD1;
    float fog : FOG;
};
float BHash(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }

BOut main(BIn i) {
    BOut o;
    float3 base = W[3].xyz;
    float3 wp = i.position.x * W[0].xyz + i.position.y * W[1].xyz + i.position.z * W[2].xyz + base;
    float3 still = wp;
#ifdef GRASS
    // Grass: one batch of blade cards for a whole block of ground. The tops
    // (texture v near 0) sway, the roots stay; gust fronts roll across the
    // field like the trees' (Wind.y = sway in units at the top).
    float t = Camera.w;
    float top = saturate(1 - i.uv.y);
    float ph = dot(wp.xy, float2(0.0023, 0.0019));
    float front = saturate(sin(dot(wp.xy, WindDir.xy) * 0.0021 - t * 1.3) * 0.5 + 0.5);
    float gust = max(1 + (0.35 + 1.1 * front * front - 1) * WindDir.w, 0.05);
    float sway = gust * (0.55 + 0.25 * sin(t * 1.6 + ph)) + 0.2 * sin(t * 3.1 + ph * 2.7);
    wp += (WindDir.xyz * sway - Up.xyz * 0.15 * abs(sway)) * Wind.y * top * top;
#else
    float phase = BHash(base.xy * 0.001) * 6.2831853;
    float gust, h;
    wp += TreeWind(base, wp, Up.xyz, WindDir, Camera.w * Wind.z, phase, Wind.y, Extra.z, gust, h);
#endif

#ifdef VERTEX_COLOUR
    float4 mat = Source.x > 0.5 ? i.colour : MatDiffuse;
    float3 ambSource = FFFlags.x > 0.5 ? i.colour.rgb : 1;
#else
    float4 mat = MatDiffuse;
    float3 ambSource = 1;
#endif
    float3 n = i.normal.x * W[0].xyz + i.normal.y * W[1].xyz + i.normal.z * W[2].xyz;
    if (FFAmbient.w > 0.5) n = normalize(n + 1e-6);
    float3 lit = FFAmbient.rgb * ambSource;
    for (int k = 0; k < 4; ++k) lit += mat.rgb * DirLights[k * 2 + 1].rgb * max(dot(n, DirLights[k * 2].xyz), 0);
    for (int m = 0; m < 4; ++m) {
        float4 lp = Lights[m * 3], lc = Lights[m * 3 + 1], la = Lights[m * 3 + 2];
        float3 v = lp.xyz - still;
        float dist = length(v);
        float atten = dist < lp.w ? 1 / max(la.x + la.y * dist + la.z * dist * dist, 1e-3) : 0;
        lit += mat.rgb * lc.rgb * lc.w * atten * max(dot(n, v / max(dist, 1e-3)), 0);
    }
    o.diffuse = float4(saturate(lit) * Extra.w, mat.a);

    float4 clip = mul(float4(wp, 1), float4x4(VP[0], VP[1], VP[2], VP[3]));
    o.position = clip;
    o.uv0 = i.uv;
#ifdef SECOND_UV
    o.uv1 = i.uv1;
#else
    o.uv1 = i.uv;
#endif
    float d = Wind.x > 0.5 ? distance(wp, Camera.xyz) : clip.w;
    float fog = 1;
    if (Fog.w > 2.5) fog = saturate((Fog.y - d) / max(Fog.y - Fog.x, 1));
    else if (Fog.w > 1.5) { float e = Fog.z * d; fog = exp(-e * e); }
    else if (Fog.w > 0.5) fog = exp(-Fog.z * d);
    o.fog = fog;
    return o;
}
#endif
)HLSL"
R"HLSL(#ifdef TREE_PS
sampler2D Albedo : register(s0);
sampler2D Detail : register(s1);
float4 Sun       : register(c0);   // direction toward the sun, w present
float4 SunColour : register(c1);   // rgb, w translucency
float4 Ambient   : register(c2);   // rgb, w wrap
float4 Emissive  : register(c3);   // rgb, w occlusion strength
float4 Eye       : register(c4);   // camera, w seconds
float4 UpKind    : register(c5);   // up, w kind (1 leaves, 2 bark)
float4 FogColour : register(c6);   // rgb, w fog enabled
float4 Texture   : register(c7);   // width, height, soft edges, cut-out threshold
float4 Variation : register(c8);   // hue, brightness, saturation spread, relief strength
float4 Grade     : register(c9);   // saturation, contrast, coverage keep, edge-on fade
float4 Flags     : register(c10);  // card-like, flat normals, crown weight, debug view
float4 Sky       : register(c11);  // sky tint, w ground bounce
float4 Look      : register(c12);  // sheen, crown roundness, trunk height, exposure
float4 DetailMap : register(c13);  // x: stage-1 detail colour multiplier, y: alpha multiplier (0 = alpha passes through), z: wetness, w: bark normal scale

float Luma(float3 c) { return dot(c, float3(0.299, 0.587, 0.114)); }

float4 main(float4 uvs : TEXCOORD0, float4 crown : TEXCOORD1, float4 world : TEXCOORD2, float4 vnormal : TEXCOORD3,
            float4 diffuse : TEXCOORD4, float3 local : TEXCOORD5) : COLOR {
    float2 uv = uvs.xy;
    float4 tex = tex2D(Albedo, uv);
    float3 V = normalize(Eye.xyz - world.xyz);
    float3 up = UpKind.xyz;
    bool leaves = UpKind.w < 1.5;

    // ---- coverage ----
    float2 texel = uv * Texture.xy;
    float lod = log2(max(max(length(ddx(texel)), length(ddy(texel))), 1e-4));
    float alpha = tex.a * diffuse.a;
    if (DetailMap.y > 0) alpha = saturate(alpha * tex2D(Detail, uvs.zw).a * DetailMap.y);
    if (leaves) alpha *= 1 + max(lod, 0) * Grade.z;   // mips average leaves away; keep canopies full
    float3 dpx = ddx(world.xyz), dpy = ddy(world.xyz);
    float3 geometric = normalize(cross(dpx, dpy) + 1e-7);
    if (leaves && Grade.w > 0) alpha *= smoothstep(Grade.w * 0.35, Grade.w, abs(dot(geometric, V)));   // cards seen edge-on

    // ---- albedo ----
    float3 albedo = tex.rgb;
    if (DetailMap.x > 0) albedo = saturate(albedo * tex2D(Detail, uvs.zw).rgb * DetailMap.x);
    float random = vnormal.w;
    float r2 = frac(random * 7.31), r3 = frac(random * 13.7);
    if (leaves) {
        float shift = (r2 - 0.5) * 2 * Variation.x;   // a little toward gold or blue-green, per tree
        albedo *= lerp(1, shift > 0 ? float3(1.10, 1.03, 0.78) : float3(0.90, 1.0, 1.06), abs(shift));
        float g0 = Luma(albedo);
        albedo = lerp(g0, albedo, 1 + (r3 - 0.5) * 2 * Variation.z);
    }
    albedo *= 1 + (random - 0.5) * 2 * Variation.y * (leaves ? 1 : 0.5);
    float grey = Luma(albedo);
    albedo = saturate(lerp(grey, albedo, Grade.x));
    albedo = saturate((albedo - 0.5) * Grade.y + 0.5) * Look.w;
    albedo *= lerp(1, leaves ? 0.78 : 0.62, DetailMap.z);   // wet in the rain

    // ---- normal ----
    float3 n = normalize(vnormal.xyz);
    if (dot(n, V) < 0) n = -n;                         // two-sided: light the side we see
    float r = length(crown.xyz);
    if (leaves) {
        // Leaves are lit as one round canopy that bulges toward the viewer.
        float bulge = sqrt(saturate(1 - r * r)) * (Flags.x > 0.5 ? 1.0 : 0.55) * Look.y;
        float3 crownNormal = normalize(crown.xyz + V * bulge + up * 0.12 + 1e-5);
        float trunk = Flags.y > 0.5 ? 1 : smoothstep(Look.z * 0.6, Look.z * 1.4, crown.w);
        n = normalize(lerp(n, crownNormal, Flags.z * trunk));
    }
    // Relief from the artwork: brighter texels stand out (leaf clumps, bark ridges).
    float2 offset = max(abs(ddx(uv)) + abs(ddy(uv)), 1 / Texture.xy);
    float hC = Luma(tex.rgb) * (leaves ? tex.a : 1);
    float4 tU = tex2D(Albedo, uv + float2(offset.x, 0)), tV = tex2D(Albedo, uv + float2(0, offset.y));
    float hU = Luma(tU.rgb) * (leaves ? tU.a : 1), hV = Luma(tV.rgb) * (leaves ? tV.a : 1);
    float2 duvx = ddx(uv), duvy = ddy(uv);
    float3 perpx = cross(geometric, dpx), perpy = cross(dpy, geometric);
    float3 T = perpy * duvx.x + perpx * duvy.x, B = perpy * duvx.y + perpx * duvy.y;
    float invmax = rsqrt(max(max(dot(T, T), dot(B, B)), 1e-20));
    float fade = saturate(1.5 - lod * 0.25);
    n = normalize(n - Variation.w * (leaves ? 1 : 0.4) * fade * ((hU - hC) * T + (hV - hC) * B) * invmax * 4);

    // ---- light ----
    float3 L = Sun.xyz;
    float wrap = leaves ? Ambient.w : 0;   // bark has real normals: lit as the game lights it
    // Bark as the game lights it: its normals are not renormalised under the
    // tree's scale, so the fixed-function light saturates (DetailMap.w).
    float ndl = leaves ? saturate((dot(n, L) + wrap) / (1 + wrap)) : saturate(dot(n, L) * DetailMap.w);
    // The side of the crown turned from the sun sits in the crown's own shade.
    float selfShade = leaves ? lerp(0.62, 1, saturate(dot(normalize(crown.xyz + 1e-5), L) * 0.7 + 0.55)) : 1;
    float occlusion = 1;
    if (leaves) {
        occlusion = lerp(1 - Emissive.w, 1, saturate(r * 1.1 - 0.05));        // inside the crown
        occlusion *= lerp(0.8, 1, saturate(crown.w * 1.6 + 0.1));           // underside
        occlusion *= lerp(0.88, 1, saturate(hC * 2.2));                       // gaps between clumps
    } else {
        occlusion = lerp(0.9, 1, saturate(crown.w * 3));                    // trunk base, lightly
    }
    float hemi = saturate(dot(n, up) * 0.5 + 0.5);
    float3 ambient = leaves ? Ambient.rgb * lerp(Sky.w * float3(0.85, 0.95, 0.75), Sky.rgb, hemi) : Ambient.rgb;

    float3 sun = Sun.w > 0 ? SunColour.rgb * diffuse.rgb * ndl * selfShade : 0;
    float3 lighting = Emissive.rgb + ambient * occlusion + sun * lerp(0.85, 1, occlusion) + local;
    if (!leaves) lighting = min(lighting, 1);   // vertex lighting clamps
    float3 colour = albedo * lighting;

    if (leaves && Sun.w > 0) {
        // Sunlight through the leaves: strongest looking toward the sun; thin outer foliage glows.
        float through = pow(saturate(dot(-V, L)), 3) * 0.7 + saturate(dot(-n, L)) * 0.3;
        float thin = saturate(0.35 + r * 0.75) * lerp(1, 0.75, saturate(tex.a));
        colour += albedo * float3(1.05, 1.15, 0.55) * SunColour.rgb * through * thin * SunColour.w;
        float3 hv = normalize(L + V);
        colour += SunColour.rgb * pow(saturate(dot(n, hv)), 18) * Look.x * occlusion;
    }

    // Bark: exactly the game's texture stages (texture x its vertex light,
    // clamped, then x the detail map, clamped), only darker when wet.
    if (!leaves) {
        float3 stage = saturate(tex.rgb * local);
        if (DetailMap.x > 0) stage = saturate(stage * tex2D(Detail, uvs.zw).rgb * DetailMap.x);
        colour = stage * lerp(1, 0.62, DetailMap.z);
    }
    if (Flags.w > 0.5) {
        if (Flags.w < 1.5) colour = n * 0.5 + 0.5;
        else if (Flags.w < 2.5) colour = occlusion * selfShade;
        else if (Flags.w > 3.5) colour = lighting * 0.5;
        else colour = frac(random * float3(1, 7.31, 13.7));
    }
    if (FogColour.w > 0) colour = lerp(FogColour.rgb, colour, saturate(world.w));

    float outAlpha = alpha;
    if (Texture.z > 0.5) {
        // Soft cut-out: a one-pixel anti-aliased edge at the game's threshold, opaque inside.
        float edge = max(fwidth(alpha), 1e-3);
        outAlpha = saturate((alpha - Texture.w) / edge + 0.5);
    }
    return float4(colour, outAlpha);
}
#endif
)HLSL";
}  // namespace btmod::trees
