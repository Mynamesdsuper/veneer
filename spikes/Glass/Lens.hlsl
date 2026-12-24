// The glass of the spike: written from optics (a plate with a rounded rim, light bent by Snell's law), no code from the demos.
cbuffer P : register(b0)
{
    float2 plate;      // plate size, px
    float2 margin;     // plate's top left inside the source texture, px
    float2 source;     // source texture size, px
    float radius, rim; // corner radius and width of the curved rim, px
    float depth, ior;  // glass thickness in px, index of refraction
    float spread;      // how much the index differs between red and blue
    float saturation;
    float4 tint;       // straight alpha
    float edgeLight, sigma;
    float2 dir;        // blur direction, in texels
    float outward;     // 1: the rim shows what is outside the plate, -1: it folds what is inside
    float soft;        // 1: the rim bends gently and evenly, 0: a quarter circle, strongest at the very edge
    float corner;      // light from the top left (1) or evenly from above and below (0)
    float pad;
    float2 mouse;      // in plate pixels
    float mouseLight;
    float clear;       // 1: the rim stays sharp, the blur grows towards the middle
    float bulge;       // 0: each side bends on its own and lines stay straight, 1: the bending goes round the corners
    float3 pad2;
};
Texture2D tex : register(t0);
SamplerState smp : register(s0);

float4 vs(uint id : SV_VertexID) : SV_Position
{
    return float4(id == 1 ? 3 : -1, id == 2 ? -3 : 1, 0, 1);
}

float dist(float2 p, float r) // signed distance to the plate with corners of radius r, negative inside
{
    float2 q = abs(p - plate / 2) - plate / 2 + r;
    return length(max(q, 0)) + min(max(q.x, q.y), 0) - r;
}

// The rim bends along rounder corners than the plate's: with a rim wider than the corner radius the direction would
// jump along the diagonal, and the picture with it.
float bendRadius()
{
    return min(max(radius, rim * 1.25), min(plate.x, plate.y) / 2);
}

// One direction of a Gaussian whose width follows the glass: none where the rim fetches its picture (outside the plate),
// growing without a step to the full blur at the end of the rim. Mixing a sharp and a blurred picture shows a seam instead.
float4 blur(float4 pos : SV_Position) : SV_Target
{
    float2 p = pos.xy - margin, side = min(p, plate - p);
    float2 flat2 = smoothstep(-depth, max(rim, 1), side);
    float grown = lerp(flat2.x * flat2.y, smoothstep(-depth, max(rim, 1), -dist(p, bendRadius())), bulge);
    float s = max(sigma * lerp(1, grown, clear), 0.05);
    float3 sum = 0; float total = 0;
    int reach = (int)ceil(sigma * 3);
    [loop] for (int i = -reach; i <= reach; i++)
    {
        float w = exp(-i * i / (2 * s * s));
        sum += tex.SampleLevel(smp, (pos.xy + dir * i) / source, 0).rgb * w; total += w;
    }
    return float4(sum / total, 1);
}

// How far the rim shifts the picture, 0 on the flat part to 1 at the very edge.
float shift(float t)
{
    float slope = t / sqrt(max(1 - t * t, 0.02));           // rim cut as a quarter circle
    float into = atan(slope), inGlass = asin(sin(into) / ior);
    return lerp(tan(into - inGlass) / 0.857 * smoothstep(0, 0.5, t), t * t, soft); // 0.857: its value at the edge for ior 1.5; both start without a kink
}

float4 lens(float4 pos : SV_Position) : SV_Target
{
    float2 p = pos.xy;
    float d = dist(p, radius);
    float cover = saturate(0.5 - d);
    if (cover <= 0) return 0;
    float r = bendRadius(), deep = -dist(p, r);
    float2 n = normalize(float2(dist(p + float2(1, 0), r) - dist(p - float2(1, 0), r), dist(p + float2(0, 1), r) - dist(p - float2(0, 1), r)) + 1e-5);
    float t = saturate(1 - max(deep, 0) / max(rim, 1));
    float2 side = saturate(1 - min(p, plate - p) / max(rim, 1));
    float2 straight = float2(shift(side.x), shift(side.y)) * sign(p - plate / 2);
    float2 move = outward * lerp(straight, n * shift(t), bulge) * depth;
    float3 c;
    [unroll] for (int i = 0; i < 3; i++)
    {
        float2 uv = (p + move * (1 + (i - 1) * spread * 0.5) + margin) / source;
        c[i] = tex.SampleLevel(smp, uv, 0)[i];
    }
    c = saturate(lerp(dot(c, float3(0.2126, 0.7152, 0.0722)), c, saturation));
    c = lerp(c, tint.rgb, tint.a);
    float hair = saturate(1.5 - abs(d + 1)) * lerp(0.25 + 0.75 * n.y * n.y, 0.15 + 0.85 * pow(abs(dot(n, normalize(float2(1, 1)))), 3), corner);
    float near = exp(-dot(p - mouse, p - mouse) / (2 * 70 * 70)); // the rim lights up around the pointer
    float glow = near * mouseLight * (saturate(1.5 - abs(d + 1)) + 0.35 * t * t);
    c = lerp(c, 1, saturate(hair * edgeLight + glow));
    return float4(c * cover, cover);
}
