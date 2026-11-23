float4x4 view_proj : register(c0);
float4 h1 : register(c4);
float4 h2 : register(c5);
float4 upv : register(c6);
float4 eye : register(c7);
float4 acc : register(c8);   // fall time, wind integral (2), indoor clear radius
float4 fwd : register(c9);   // view forward, radius
float4 fall : register(c10); // the way drops fall, world units per pixel at unit depth
float4 colour : register(c11); // rgb, base alpha
float4 roof : register(c12); // eye - roof map corner (x, y), 1 / map size (0: no map), eye z
struct In
{
    float4 a : POSITION;   // h1, h2, v, speed
    float4 b : TEXCOORD0;  // length, own brightness
    float4 c : TEXCOORD1;  // side (-1, 0, 1), top (1) or bottom (0), lit (the bottom middle)
};
struct Out
{
    float4 pos : POSITION;
    float4 colour : COLOR0;
    float4 roof : TEXCOORD1; // roof map position, z, on the map (particle.hlsl)
};
Out main(In i)
{
    Out o;
    float speed = i.a.w;
    float o1 = i.a.x + speed * acc.y - eye.x;
    float o2 = i.a.y + speed * acc.z - eye.y;
    float ov = i.a.z - speed * acc.x - eye.z;
    o1 -= h1.w * floor(o1 * h2.w + 0.5);
    o2 -= h1.w * floor(o2 * h2.w + 0.5);
    ov -= upv.w * floor(ov * eye.w + 0.5);
    float3 bottom = h1.xyz * o1 + h2.xyz * o2 + upv.xyz * ov;
    float ahead = dot(bottom, fwd.xyz);
    float dist = length(bottom);
    float fade = 1 - dist / fwd.w;
    float near_fade = min(1, (dist - 20) / 140);
    // Under a roof the room is clear (acc.w), fading in over 120 units.
    float alpha = colour.w * fade * max(0, near_fade) * i.b.y * saturate((dist - acc.w) / 120);
    bool shown = ahead >= 20 && dist <= fwd.w && alpha > 0.01;
    float width = max(0.4, ahead * fall.w * 1.7);
    float3 side = normalize(cross(fall.xyz, bottom)) * (width * 0.5);
    float3 p = bottom - fall.xyz * (i.b.x * i.c.y) + side * i.c.x;
    o.pos = shown ? mul(float4(p, 1), view_proj) : float4(0, 0, -2, 1);
    float a = min(1, alpha * 1.35);
    o.colour = float4(saturate(colour.rgb) * a, a) * i.c.z;
    float2 map = (p.xy + roof.xy) * roof.z;
    o.roof = float4(map, p.z + roof.w, step(0.001, map.x) * step(map.x, 0.999) * step(0.001, map.y) * step(map.y, 0.999));
    return o;
}
