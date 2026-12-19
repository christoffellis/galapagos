#ifndef EVO_FLEX_INCLUDED
#define EVO_FLEX_INCLUDED

// Creatures bending (EvoCreatures.Flex): per instance, in the part's own (body) space, before its matrix.
//   mode 1, the trunk: its spine curves sideways (a C: a*u^2, an S: c*u^3) and up and down (v*u^2), u = (x - cx) * invL
//     the body's length from -1 at the rump to 1 at the chest. Every cross-section turns with the curve, so the trunk
//     bends rather than shears. A = (a, c, v, cy), B = (cx, invL, 0, 1). EvoCreatures.BendAt moves the parts fixed to it
//     (head, legs, tail, fins) the same way: keep the two in step.
//   modes 3 and 4 (the tide pool's swimmers): a wave down the body and tail, and ripples across a fin; see below and
//     PondCreatures, which mirrors them for the parts it carries.
//   mode 2, the head: the jaw drops. What lies below the mouth line (the hinge (A.xy) to the mouth (A.zw)) and forward
//     of the hinge turns down about it by B.x radians, eased over a band B.y wide about the line, so the dark lip
//     ridge stretches open like a mouth, shaded as the inside of one (dark red) the wider it gapes. Pale bits (teeth)
//     stay with the upper jaw.
#if defined(_EVO_FLEX)
UNITY_INSTANCING_BUFFER_START(EvoFlexProps)
    UNITY_DEFINE_INSTANCED_PROP(float4, _EvoFlexA)
    UNITY_DEFINE_INSTANCED_PROP(float4, _EvoFlexB)
UNITY_INSTANCING_BUFFER_END(EvoFlexProps)

// returns how much of the inside of the mouth shows at this vertex (0..1; the caller shades it, after any recolour)
half EvoFlex(inout float3 p, inout float3 n, half3 col)
{
    float4 A = UNITY_ACCESS_INSTANCED_PROP(EvoFlexProps, _EvoFlexA);
    float4 B = UNITY_ACCESS_INSTANCED_PROP(EvoFlexProps, _EvoFlexB);
    if (B.w > 0.5 && B.w < 1.5)
    {
        float u = clamp((p.x - B.x) * B.y, -1.3, 1.3);
        float zo = A.x * u * u + A.y * u * u * u, yo = A.z * u * u;
        float th = atan((2 * A.x * u + 3 * A.y * u * u) * B.y), ph = atan(2 * A.z * u * B.y);
        float st, ct, sp, cp; sincos(th, st, ct); sincos(ph, sp, cp);
        // about the spine point under p: pitch (about z), then yaw (about y, toward +z)
        float3 r = float3(0, p.y - A.w, p.z);
        r = float3(-r.y * sp, r.y * cp, r.z);
        r = float3(r.x * ct - r.z * st, r.y, r.x * st + r.z * ct);
        p = float3(p.x, A.w + yo, zo) + r;
        float3 m = float3(n.x * cp - n.y * sp, n.x * sp + n.y * cp, n.z);
        n = float3(m.x * ct - m.z * st, m.y, m.x * st + m.z * ct);
    }
    else if (B.w > 1.5 && B.w < 2.5 && abs(B.x) > 1e-4)
    {
        float2 h = A.xy, d = A.zw - A.xy;
        float L = max(length(d), 1e-5); d /= L;
        float2 q = p.xy - h;
        float below = -(d.x * q.y - d.y * q.x);              // > 0 under the mouth line
        float along = dot(d, q);
        float fore = smoothstep(-0.15 * L, 0.25 * L, along), wb = smoothstep(-B.y, B.y, below);
        float w = wb * fore;
        // teeth (pale, grey) hang from the upper jaw
        half mx = max(col.r, max(col.g, col.b)), mn = min(col.r, min(col.g, col.b));
        w *= 1 - step(0.55, mx) * step(mx - mn, 0.12 * mx);
        float a = -B.x * w, s, c; sincos(a, s, c);
        p.xy = h + float2(q.x * c - q.y * s, q.x * s + q.y * c);
        n.xy = float2(n.x * c - n.y * s, n.x * s + n.y * c);
        // the stretched band between the lips: the inside of the mouth
        float inner = 4 * wb * (1 - wb) * fore * saturate(B.x / 0.3) * (1 - step(0.55, mx) * step(mx - mn, 0.12 * mx));
        return saturate(inner * 1.2);
    }
    else if (B.w > 2.5 && B.w < 3.5)
    {
        // mode 3, a swimmer (Pond): a wave runs from the head down the tail, growing as it goes, so the body and the
        // fin fold round it ripple like a tadpole's. u = (xHead - x) * invL: 0 at the head, 1 at the tail tip.
        // A = (amplitude, wave number (radians over the length), phase, xHead), B = (turn bend, invL, 0, 3)
        float u = clamp((A.w - p.x) * B.y, 0, 1.45);              // (a veil trailing past the tail tip follows it, no wilder)
        float env = 0.12 + 0.88 * u * u, envD = 1.76 * u;
        float s, c; sincos(A.y * u - A.z, s, c);
        float zo = A.x * env * s + B.x * u * u;
        float dzdu = A.x * (envD * s + env * A.y * c) + 2 * B.x * u;
        float th = atan(-dzdu * B.y);                         // the slope along x (u runs backwards)
        float st, ct; sincos(th, st, ct);
        p = float3(p.x - p.z * st, p.y, zo + p.z * ct);
        n = float3(n.x * ct - n.z * st, n.y, n.x * st + n.z * ct);
    }
    else if (B.w > 3.5 && B.w < 4.5)
    {
        // mode 4, a rippling fin (Pond): ripples run out from its root across the membrane, bigger toward the edge.
        // A = (root xyz, amplitude), B = (wave number, phase, 0, 4)
        float2 d = p.xz - A.xz;
        float r = length(d);
        float s, c; sincos(B.x * r - B.y, s, c);
        float g = A.w * (s + r * B.x * c);                    // d(offset)/dr
        p.y += A.w * r * s;
        float2 dir = d / max(r, 1e-4);
        n = normalize(n + float3(-g * dir.x, 0, -g * dir.y) * sign(n.y + 1e-4));
    }
    return 0;
}

// The den studio's highlight for this part (EvoCreatures.partHi), packed in _EvoFlexB.z (free in every mode):
// x the warm glow (the fraction), y the strain (the whole part, in hundredths)
float2 EvoStudioHi()
{
    float z = UNITY_ACCESS_INSTANCED_PROP(EvoFlexProps, _EvoFlexB).z;
    float s = floor(z);
    return float2(saturate((z - s) / 0.99), s / 100.0);
}
#else
half EvoFlex(inout float3 p, inout float3 n, half3 col) { return 0; }
float2 EvoStudioHi() { return float2(0, 0); }
#endif

#endif
