sampler depth_map : register(s0);
sampler noise_map : register(s1);
sampler figure_map : register(s2); // green 0 on name plates (see DrawFigureMask)
float4 proj : register(c0);       // 1/_11, 1/_22, _33, _43
float4 right : register(c1);      // view right in the world, the far plane
float4 up : register(c2);
float4 fwd : register(c3);       // view forward, where the fog starts
float4 world_up : register(c4);   // world up, eye height above the fog's floor
float4 fog : register(c5);        // haze per unit, floor density, 1/scale height, noise amount
float4 colour : register(c6);
float4 sun : register(c7);        // toward the sun, glow strength
float4 sun_colour : register(c8);
float4 axis1 : register(c9);      // horizontal axes, noise scale
float4 axis2 : register(c10);
float4 eye : register(c11);
float4 drift : register(c12);
float4 plates : register(c13);    // 1 when the figure map holds this frame's plates
float4 roof : register(c14);      // roof map: corner x, y, 1 / size, on
sampler roof_map : register(s3);  // heights (-z) of the first thing above each cell
sampler sun_map : register(s4);   // 1x1: how much of the sun is open sky (sun_vis.hlsl)
float4 main(float2 uv : TEXCOORD0) : COLOR
{
    float z = tex2D(depth_map, uv).r;
    float2 ndc = float2(uv.x * 2 - 1, 1 - uv.y * 2);
    bool sky = z >= 0.999999;
    // The sky as if it stood at the far plane, where the world stops.
    float vz = sky ? right.w : min(proj.w / (z - proj.z), right.w);
    float3 offset = right.xyz * (ndc.x * vz * proj.x) + up.xyz * (ndc.y * vz * proj.y) + fwd.xyz * vz;
    float full = length(offset);
    float3 ray = offset / max(full, 0.001);
    // Clear air out to about your character, so you always see yourself.
    float dist = max(full - fwd.w, 0);
    // Under cover (a building, a passage, a covered walkway) there is no storm
    // haze, seen from outside or from inside: only the open part of the ray
    // hazes. Its share under a roof from four points along it, out to where
    // the roof map ends (as settled snow: cover 150+ units above, soft over 40).
    // The samples stop 120 units short of the pixel: the map's 80-unit cells
    // blur a building's cover a little way out, onto the air before its walls.
    // Those last units count only when the last sample is under cover too.
    float reach = max(min(full, 2400) - fwd.w - 120, 0);
    float covered = 0, last = 0;
    [unroll] for (int r = 0; r < 4; ++r)
    {
        float3 q = eye.xyz + ray * (fwd.w + reach * (r * 0.25 + 0.125));
        float2 m = (q.xy - roof.xy) * roof.z;
        float on = step(0.001, m.x) * step(m.x, 0.999) * step(0.001, m.y) * step(m.y, 0.999);
        last = saturate((tex2D(roof_map, m).r - 150 + q.z) * 0.025) * on;
        covered += last;
    }
    dist = max(dist - (covered * 0.25 * reach + last * 120) * roof.w, 0);
    float banks = 0;
#if !HAZE_ONLY
    // The banks' floor lies world_up.w under the eye; they thin out above it
    // and keep the floor's density below it. Without that floor the density
    // grew as exp(depth) under it, so from a bridge or a hilltop the ray down
    // to the water or the valley met fog many times thicker than the banks
    // ever are, and the whole view off the bridge went white.
    float u = dot(ray, world_up.xyz);
    float above = u < 0 ? min(dist, world_up.w / -u) : dist;
    float k = fog.z * u * above;
    float spread = abs(k) > 0.001 ? (1 - exp(-k)) / k : 1 - 0.5 * k;
    banks = fog.y * (exp(-fog.z * world_up.w) * above * spread + (dist - above));
    float3 p = eye.xyz + offset * 0.6;
    float2 n_uv = float2(dot(p, axis1.xyz), dot(p, axis2.xyz)) * axis1.w;
#if !LOW
    float n = tex2D(noise_map, n_uv + drift.xy).a * 0.65 + tex2D(noise_map, n_uv * 2.7 + drift.zw).a * 0.35;
    // Not on the sky: the noise is read by ground position, and a column of
    // sky pixels all lies over nearly the same spot, so it smeared into
    // vertical curtains there (thin dawn fog, Vasudheim). The sky fogs evenly.
    banks *= lerp(1, saturate(n * 2.2 - 0.45) * 1.8, sky ? 0 : fog.w);
#endif
#endif
    float t = exp(-(banks + fog.x * dist));
    // The world fades fully into the fog over the last seventh of the draw
    // distance, so where it stops (the game pulls it in to ~1700 units in a
    // storm) shows no edge against the sky.
    float edge = sky ? 0 : smoothstep(right.w * 0.85, right.w * 0.99, full);
    t *= 1 - edge;
    // Names are read, not seen through the weather: no fog over a plate.
    t = lerp(t, 1, (1 - tex2D(figure_map, uv).g) * plates.x);
    // Brighter toward the sun: a tight core and a wide soft lobe, kept below
    // white so thick fog still shows shape (and the shafts) near the sun.
    // With the sun behind a hill or trees the air in front lies in their
    // shadow: the core goes and the wide lobe dims with what hides the sun.
    float toward = saturate(dot(ray, sun.xyz));
    float2 open = tex2D(sun_map, float2(0.5, 0.5)).rg;
    float glow = (pow(toward, 24) * 0.7 * open.r + pow(toward, 4) * 0.3 * open.g) * sun.w;
    float3 c = min(colour.rgb + sun_colour.rgb * glow, 0.94);
    return float4(c * (1 - t), 1 - t);
}
