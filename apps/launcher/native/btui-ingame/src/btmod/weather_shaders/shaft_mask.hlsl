sampler scene : register(s0);
sampler depth_map : register(s1);
float4 right : register(c1);      // view right in the world, 1/_11
float4 up : register(c2);         // view up in the world, 1/_22
float4 fwd : register(c3);
float4 sun : register(c4);        // toward the sun, brightness threshold
float4 sun_colour : register(c5); // rgb, glow strength
float4 depth : register(c6);      // _33, _43, how foggy (0..1), distance where fog lights up
float4 main(float2 uv : TEXCOORD0) : COLOR
{
    float z = tex2D(depth_map, uv).r;
    // Open sky lights the shafts; in fog, so does fog far enough away that it
    // hides what is behind it. What is near (trees, walls, hills) stays dark
    // and cuts the light into rays.
    float vz = depth.y / max(z - depth.x, 0.00001);
    float sky = z >= 0.999999 ? 1 : saturate((vz - depth.w) / (depth.w * 2.5)) * depth.z;
    float2 ndc = float2(uv.x * 2 - 1, 1 - uv.y * 2);
    float3 dir = normalize(right.xyz * (ndc.x * right.w) + up.xyz * (ndc.y * up.w) + fwd.xyz);
    float c = saturate(dot(dir, sun.xyz));
    float glow = pow(c, 32) * 1.1 + pow(c, 8) * 0.12;
    float3 col = tex2D(scene, uv).rgb;
    float bright = saturate((dot(col, float3(0.3, 0.59, 0.11)) - sun.w) * 2.5);
    return float4((col * bright * 0.35 + sun_colour.rgb * glow * sun_colour.w) * sky, 1);
}
