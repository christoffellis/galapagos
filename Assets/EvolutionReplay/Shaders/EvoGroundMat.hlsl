// The planet floor's materials up close (EvoGroundTex.cs): soil, sand, thatch, leaf litter, rock and gravel, as tileable
// textures of tone, height and slope. No colour in them: the ground's colour stays the palette's and the climate's, and
// these say what it is made of. Heights decide who shows where two meet (stones stand out of the soil, thatch frays over
// it), so the edges are crumbly instead of airbrushed. They fade by mip map, so nothing shimmers far off.
#ifndef EVO_GROUND_MAT_INCLUDED
#define EVO_GROUND_MAT_INCLUDED

TEXTURE2D_ARRAY(_EvoGroundTex); SAMPLER(sampler_EvoGroundTex);


struct EvoGMat { half t; half h; float3 g; };    // tone -1..1 (0: the ground's own colour), height 0..1, slope (world)

EvoGMat EvoGMatFlat() { EvoGMat o; o.t = 0; o.h = 0.5; o.g = 0; return o; }
EvoGMat EvoGMatLerp(EvoGMat a, EvoGMat b, half k) { EvoGMat o; o.t = lerp(a.t, b.t, k); o.h = lerp(a.h, b.h, k); o.g = lerp(a.g, b.g, k); return o; }

// how much b shows over a at weight k (0..1), by their heights: the higher one wins first. soft: the width of the edge
half EvoGMatOver(half ha, half hb, half k, half soft) { return smoothstep(-soft, soft, (hb - ha) * 0.5 + (k * 2 - 1) * (0.5 + soft)); }

// How the textures are laid on the round world: flat sheets facing 26 ways (a cube's faces, edges and corners), each
// pixel on the sheet it faces most. Three (the usual triplanar) stretched the soil half as long again between them.
struct EvoGSides { float3 a1, b1, a2, b2; half k; };     // the nearest sheet's axes and the next one's; k: how far over to that

EvoGSides EvoGMatSides(float3 n)
{
    // the nearest face, edge and corner: only these can be the nearest two (edges and faces of a kind never meet)
    float3 a = abs(n), s = float3(n.x < 0 ? -1 : 1, n.y < 0 ? -1 : 1, n.z < 0 ? -1 : 1);
    float hi = max(a.x, max(a.y, a.z)), lo = min(a.x, min(a.y, a.z));
    float3 f = a.x >= hi ? float3(1, 0, 0) : a.y >= hi ? float3(0, 1, 0) : float3(0, 0, 1);
    float3 e = a.z <= lo ? float3(1, 1, 0) : a.y <= lo ? float3(1, 0, 1) : float3(0, 1, 1);
    f *= s; e *= s * 0.70711; float3 c = s * 0.57735;
    float mf = dot(n, f), me = dot(n, e), mc = dot(n, c);
    float3 d1 = f, d2 = e; float m1 = mf, m2 = me;
    if (me > mf) { d1 = e; d2 = f; m1 = me; m2 = mf; }
    if (mc > m1) { d2 = d1; m2 = m1; d1 = c; m1 = mc; } else if (mc > m2) { d2 = c; m2 = mc; }
    EvoGSides o;
    o.a1 = normalize(cross(d1, float3(0.31, 0.83, 0.46))); o.b1 = cross(d1, o.a1);
    o.a2 = normalize(cross(d2, float3(0.31, 0.83, 0.46))); o.b2 = cross(d2, o.a2);
    o.k = 0.5 * smoothstep(0.035, 0.0, m1 - m2);
    return o;
}

EvoGMat EvoGMatSheet(float layer, float3 p, float3 dx, float3 dy, float3 a, float3 b, float s)
{
    float4 c = SAMPLE_TEXTURE2D_ARRAY_GRAD(_EvoGroundTex, sampler_EvoGroundTex, float2(dot(p, a), dot(p, b)) * s, layer,
                                           float2(dot(dx, a), dot(dx, b)) * s, float2(dot(dy, a), dot(dy, b)) * s);
    EvoGMat o; o.t = c.r * 2 - 1; o.h = c.g; o.g = a * (2 * c.b - 1) + b * (1 - 2 * c.a);
    return o;
}

// every material wanted at a point (want > 0.004), into m, by EVO_GT_*. In one loop, not a call each: the compiler would
// copy the sampling out sixteen times over. Soil and sand are there twice, turned and at another size, changing over in
// patches (EvoGMatPair): no repeat to pick out from above. dx, dy: the position's screen derivatives; up, n: which way
// the world and the ground itself face (rock is laid on its own slope)
#define EVO_GT_SOIL 0
#define EVO_GT_SOIL2 1
#define EVO_GT_THATCH 2
#define EVO_GT_SAND 3
#define EVO_GT_SAND2 4
#define EVO_GT_LITTER 5
#define EVO_GT_GRAVEL 6
#define EVO_GT_ROCK 7

void EvoGMatAll(float3 p, float3 dx, float3 dy, float3 up, float3 n, float want[8], inout EvoGMat m[8])
{
    static const float LAYER[8] = { 0, 0, 2, 1, 1, 3, 5, 4 };
    static const float SCALE[8] = { 1 / 2.6, 1 / 3.6, 1 / 1.9, 1 / 3.4, 1 / 4.7, 1 / 2.7, 1 / 2.9, 1 / 6.0 };     // repeats a metre
    EvoGSides su = EvoGMatSides(up), sn = EvoGMatSides(n);
    [loop] for (int i = 0; i < 8; i++)
    {
        [branch] if (want[i] > 0.004)
        {
            EvoGSides w = su;
            if (i == EVO_GT_ROCK) w = sn;
            if (i == EVO_GT_SOIL2 || i == EVO_GT_SAND2)
            {   // turned 53 degrees
                float3 t = w.a1; w.a1 = t * 0.6 + w.b1 * 0.8; w.b1 = w.b1 * 0.6 - t * 0.8;
                t = w.a2; w.a2 = t * 0.6 + w.b2 * 0.8; w.b2 = w.b2 * 0.6 - t * 0.8;
            }
            EvoGMat o = EvoGMatSheet(LAYER[i], p, dx, dy, w.a1, w.b1, SCALE[i]);
            [branch] if (w.k > 0.01) o = EvoGMatLerp(o, EvoGMatSheet(LAYER[i], p, dx, dy, w.a2, w.b2, SCALE[i]), w.k);
            m[i] = o;
        }
    }
}

EvoGMat EvoGMatPair(EvoGMat a, EvoGMat b, half pick) { return EvoGMatLerp(a, b, EvoGMatOver(a.h, b.h, pick, 0.2)); }

// broad noise turned off the axes: value noise lies in rows and squares where the ground cuts its grid straight on
float EvoGNoise(float3 p)
{
    return EvoNoise(float3(dot(p, float3(0.36, 0.48, -0.80)), dot(p, float3(-0.80, 0.60, 0.0)), dot(p, float3(0.48, 0.64, 0.60))));
}

// a colour darkened or lit by a material's tone: hollows go deeper and richer, the tops paler, never grey
half3 EvoGMatTint(half3 c, half t, half k)
{
    half3 lo = c * lerp(half3(1, 1, 1), half3(0.36, 0.31, 0.32), saturate(-t * k));
    half l = dot(c, half3(0.3, 0.55, 0.15));
    return lerp(lo, lerp(lo, l.xxx, 0.18) * 1.7 , saturate(t * k));
}

#endif
