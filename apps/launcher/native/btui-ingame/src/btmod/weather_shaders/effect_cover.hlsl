// Spell effects' coverage (see d3d_queue::SetEffectMarks). The mask holds
// 1 - coverage: alpha-blended effects scaled all four channels by 1 - alpha,
// light (additive) ones the colour by 1 - their colour. The strongest wins.
// COMPOSITE=1: a snow/haze layer (s0, premultiplied: colour, transmittance)
// over the scene, kept off the effect: colour L m, transmittance 1 - (1 - T) m.
// COMPOSITE=0: m itself, to scale the figure mask.
sampler layer : register(s0);
sampler cover : register(s1);
float4 main(float2 uv : TEXCOORD0) : COLOR
{
    float4 c = tex2D(cover, uv);
    float m = min(min(c.r, c.g), min(c.b, c.a));
#if COMPOSITE
    float4 l = tex2D(layer, uv);
    return float4(l.rgb * m, 1 - (1 - l.a) * m);
#else
    return float4(m, m, m, m);
#endif
}
