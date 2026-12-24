// The lens: a glass plate with a rounded rim and a soft shadow. Ported from the glass demo of FluidWin ("curva dolce"),
// Copyright (c) 2026 Clooudy, MIT (see THIRD-PARTY-NOTICES.md). All lengths in physical pixels.
cbuffer P : register(b0)
{
    float2 centre, halfSize; // of the plate, in its window's pixels; a side without a rim lies far outside the window
    float2 scale, margin;    // the plate's stretch; window's top left inside the source texture
    float2 source, target;   // sizes of the source texture and of what is drawn into
    float2 mouse;            // in the window's pixels
    float presence, dpi;     // of the pointer, 0 to 1; pixels per device-independent pixel
    float radius, rim, strength, rainbow;
    float pointerLight, edgeLight, shadow, saturation;
    float4 tint;             // straight alpha
    float sigma, frost;      // of the blur, and how much of it the glass shows
    float2 dir;              // blur direction
    float4 valid;            // the part of the source texture that has a picture (the rest is beyond the screen)
    float4 inside;           // x: the tint's alpha 16 DIP inside the edge, if more than its own: there the text of a title bar begins
};
Texture2D sharp : register(t0);
Texture2D blurred : register(t1);
SamplerState smp : register(s0);

float4 vs(uint id : SV_VertexID) : SV_Position
{
    return float4(id == 1 ? 3 : -1, id == 2 ? -3 : 1, 0, 1);
}

// Beyond the end of the picture it is mirrored: repeating the last row would draw streaks.
float2 uv(float2 p)
{
    float2 q = valid.xy + abs(p + margin - valid.xy);
    q = valid.zw - abs(valid.zw - q);
    return clamp(q, valid.xy + 0.5, valid.zw - 0.5) / source;
}
float3 N(float2 p) { return sharp.SampleLevel(smp, uv(p), 0).rgb; }
float3 S(float2 p) { return blurred.SampleLevel(smp, uv(p), 0).rgb; }

// One direction of a Gaussian, 25 samples a quarter of a sigma apart.
float4 blur(float4 pos : SV_Position) : SV_Target
{
    float2 p = pos.xy / target * source - margin;
    float3 sum = 0; float total = 0;
    [unroll] for (int k = -12; k <= 12; k++)
    {
        float x = k / 4.0, g = exp(-0.5 * x * x);
        sum += N(p + dir * x * sigma) * g; total += g;
    }
    return float4(sum / total, 1);
}

// Signed distance to the stretched plate, negative inside.
float dist(float2 p)
{
    float r = min(radius, min(halfSize.x, halfSize.y));
    float2 q = abs((p - centre) / scale) - halfSize + r;
    return (min(max(q.x, q.y), 0) + length(max(q, 0)) - r) * min(scale.x, scale.y);
}

float2 slope(float2 p)
{
    float2 g = float2(dist(p + float2(.65, 0)) - dist(p - float2(.65, 0)), dist(p + float2(0, .65)) - dist(p - float2(0, .65)));
    float l = length(g);
    return l > 1e-5 ? g / l : float2(0, -1);
}

// The way out, with corners at least as wide as the rim: with the real ones the direction jumps along the diagonal.
float2 outwards(float2 p)
{
    float2 q = (p - centre) / scale;
    float r = min(max(radius, rim), min(halfSize.x, halfSize.y));
    float2 u = abs(q) - halfSize + r, n = max(u, 0);
    float l = length(n);
    float2 g = l > 1e-3 ? n / l : u.x > u.y ? float2(1, 0) : float2(0, 1);
    return g * float2(q.x < 0 ? -1 : 1, q.y < 0 ? -1 : 1);
}

// The picture bent by (1-t)^2, which ends with a finite slope at the edge: it squeezes the picture about twice there.
// Seven tints from red to blue make a continuous rainbow, with no separate copies.
float3 bent(float2 p, float d, float2 way)
{
    float t = saturate(max(-d, 0) / rim), m = frost * lerp(.12, 1, smoothstep(0, 1, t));
    float2 move = way * (1 - t) * (1 - t) * strength;
    float3 sum = 0, total = 0;
    [unroll] for (int k = 0; k < 7; k++)
    {
        float w = k / 3.0 - 1;
        float3 q = w - float3(-.6, 0, .6);
        q = exp(-q * q / .35);
        float2 a = p + move * (1 + w * rainbow);
        sum += lerp(N(a), S(a), m) * q; total += q;
    }
    return sum / total;
}

float3 glass(float2 p, float sd)
{
    float d = max(-sd, 0), t = saturate(d / rim);
    float2 g = slope(p);
    float3 c = 0;
    if (t >= 1)
        c = lerp(N(p), S(p), frost);
    else
    {
        // Four samples inside the pixel, in the direction the lens squeezes.
        float2 way = outwards(p);
        [unroll] for (int k = 0; k < 4; k++)
        {
            float o = (k + .5) / 4 - .5;
            c += bent(p + way * o, sd + o, way) / 4;
        }
    }
    c = saturate(lerp(dot(c, float3(.2126, .7152, .0722)), c, saturation));
    c = lerp(c, tint.rgb, lerp(tint.a, max(tint.a, inside.x), smoothstep(0, 16 * dpi, d)));
    c *= 1 - .16 * pow(1 - t, 3); // thickness: a little darker where the rim turns
    // Fixed light from the top left, and its reflection on the other side.
    float axis = dot(g, normalize(float2(-.45, -.89)));
    float hair = exp(-d / (1.1 * dpi)), halo = exp(-d / (5 * dpi));
    float light = edgeLight * (hair * (.18 + .82 * pow(saturate(axis), 1.6) + .5 * pow(saturate(-axis), 2.4)) + halo * .16 * saturate(axis));
    // The pointer lights the rim near it, and a soft veil inside the glass.
    float2 v = mouse - p;
    float far = length(v);
    light += pointerLight * presence * (exp(-far / (95 * dpi)) * (hair * 1.35 + halo * .38 * (.4 + .6 * abs(dot(g, v / max(far, 1)))))
        + .11 * exp(-far * far / (2 * 80 * 80 * dpi * dpi)));
    return c + (1 - c) * saturate(light);
}

float4 lens(float4 pos : SV_Position) : SV_Target
{
    float2 p = pos.xy;
    float d = dist(p), cover = 1 - smoothstep(-.75, .75, d);
    float so = max(dist(p - float2(0, 7 * dpi)), 0) / (20 * dpi), dark = shadow * exp(-so * so * 2.2);
    float3 c = 0;
    if (cover > .001)
        c = glass(p, d) + (frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453) - .5) / 255; // no steps in the gradients
    return float4(saturate(c) * cover, 1 - (1 - cover) * (1 - dark));
}
