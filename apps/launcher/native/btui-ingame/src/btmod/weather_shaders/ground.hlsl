sampler depth_map : register(s0);
sampler noise_map : register(s1);
float4 proj : register(c0);      // 1/_11, 1/_22, _33, _43
float4 right : register(c1);     // view right in the world, texel width
float4 up : register(c2);        // view up, texel height
float4 fwd : register(c3);       // view forward, the far plane
float4 world_up : register(c4);  // world up, wetness
float4 sky : register(c5);       // sheen colour
float4 axis1 : register(c6);     // horizontal axes
float4 axis2 : register(c7);
float4 eye : register(c8);
float4 sun : register(c9);       // toward the sun, glint strength
float4 sun_colour : register(c10);
float4 rain : register(c11);     // time, splashes 0..1, dry radius (under a roof)
float4 snow : register(c12);     // settled snow colour, how much has settled
float4 roof : register(c13);     // roof map: corner x, y, 1 / size, on
sampler roof_map : register(s5);  // heights (-z) of the first thing above each cell
#if FAST_SNOW
float4 snow_wind : register(c21); // where the settled snow blew toward (world), times how hard
#endif
sampler figure_map : register(s2); // white where snow may lie, black on figures
sampler light_low : register(s3);  // the frame before snow, 1/16 size: its light and shadow
sampler light_ref : register(s4);  // the same, 1/64 size: what is normal around here
#if !SNOW
float Splash(float2 g, float t0)
{
    // One splash per cell at a time: a bright dot, then a ring spreading.
    float2 cell = floor(g);
    float2 l = frac(g);
    float h = frac(sin(dot(cell, float2(127.1, 311.7))) * 43758.5453);
    float t = frac(t0 + h);
    float2 c = float2(0.2 + 0.6 * frac(h * 13.7), 0.2 + 0.6 * frac(h * 71.3));
    float d = length(l - c);
    float r = 0.03 + t * 0.2;
    float ring = saturate(1 - abs(d - r) / 0.022) * (1 - t) * (1 - t);
    float dot0 = saturate(1 - d / 0.045) * saturate(1 - t / 0.12);
    return (ring * 0.7 + dot0) * step(frac(h * 5.3), rain.y);
}
#endif
float3 Offset(float2 uv, float z)
{
    // z - _33 is negative in front of the far plane (_43 is too).
    float vz = proj.w / min(z - proj.z, -0.000001);
    float2 ndc = float2(uv.x * 2 - 1, 1 - uv.y * 2);
    return right.xyz * (ndc.x * vz * proj.x) + up.xyz * (ndc.y * vz * proj.y) + fwd.xyz * vz;
}
#if SNOW_HAZE
sampler shaft_map : register(s6);
float4 shaft_right : register(c18);
float4 shaft_up : register(c19);
float4 shaft_forward : register(c20);
float4 haze_banks : register(c16); // floor density, height falloff, noise strength, shaft gain
float4 haze_drift : register(c17);
float4 haze_colour : register(c14); // colour and extinction per unit
float4 haze_sun : register(c15);    // sun glow RGB and scene brightness
// rgb is the premultiplied light added by haze, alpha the scene transmittance.
float4 Haze(float2 uv, float z, out float3 ray, out float dist)
{
    float2 screen = float2(uv.x * 2 - 1, 1 - uv.y * 2) * proj.xy;
    ray = right.xyz * screen.x + up.xyz * screen.y + fwd.xyz;
    bool sky_pixel = z >= 0.999999;
    float vz = sky_pixel ? fwd.w : min(proj.w / (z - proj.z), fwd.w);
    dist = length(ray) * vz;
    float travel = max(dist - 380, 0);
    // Under cover (a building, a passage, a covered walkway) there is no storm
    // haze, seen from outside or from inside: only the open part of the ray
    // hazes. Its share under a roof from four points along it, out to where
    // the roof map ends (as settled snow below: cover 150+ units above).
    float3 dir = normalize(ray);
    // The samples stop 120 units short of the pixel: the map's 80-unit cells
    // blur a building's cover a little way out, onto the air before its walls.
    // Those last units count only when the last sample is under cover too.
    float reach = max(min(dist, 2400) - 500, 0);
    float covered = 0, last = 0;
    [unroll] for (int r = 0; r < 4; ++r)
    {
        float3 q = eye.xyz + dir * (380 + reach * (r * 0.25 + 0.125));
        float2 m = (q.xy - roof.xy) * roof.z;
        float on = (m.x > 0 && m.x < 1 && m.y > 0 && m.y < 1) ? 1 : 0;
        last = saturate((tex2Dlod(roof_map, float4(m, 0, 0)).r - 150 + q.z) * 0.025) * on;
        covered += last;
    }
    float open = travel > 0 ? saturate(1 - (covered * 0.25 * reach + last * 120) * roof.w / travel) : 1;
    travel *= open;
    float optical_depth = haze_colour.w * travel;
    if (haze_banks.x > 0)
    {
        float k = haze_banks.y * dot(normalize(ray), world_up.xyz) * travel;
        float spread = abs(k) > 0.001 ? (1 - exp(-k)) / k : 1 - 0.5 * k;
        float banks = haze_banks.x * exp(-haze_banks.y * 200) * travel * spread;
#if !LOW
        float3 sample_pos = eye.xyz + ray * vz * 0.6;
        float2 coord = float2(dot(sample_pos, axis1.xyz), dot(sample_pos, axis2.xyz)) / 4200;
        float noise = tex2D(noise_map, coord + haze_drift.xy).a * 0.65 + tex2D(noise_map, coord * 2.7 + haze_drift.zw).a * 0.35;
        banks *= lerp(1, saturate(noise * 2.2 - 0.45) * 1.8, haze_banks.z);
#endif
        optical_depth += banks;
    }
    float t = exp(-optical_depth);
    t *= sky_pixel ? 1 : 1 - smoothstep(fwd.w * 0.85, fwd.w * 0.99, dist);

    float toward = saturate(dot(normalize(ray), sun.xyz));
    float t2 = toward * toward;
    float t4 = t2 * t2;
    float t8 = t4 * t4;
    float glow = (t8 * t8 * t8) * 0.7 + t4 * 0.3;
    float3 colour = min(haze_colour.rgb + haze_sun.rgb * glow, 0.94) * (1 - t);
    [branch] if (haze_banks.w > 0)
    {
        float2 projected = float2(dot(ray, shaft_right.xyz) * shaft_right.w, dot(ray, shaft_up.xyz) * shaft_up.w);
        float2 sample_uv = 0.5 + projected / max(0.001, dot(ray, shaft_forward.xyz));
        // Fade the rays out over haze that is already near white (0.6, as
        // kShaftKnee in weather_win.cpp), so the sky round the sun is not blown out.
        float3 rays = tex2Dlod(shaft_map, float4(sample_uv, 0, 0)).rgb * haze_banks.w * open;
        colour += rays * (1 - 0.6 * colour);
    }
    return float4(colour, t);
}
#endif
float4 main(float2 uv : TEXCOORD0
#if SNOW_HAZE
    , out float4 figure_haze : COLOR1
#endif
) : COLOR0
{
    float2 dx = float2(right.w, 0) * 3;
    float2 dy = float2(0, up.w) * 3;
    float z = tex2D(depth_map, uv).r;
#if FAST_SNOW
    // These pixels contribute (0, 0, 0, 1) to the ONE/SRCALPHA blend.
    // The roof diagnostic still needs to colour the entire frame.
#if SNOW_HAZE
    // Figure coverage comes from the native-resolution stencil at composite.
    const float open = 1;
#else
    float open = saturate(tex2D(figure_map, uv).r + rain.w);
#endif
#if SNOW_HAZE
    float3 ray;
    float dist;
    float4 haze = Haze(uv, z, ray, dist);
    figure_haze = haze;
    figure_haze.a *= haze_sun.w; // scene darkening, folded into the composite
    [branch] if (z >= 0.999999 || haze.a == 0 || dist >= fwd.w * 0.98)
        return figure_haze;
#else
    [branch] if (rain.w < 6.5 && (z >= 0.999999 || open == 0))
        discard;
#endif
#endif
    float zl = tex2D(depth_map, uv - dx).r;
    float zr = tex2D(depth_map, uv + dx).r;
    float zu = tex2D(depth_map, uv - dy).r;
    float zd = tex2D(depth_map, uv + dy).r;
#if FAST_SNOW
    // Projected depth is affine on a plane. Its two screen-space slopes
    // give the same plane normal as crossing reconstructed world positions.
    // Take the closer depth on each axis to avoid spanning silhouettes.
    float sx = abs(zr - z) < abs(z - zl) ? zr - z : z - zl;
    float sy = abs(zd - z) < abs(z - zu) ? zd - z : z - zu;
    float2 screen = float2(uv.x * 2 - 1, 1 - uv.y * 2) * proj.xy;
    float2 slope = float2(sx, -sy) / (2 * float2(dx.x, dy.y) * proj.xy);
    float3 n = normalize(right.xyz * slope.x + up.xyz * slope.y + fwd.xyz * (z - proj.z - dot(screen, slope)));
#if !SNOW_HAZE
    float3 ray = right.xyz * screen.x + up.xyz * screen.y + fwd.xyz;
#endif
    float3 p = ray * (proj.w / min(z - proj.z, -0.000001));
#else
    float3 p = Offset(uv, z);
    float3 ex = abs(zr - z) < abs(z - zl) ? Offset(uv + dx, zr) - p : p - Offset(uv - dx, zl);
    float3 ey = abs(zd - z) < abs(z - zu) ? Offset(uv + dy, zd) - p : p - Offset(uv - dy, zu);
    float3 n = normalize(cross(ex, ey));
#endif
    float3 v = -normalize(p);
    n = dot(n, v) < 0 ? -n : n;
#if !SNOW_HAZE
    float dist = length(p);
#endif
    float mask = saturate((dot(n, world_up.xyz) - 0.72) * 4.0) * (1 - smoothstep(fwd.w * 0.45, fwd.w * 0.8, dist));
    mask *= z < 0.999999 ? 1 : 0;
    // Under a roof the floor stays dry; the ground outside the door does not.
    mask *= saturate((dist - rain.z) / 150);
    // Not on characters (cloaks and armour would show their polygons).
#if !FAST_SNOW
    float open = saturate(tex2D(figure_map, uv).r + rain.w);
#endif
    mask *= open;
    float3 w = eye.xyz + p;
    // Covered: the roof map says something is over this point (a roof, an
    // eave, a lintel): its height there is well above the point's. Soft over 40 units.
#if FAST_SNOW
    // A wall is tested 150 units out from its face: a building's outer walls
    // stand under its own roof's cells and its eaves and jutting upper
    // floors, and took no snow; inside, out from a wall is still the room.
    float3 out_of = w + (n - world_up.xyz * dot(n, world_up.xyz)) * 150;
#else
    float3 out_of = w;
#endif
    float2 rg = (out_of.xy - roof.xy) * roof.z;
    // Only real cover: 150+ units above the point. Lower hits are steps,
    // foundations and collision boxes wider than the house, not a roof.
    float over = tex2D(roof_map, rg).r - 150 + w.z;
    float inside = (rg.x > 0 && rg.x < 1 && rg.y > 0 && rg.y < 1) ? roof.w : 0;
    float sheltered = saturate(over / 40) * inside;
#if FAST_SNOW
    // Under eaves, porches and jutting upper floors a blizzard still blows
    // snow onto the walls: covered 150 units out but open 260 out is the
    // edge of a building, not deep inside one, and keeps 60% of its wall snow.
    float3 further = w + (n - world_up.xyz * dot(n, world_up.xyz)) * 260;
    float2 rg2 = (further.xy - roof.xy) * roof.z;
    float inside2 = (rg2.x > 0 && rg2.x < 1 && rg2.y > 0 && rg2.y < 1) ? roof.w : 0;
    float deep = saturate((tex2D(roof_map, rg2).r - 150 + w.z) / 40) * inside2;
    float wall_sheltered = sheltered * (1 - 0.6 * (1 - deep));
#endif
    // Dry under a roof, from outside looking in too.
    float wet = saturate(world_up.w) * mask * (1 - sheltered);
    float2 g = float2(dot(w, axis1.xyz), dot(w, axis2.xyz)) / 28.0;
    // Wet ground: evenly darker.
    float darken = wet * 0.22;
#if !SNOW
#if LOW
    float splash = 0;
#else
    float splash = (Splash(g, rain.x * 1.7) + Splash(g * 1.13 + 0.5, rain.x * 1.7 + 0.37)) * mask * (1 - smoothstep(500, 1100, dist));
#endif
    float fresnel = pow(1 - saturate(dot(n, v)), 3);
    // A sheen of the sky at low angles.
    float3 sheen = sky.rgb * wet * fresnel * 0.14;
    // The sun glinting off it.
    float3 r = reflect(-v, n);
    float glint = pow(saturate(dot(r, sun.xyz)), 60) * 0.3 * sun.w;
    return float4(sheen + sun_colour.rgb * glint * wet + sky.rgb * splash * 0.32, 1 - darken);
#else
    // Settled snow, thick: anything facing even somewhat up is buried, so the
    // game's big terrain triangles all saturate to the same white (no facets);
    // only steep faces show through. A little of the frame's own shading
    // stays (building and tree shadows), plus soft drifts, a fine grain and
    // sparkles close by. Leaves on trees that face up take it too.
    // Low-poly models (the bindstone, rocks) are flat-shaded: per-pixel
    // normals give every triangle its own amount of snow. A direction from
    // a wider baseline (8 px each way) runs smoothly across the faces; where
    // a tap lands on something else (an outline) the pixel's own is kept.
#if LOW
    // Low cost: the pixel's own direction (low-poly models show their facets).
    float3 ns = n;
#else
    float3 ns = n;
#if FAST_SNOW
    // Snow caps the top edges of walls, ledges, battlements and leaves: where
    // the scene just above this pixel lies well behind it, the pixel is at
    // the top of its surface. Near (3 px) for a crisp cap, wide (24 px) for
    // the softer band under it.
    float vz0 = proj.w / min(z - proj.z, -0.000001);
    float cap_step = max(25, vz0 * 0.03);
    float rim = smoothstep(cap_step, cap_step * 3, proj.w / min(zu - proj.z, -0.000001) - vz0);
    // (No drifts at the foot of walls from the taps below: a figure standing
    // in front of a wall looks the same as the ground meeting it, and left a
    // snowy ghost of itself on the wall. Figures are only known at composite.)
    // Upward-facing ground always keeps its local normal. These point
    // samplers have no mipmaps, so their wide reads need no derivatives.
#define WIDE_SAMPLE(map, coord) tex2Dlod(map, float4(coord, 0, 0))
    [branch] if (dot(n, world_up.xyz) < 0.85)
#else
#define WIDE_SAMPLE(map, coord) tex2D(map, coord)
#endif
    {
        float2 wx = dx * 8, wy = dy * 8;
#if SNOW_HAZE
        // Adjacent rays differ only along the axis of the tap. Reuse the
        // centre ray and apply that displacement at each tap's view depth.
        float4 depth = float4(WIDE_SAMPLE(depth_map, uv + wx).r, WIDE_SAMPLE(depth_map, uv - wx).r,
                              WIDE_SAMPLE(depth_map, uv + wy).r, WIDE_SAMPLE(depth_map, uv - wy).r);
        float4 vz = proj.w / min(depth - proj.z, -0.000001);
        float4 delta = vz - proj.w / min(z - proj.z, -0.000001);
        float3 step_x = right.xyz * (2 * wx.x * proj.x);
        float3 step_y = up.xyz * (-2 * wy.y * proj.y);
        float3 qa = ray * delta.x + step_x * vz.x;
        float3 qb = ray * delta.y - step_x * vz.y;
        float3 qc = ray * delta.z + step_y * vz.z;
        float3 qd = ray * delta.w - step_y * vz.w;
#else
        float3 qa = Offset(uv + wx, WIDE_SAMPLE(depth_map, uv + wx).r) - p;
        float3 qb = Offset(uv - wx, WIDE_SAMPLE(depth_map, uv - wx).r) - p;
        float3 qc = Offset(uv + wy, WIDE_SAMPLE(depth_map, uv + wy).r) - p;
        float3 qd = Offset(uv - wy, WIDE_SAMPLE(depth_map, uv - wy).r) - p;
#endif
#if FAST_SNOW
        // The wide tap above: how far behind this pixel's surface it lands.
#if SNOW_HAZE
        float behind = delta.w;
#else
        float behind = dot(qd, -v);
#endif
        rim = max(rim, 0.6 * smoothstep(cap_step, cap_step * 3, behind));
#endif
        float3 nw = normalize(cross(qa - qb, qc - qd));
        nw = dot(nw, v) < 0 ? -nw : nw;
#if SNOW_HAZE
        float4 lengths2 = float4(dot(qa, qa), dot(qb, qb), dot(qc, qc), dot(qd, qd));
        float spread2 = max(max(lengths2.x, lengths2.y), max(lengths2.z, lengths2.w));
        float limit = dist * 0.05 + 40;
#else
        float4 len = float4(length(qa), length(qb), length(qc), length(qd));
        float spread = max(max(len.x, len.y), max(len.z, len.w));
#endif
        // And only where all four taps lie on this pixel's own surface (within
        // ~30 degrees of its plane): a tap on a post or beam standing in front of
        // a wall tilted the wide direction toward the eye, and a strip of the
        // wall beside every post took snow that changed shape each frame as the
        // taps crossed the post's edge (walls "flashing" while walking).
        float4 off = float4(dot(qa, n), dot(qb, n), dot(qc, n), dot(qd, n));
#if SNOW_HAZE
        bool planar = all(off * off < lengths2 * 0.25);
        bool nearby = spread2 < limit * limit;
#else
        bool planar = all(abs(off) < len * 0.5);
        bool nearby = spread < dist * 0.05 + 40;
#endif
        // (Ground already facing up keeps its own: near a character the wide
        // taps land on the character and left a bare rim round its feet.)
        // Nor next to a character: taps on it gave the wall behind a halo of
        // snow in the character's shape.
#if SNOW_HAZE
        const float clear_of_figures = 1;
#else
        float clear_of_figures = min(min(WIDE_SAMPLE(figure_map, uv + wx).r, WIDE_SAMPLE(figure_map, uv - wx).r),
                                     min(WIDE_SAMPLE(figure_map, uv + wy).r, WIDE_SAMPLE(figure_map, uv - wy).r)) + rain.w;
#endif
        ns = (nearby && dot(n, world_up.xyz) < 0.85 && clear_of_figures > 0.5 && planar) ? nw : n;
    }
#undef WIDE_SAMPLE
#endif
    float upness = dot(ns, world_up.xyz);
#if FAST_SNOW
    // Where any snow may lie: not the sky, not by you under a roof, fading
    // out far away, and none under cover (see sheltered above).
    float near_far = (z < 0.999999 ? 1 : 0) * saturate((dist - rain.z) / 150) *
                     (1 - smoothstep(fwd.w * 0.8, fwd.w * 0.98, dist));
    float keep = near_far * (1 - sheltered);
    // Ground, roofs, slopes: buried.
    float level = smoothstep(0.1, 0.4, upness) * keep;
#if !SNOW_HAZE
    if (rain.w > 6.5) return float4(sheltered, level, tex2D(figure_map, uv).r, 0);
#endif
    // Large-scale variation (a few hundred units): some walls and roof
    // slopes hold more, some less, so buildings don't all look the same.
    float vary = tex2D(noise_map, g * 0.011 + float2(w.z, -w.z) * 0.0004).a;
    float up_cover = saturate(snow.w * 1.6 - (1 - level) - (vary - 0.5) * 0.6) * saturate(level * 4) * 0.9;
    // Walls, trunks, rocks and leaves facing out: snow driven onto them by
    // the wind. Faces turned into it are plastered; the rest keep a dusting
    // of frost and clumps that cling in long ragged bands (snow slides down a
    // wall and catches along its courses), and every top edge wears a cap.
    float3 flat = ns - world_up.xyz * upness;
    float3 facing = flat * rsqrt(max(dot(flat, flat), 0.0001));
    float windward = saturate(dot(facing, -snow_wind.xyz));
#if LOW
    // Low cost: frost only, from one noise read.
    float fine = tex2D(noise_map, float2(w.x + w.y, w.z) * 0.032).a;
    float side_amount = (0.3 + 0.4 * windward) * (0.55 + 0.9 * fine);
    float wall_grain = 1;
#else
    // Both wall mappings (along x, along y), blended by how the wall faces:
    // picking one per pixel switched between unrelated patterns wherever the
    // direction wobbled across the diagonal (a lattice of dots).
    float2 sgx = float2(w.y * 0.5, w.z * 1.5) * 0.0357;  // long along the wall, short up it
    float2 sgy = float2(w.x * 0.5, w.z * 1.5) * 0.0357;
    // The fine layer turned ~30 degrees and at its own scale: lined up with
    // the wall, its 128-texel tiling repeated every few units up it and read
    // as diagonal stripes.
    float2 fgx = float2(w.y * 0.87 + w.z * 0.5, w.z * 0.87 - w.y * 0.5) * 0.019;
    float2 fgy = float2(w.x * 0.87 + w.z * 0.5, w.z * 0.87 - w.x * 0.5) * 0.019;
    float along = saturate((abs(ns.x) - abs(ns.y)) * 4 + 0.5);
    float3 nx = float3(tex2D(noise_map, sgx * 0.15).a, tex2D(noise_map, sgx * 0.041 + 0.37).a, tex2D(noise_map, fgx + 0.11).a);
    float3 ny = float3(tex2D(noise_map, sgy * 0.15).a, tex2D(noise_map, sgy * 0.041 + 0.37).a, tex2D(noise_map, fgy + 0.11).a);
    float3 wn = lerp(ny, nx, along);
    float patch = wn.x * 0.6 + wn.y * 0.5 + (wn.z - 0.5) * 0.4;
    float fine = wn.z;
    // Clumps: the lower the threshold the more of the wall they cover; into
    // the wind and on faces tilted up, most of it.
    float t = 0.68 - 0.26 * windward - 0.3 * saturate(upness + 0.25) - (vary - 0.5) * 0.3;
    float clumps = 0.92 * smoothstep(t - 0.08, t + 0.14, patch);
    // Frost: a fine speckled dusting everywhere, heavier into the wind.
    float frost = (0.3 + 0.25 * windward) * smoothstep(0.1, 0.7, fine * 0.7 + wn.x * 0.4);
    // Caps with ragged edges (the fine noise), not ruled lines.
    float side_amount = max(max(clumps, frost), rim * smoothstep(0.25, 0.6, fine + 0.3));
    float wall_grain = 0.93 + 0.12 * fine;
#endif
    // Faces turned down (overhangs, undersides) hold none.
    float steep = smoothstep(-0.3, 0.1, upness);
    float side_cover = steep * near_far * (1 - wall_sheltered) * saturate(snow.w * 1.4) * side_amount * 0.95;
    // None on characters (players and NPCs).
    float cover = max(up_cover, side_cover) * open;
    // Ground detail on the ground, wall detail on walls (ground coordinates
    // run in stripes up a wall).
    float up_w = saturate(upness * 2.5);
    float drift = lerp(1, 0.95 + 0.1 * tex2D(noise_map, g * 0.03).a, up_w);
    float2 gt = g + float2(g.y, -g.x) * 0.6;
    float grain = lerp(wall_grain, 0.95 + 0.05 * (tex2D(noise_map, g * 2.0).a + tex2D(noise_map, gt).a), up_w);
    float2 sc = floor(g * 7.0);
    float sh = frac(sin(dot(sc, float2(127.1, 311.7))) * 43758.5453);
    float twinkle = step(0.5, frac(sh * 13.7 + dot(v, 13.7)));
    float sparkle = step(0.993, sh) * twinkle * (1 - smoothstep(500, 1100, dist)) * up_w;
    float shade = 1;
    float3 tone = 1.03;
    // Faces toward the sun a touch brighter, faces away a touch bluer; walls
    // see less of the sky than the ground, so their snow is a little greyer.
    float lit = saturate(dot(n, sun.xyz)) * sun.w;
    tone *= lerp(float3(0.9, 0.93, 1.0), float3(1.06, 1.04, 1.0), lit) * (0.88 + 0.12 * saturate(upness * 2 + 0.6));
    float3 add = (snow.rgb * tone * drift * grain + sparkle * 0.5 * shade) * cover;
    float4 ground = float4(add, (1 - darken) * (1 - cover));
#else
    // Sides too: snow sticks in patches on steep faces (walls, trunks,
    // leaves facing out), heavier the less steep, broken up by noise.
    // On a wall the pattern lies on the wall: along it and up it (a sheared
    // mapping stretched every patch into a diagonal streak).
    // (The wall's axis by its main direction: a per-pixel direction wobbles,
    // and large world coordinates turned that into speckle.)
#if LOW
    float side = 0;  // low cost: no patches on walls
#else
#if FAST_SNOW
    // Both mappings, blended by how the wall faces: picking one per pixel
    // switched between two unrelated patterns wherever the direction wobbled
    // across the diagonal, and the wall showed a lattice of dots that moved
    // with the camera. (The ps_2_b legacy variant has no constants to spare.)
    float2 sgx = float2(w.y, w.z) * 0.0357;  // 1/28
    float2 sgy = float2(w.x, w.z) * 0.0357;
    float along = saturate((abs(ns.x) - abs(ns.y)) * 4 + 0.5);
    float patch = lerp(tex2D(noise_map, sgy * 0.15).a * 0.6 + tex2D(noise_map, sgy * 0.041 + 0.37).a * 0.5,
                       tex2D(noise_map, sgx * 0.15).a * 0.6 + tex2D(noise_map, sgx * 0.041 + 0.37).a * 0.5, along);
    float side = smoothstep(-0.35, 0.1, upness) * smoothstep(0.35, 0.75, patch - 0.05 + 0.3 * upness);
#else
    float2 sg = float2(abs(n.x) > abs(n.y) ? w.y : w.x, w.z) * 0.0357;  // 1/28
    float side = smoothstep(-0.35, 0.1, upness) * smoothstep(0.35, 0.75, tex2D(noise_map, sg * 0.15).a * 0.6 + tex2D(noise_map, sg * 0.041 + 0.37).a * 0.5 - 0.05 + 0.3 * upness);
#endif
#endif
    float level = max(smoothstep(0.1, 0.4, upness), side * 0.5) * (z < 0.999999 ? 1 : 0);
    level *= saturate((dist - rain.z) / 150) * (1 - smoothstep(fwd.w * 0.8, fwd.w * 0.98, dist));
    // None under cover (see sheltered above).
    level *= 1 - sheltered;
#if !SNOW_HAZE
    if (rain.w > 6.5) return float4(sheltered, level, tex2D(figure_map, uv).r, 0);
#endif
    // None on characters (players and NPCs).
    // Large-scale variation (a few hundred units): some walls and roof
    // slopes hold more, some less, so buildings don't all look the same.
    float vary = tex2D(noise_map, g * 0.011 + float2(w.z, -w.z) * 0.0004).a;
    // Where level is 0 (under a roof, steep) there is none at all: thick
    // snow (snow.w * 1.6 > 1) otherwise laid up to 60% inside buildings.
    float cover = saturate(snow.w * 1.6 - (1 - level) - (vary - 0.5) * 0.6) * saturate(level * 4) * 0.9 * open;
    float drift = 0.95 + 0.1 * tex2D(noise_map, g * 0.03).a;
    // Fine grain from two layers, the second turned about 31 degrees and at
    // another scale, so no grid lines up: a single layer repeated every 14
    // units in a square grid on the ground. (Only literals the shader
    // already has: ps_2_b stops at c31.)
    float2 gt = g + float2(g.y, -g.x) * 0.6;
    float grain = 0.95 + 0.05 * (tex2D(noise_map, g * 2.0).a + tex2D(noise_map, gt).a);
    float2 sc = floor(g * 7.0);
    float sh = frac(sin(dot(sc, float2(127.1, 311.7))) * 43758.5453);
    // (One factor for all three view axes: the shader is at ps_2_b's c31.)
    float twinkle = step(0.5, frac(sh * 13.7 + dot(v, 13.7)));
    float sparkle = step(0.993, sh) * twinkle * (1 - smoothstep(500, 1100, dist));
    float shade = 1;
    float3 tone = 1.03;
    // Faces toward the sun a touch brighter, faces away a touch bluer.
    float lit = saturate(dot(n, sun.xyz)) * sun.w;
    tone *= lerp(float3(0.9, 0.93, 1.0), float3(1.06, 1.04, 1.0), lit);
    float3 add = (snow.rgb * tone * drift * grain + sparkle * 0.5 * shade) * cover;
    float4 ground = float4(add, (1 - darken) * (1 - cover));
#endif
#if SNOW_HAZE
    // ONE/SRCALPHA: haze + transmission * (snow + uncovered * scene).
    return float4(haze.rgb + haze.a * ground.rgb, haze.a * ground.a * haze_sun.w);
#else
    return ground;
#endif
#endif
}
