// The planet's ground as smooth splines between its grid corners (EvoWorld.Smooth): the mesh's triangles carry
// their corners' normal, colour and ground kind straight across, so every facet showed in the light and the colour.
// Instead each pixel takes them from a bicubic B-spline through the corners (4 bilinear taps per texture): curved,
// with no creases at the triangles' edges. One texel per corner, a slice per cube face (EvoPlanet.FaceCoords' mapping),
// with a border of the faces beside it so the faces join without a seam.
#ifndef EVO_GROUND_SMOOTH_INCLUDED
#define EVO_GROUND_SMOOTH_INCLUDED

TEXTURE2D_ARRAY(_EvoGroundSmN);      // xyz the smooth normal (world), w the signed distance to standing water
TEXTURE2D_ARRAY(_EvoGroundSmC);      // rgb the baked ground colour (sRGB, as the vertex colour)
TEXTURE2D_ARRAY(_EvoGroundSmK);      // what the ground is, as the mesh's TEXCOORD0 (x sand, y rock, z river edge, w dirt)
SAMPLER(sampler_EvoGroundSmN);
float4 _EvoGroundSm;                 // x on (> 0.5), y grid cells across a face, z texels across a slice, w border texels

struct EvoGroundSmS { float3 n; float wd; half3 col; float4 kind; };

EvoGroundSmS EvoGroundSmooth(float3 pw)
{
    // the face and the corner coordinates on it (as EvoShoreTap; the sim's axes are EvoPlanet.ToSim's)
    float3 s = normalize(float3(pw.x, pw.z, pw.y));
    float3 a = abs(s);
    int f; float3 F0, F1, F2;
    if (a.x >= a.y && a.x >= a.z) { f = s.x > 0 ? 0 : 1; }
    else if (a.y >= a.z) { f = s.y > 0 ? 2 : 3; }
    else { f = s.z > 0 ? 4 : 5; }
    if (f == 0) { F0 = float3(1, 0, 0); F1 = float3(0, 1, 0); F2 = float3(0, 0, 1); }
    else if (f == 1) { F0 = float3(-1, 0, 0); F1 = float3(0, 0, 1); F2 = float3(0, 1, 0); }
    else if (f == 2) { F0 = float3(0, 1, 0); F1 = float3(0, 0, 1); F2 = float3(1, 0, 0); }
    else if (f == 3) { F0 = float3(0, -1, 0); F1 = float3(1, 0, 0); F2 = float3(0, 0, 1); }
    else if (f == 4) { F0 = float3(0, 0, 1); F1 = float3(1, 0, 0); F2 = float3(0, 1, 0); }
    else { F0 = float3(0, 0, -1); F1 = float3(0, 1, 0); F2 = float3(1, 0, 0); }
    float pn = dot(s, F0), pu = dot(s, F1), pv = dot(s, F2);
    float fi = (atan2(pu, pn) / HALF_PI + 0.5) * _EvoGroundSm.y, fj = (atan2(pv, pn) / HALF_PI + 0.5) * _EvoGroundSm.y;

    // cubic B-spline in 4 bilinear taps (each tap blends two texels by the ratio of their weights)
    float2 p = float2(fj, fi) + _EvoGroundSm.w;          // texel index, centres on the integers (x: j, y: i)
    float2 i0 = floor(p), t = p - i0, t2 = t * t, t3 = t2 * t;
    float2 w0 = (1 - 3 * t + 3 * t2 - t3) / 6, w1 = (4 - 6 * t2 + 3 * t3) / 6;
    float2 w2 = (1 + 3 * t + 3 * t2 - 3 * t3) / 6, w3 = t3 / 6;
    float2 g0 = w0 + w1, g1 = w2 + w3;
    float invT = 1.0 / _EvoGroundSm.z;
    float2 h0 = (i0 - 1 + w1 / g0 + 0.5) * invT, h1 = (i0 + 1 + w3 / g1 + 0.5) * invT;
    float2 uv[4] = { float2(h0.x, h0.y), float2(h1.x, h0.y), float2(h0.x, h1.y), float2(h1.x, h1.y) };
    float wt[4] = { g0.x * g0.y, g1.x * g0.y, g0.x * g1.y, g1.x * g1.y };

    float4 N = 0, C = 0, K = 0;
    [unroll] for (int k = 0; k < 4; k++)
    {
        N += wt[k] * SAMPLE_TEXTURE2D_ARRAY_LOD(_EvoGroundSmN, sampler_EvoGroundSmN, uv[k], f, 0);
        C += wt[k] * SAMPLE_TEXTURE2D_ARRAY_LOD(_EvoGroundSmC, sampler_EvoGroundSmN, uv[k], f, 0);
        K += wt[k] * SAMPLE_TEXTURE2D_ARRAY_LOD(_EvoGroundSmK, sampler_EvoGroundSmN, uv[k], f, 0);
    }
    EvoGroundSmS o;
    o.n = normalize(N.xyz + 1e-6);
    o.wd = N.w;
    o.col = (half3)saturate(C.rgb);
    o.kind = K;
    return o;
}

#endif
