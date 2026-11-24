// Name plates over the finished weather, as with no weather (see DrawPlates).
// The plate layers hold what the plates add (C) and let through (T); clear is
// the scene before the weather drew. Every pixel a plate touches (T below 1
// by more than the layer's rounding) is laid over the clear scene exactly as
// the game drew it, so the plate is as with no weather to the last pixel;
// elsewhere (T = 1) the weathered scene stays.
// PASS 0 scales the back buffer (blend ZERO, SRCCOLOR); PASS 1 adds (ONE, ONE).
sampler trans : register(s0);
sampler colour : register(s1);
sampler clear : register(s2);
float4 main(float2 uv : TEXCOORD0) : COLOR
{
    float3 t = tex2D(trans, uv).rgb;
    float k = saturate(((1.0 - min(t.r, min(t.g, t.b))) * 255.0 - 0.5) * 4.0);
#if PASS == 0
    return float4(t * (1.0 - k), 1.0);
#else
    return float4(tex2D(colour, uv).rgb + t * k * tex2D(clear, uv).rgb, 1.0);
#endif
}
