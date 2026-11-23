float4x4 view_proj : register(c0); // the view's rotation x projection: eye-relative
float4 h1 : register(c4);    // horizontal axis 1, box width
float4 h2 : register(c5);    // horizontal axis 2, 1 / box width
float4 upv : register(c6);   // world up, box height
float4 eye : register(c7);   // the eye in box coordinates (wrapped), 1 / box height
float4 acc : register(c8);   // fall time, wind integral (2), indoor clear radius
float4 fwd : register(c9);   // view forward, radius
float4 along : register(c10); // stretch axis, its length per unit of speed
float4 across : register(c11); // across it, world units per pixel at unit depth
float4 tone : register(c12); // brightness and projection scale
float4 axes : register(c13); // clip-space across.xy and along.xy
float4 roof : register(c14); // eye - roof map corner (x, y), 1 / map size (0: no map), eye z
struct In
{
    float4 a : POSITION;   // h1, h2, v, speed
    float4 b : TEXCOORD0;  // phase, length, own brightness, spin offset
    float4 c : TEXCOORD1;  // corner x, y, u, v
};
struct Out
{
    float4 pos : POSITION;
    float4 colour : COLOR0;
    float2 uv : TEXCOORD0;
    float4 roof : TEXCOORD1; // roof map position, z, on the map (particle.hlsl)
};
Out main(In i)
{
    Out o;
    float speed = i.a.w;
    float rate = 1.2 + speed * 0.01;
    float phase = i.b.x + rate * acc.x;
    float sp, cp, s8, c8;
    sincos(phase, sp, cp);
    sincos(phase * 0.8, s8, c8);
    // The CPU's d.h += (wind * speed + sin(phase) * 22) * dt, integrated.
    float o1 = i.a.x + speed * acc.y - 22 * cp / rate - eye.x;
    float o2 = i.a.y + speed * acc.z + 22 * s8 / (0.8 * rate) - eye.y;
    float ov = i.a.z - speed * acc.x - eye.z;
    o1 -= h1.w * floor(o1 * h2.w + 0.5);
    o2 -= h1.w * floor(o2 * h2.w + 0.5);
    ov -= upv.w * floor(ov * eye.w + 0.5);
    float3 to = h1.xyz * o1 + h2.xyz * o2 + upv.xyz * ov;
    float ahead = dot(to, fwd.xyz);
    float dist = length(to);
    float fade = 1 - dist / fwd.w;
    // Under a roof the room is clear (acc.w), fading in over 120 units.
    float alpha = min(1, 0.95 * fade * min(1, (dist - 15) / 60)) * saturate((dist - acc.w) / 120);
    bool shown = ahead >= 15 && dist <= fwd.w && alpha > 0.01;
    float pixel = max(0.01, ahead * across.w);
    float s = clamp(i.b.y * 1.1, pixel, pixel * 3.4);
    float stretch = clamp(speed * along.w * 0.012 / max(0.5, s), 1, 2.5);
    float4 centre = mul(float4(to, 1), view_proj);
    // The spinning quad fits inside a circle of radius sqrt(1 + stretch^2) * s.
    float2 margin = tone.yz * (s * (1 + stretch));
    if (!shown || any(abs(centre.xy) > centre.w + margin))
    {
        o.pos = float4(0, 0, -2, 1);
        o.colour = 0;
        o.uv = 0;
        o.roof = 0;
        return o;
    }
    float sn, cs;
    sincos(phase * 0.35 + i.b.w, sn, cs);
    float2 corner = float2(cs * i.c.x - sn * i.c.y, sn * i.c.x + cs * i.c.y);
    // The billboard axes lie in the view plane. Offsets affect only clip x/y.
    centre.xy += s * (axes.xy * corner.x + axes.zw * (stretch * corner.y));
    o.pos = centre;
    float lum = min(1, tone.x * i.b.z);
    float a8 = min(1, alpha * (1.15 - 0.1 * stretch));
    o.colour = float4(lum * a8, lum * a8, min(1, lum * 1.02) * a8, a8);
    o.uv = i.c.zw;
    float2 map = (to.xy + roof.xy) * roof.z;
    o.roof = float4(map, to.z + roof.w, step(0.001, map.x) * step(map.x, 0.999) * step(0.001, map.y) * step(map.y, 0.999));
    return o;
}
