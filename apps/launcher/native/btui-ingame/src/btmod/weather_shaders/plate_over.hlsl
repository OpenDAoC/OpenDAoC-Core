// Name plates over the finished weather (see DrawPlates). The plate layers
// hold what the plates add (C) and let through (T); clear is the scene before
// the weather drew. Behind a plate, the background is the clear scene in
// proportion to the plate's own coverage (1 - T): where the letters are solid
// the plate looks as with no weather, and its soft edge fades into the
// weathered scene around it with no halo (a hard switch left dark, blocky
// rims round every letter at night in snow, player report 2026-11-24).
// PASS 0 scales the back buffer (blend ZERO, SRCCOLOR); PASS 1 adds (ONE, ONE).
sampler trans : register(s0);
sampler colour : register(s1);
sampler clear : register(s2);
float4 main(float2 uv : TEXCOORD0) : COLOR
{
    float3 t = tex2D(trans, uv).rgb;
    float k = 1.0 - min(t.r, min(t.g, t.b));
#if PASS == 0
    return float4(t * (1.0 - k), 1.0);
#else
    return float4(tex2D(colour, uv).rgb + t * k * tex2D(clear, uv).rgb, 1.0);
#endif
}
