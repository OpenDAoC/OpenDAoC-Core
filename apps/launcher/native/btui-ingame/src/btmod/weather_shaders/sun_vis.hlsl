// How much of the sun is open sky, from the depth buffer, into a 1x1 target
// (blended over last frame's value, so it eases in and out). The fog's and
// the haze's sun glow and the shafts' light are scaled by it: with the sun
// behind a hill or a wood, the air in front of it is in their shadow.
sampler depth_map : register(s0);
float4 sun : register(c0);    // sun uv, disc radius in uv (x, y)
float4 depth : register(c1);  // buffer depth of the nearest blocker, of the last one (sky beyond)
float4 rate : register(c2);   // x: blend for taps on screen, y: for taps off it, z: above the horizon (0..1)
// The sun's middle, then two rings (inner at 0.45 of the radius): the glow
// dims as the disc slips behind a ridge instead of switching off at its centre.
static const float2 kTaps[17] = {
    float2(0, 0),
    float2(0.45, 0), float2(0.318, 0.318), float2(0, 0.45), float2(-0.318, 0.318),
    float2(-0.45, 0), float2(-0.318, -0.318), float2(0, -0.45), float2(0.318, -0.318),
    float2(0.924, 0.383), float2(0.383, 0.924), float2(-0.383, 0.924), float2(-0.924, 0.383),
    float2(-0.924, -0.383), float2(-0.383, -0.924), float2(0.383, -0.924), float2(0.924, -0.383)};
static const float kWeights[17] = {2, 1.25, 1.25, 1.25, 1.25, 1.25, 1.25, 1.25, 1.25,
    0.75, 0.75, 0.75, 0.75, 0.75, 0.75, 0.75, 0.75};
float4 main(float2 uv : TEXCOORD0) : COLOR
{
    // Open: sky, nearer than the nearest blocker (your own character, a trunk
    // at your elbow: the air that glows lies beyond them), or so far that the
    // world has faded into the sky there. Taps off the screen are unknown:
    // open, and they only pull slowly toward it.
    float open = 0, known = 0;
    [unroll] for (int i = 0; i < 17; ++i)
    {
        float2 p = sun.xy + kTaps[i] * sun.zw;
        float on = step(0, p.x) * step(p.x, 1) * step(0, p.y) * step(p.y, 1);
        float z = tex2D(depth_map, saturate(p)).r;
        float clear = max(step(z, depth.x), step(depth.y, z));
        open += lerp(1, clear, on) * kWeights[i];
        known += on;
    }
    open /= 18;
    // r: the disc's own glow. g: the wide soft glow round it, which keeps a
    // little light from the sky beside a hill but none under the horizon.
    return float4(open * rate.z, (0.35 + 0.65 * open) * rate.z, 0, lerp(rate.y, rate.x, known / 17));
}
