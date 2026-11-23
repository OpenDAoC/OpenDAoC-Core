sampler source : register(s0);
float4 sun : register(c0);   // sun uv, reach (fraction of the way to the sun), decay per tap
float4 gain : register(c1);  // x: output gain
float4 main(float2 uv : TEXCOORD0) : COLOR
{
    float2 delta = (sun.xy - uv) * (sun.z / 32.0);
    float jitter = frac(sin(dot(uv, float2(12.9898, 78.233))) * 43758.5453);
    float2 p = uv + delta * jitter;
    float3 sum = 0;
    float weight = 1.0;
    for (int i = 0; i < 32; ++i)
    {
        sum += tex2D(source, p).rgb * weight;
        weight *= sun.w;
        p += delta;
    }
    // Alpha: how bright the rays are, so the composite can fade them out
    // over what is already near white (see DrawSunShafts).
    float3 rays = sum * (gain.x / 32.0);
    return float4(rays, dot(rays, float3(0.3, 0.59, 0.11)));
}
