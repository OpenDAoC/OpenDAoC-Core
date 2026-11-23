// Falling snow and rain (flakes.hlsl, drops.hlsl), left out where a roof is
// over them: the roof map (heights, -z, of the first thing above each cell).
// The vertex shader gives the map position, the point's z and whether it is
// on the map at all. Otherwise the fixed-function blend: texture x colour.
sampler flake : register(s0);
sampler roof_map : register(s1);
float4 main(float4 colour : COLOR0
#if TEXTURED
    , float2 uv : TEXCOORD0
#endif
    , float4 roof : TEXCOORD1) : COLOR
{
    // As settled snow (ground.hlsl): cover 150+ units above the point, soft over 40.
    float over = tex2D(roof_map, roof.xy).r - 150 + roof.z;
    float open = 1 - saturate(over * 0.025) * roof.w;
#if TEXTURED
    return tex2D(flake, uv) * colour * open;
#else
    return colour * open;
#endif
}
