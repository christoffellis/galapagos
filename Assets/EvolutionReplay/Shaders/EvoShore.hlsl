// The water's distance fields per pixel (EvoWorld.UploadShore): one slice per cube face, the same mapping as
// EvoPlanet.FaceCoords, filtered. x: the standing water's signed distance (> 0 in it), y: distance from the edge of a
// river's last stretch where it runs into still water, z: distance from the edge of a river's last stretch where it
// joins another river (the river it joins opens its edge there: EvoRiver), w: distance from the open water of any
// river (every river strip shades by it, so where strips overlap they agree on the colour).
#ifndef EVO_SHORE_INCLUDED
#define EVO_SHORE_INCLUDED

TEXTURE2D_ARRAY(_EvoShoreSd); SAMPLER(sampler_EvoShoreSd);
float _EvoShoreOn, _EvoShoreN;

float4 EvoShoreTap(float3 s, float2 off)
{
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
    float fi = atan2(pu, pn) / HALF_PI + 0.5, fj = atan2(pv, pn) / HALF_PI + 0.5;
    return SAMPLE_TEXTURE2D_ARRAY_LOD(_EvoShoreSd, sampler_EvoShoreSd, float2(fj, fi) + off / _EvoShoreN, f, 0);
}

// four taps half a cell apart: softens the kinks bilinear filtering leaves at the cell corners
float4 EvoShore(float3 pw)
{
    float3 s = normalize(float3(pw.x, pw.z, pw.y));      // to the sim's axes (EvoPlanet.ToSim)
    return 0.25 * (EvoShoreTap(s, float2(0.5, 0.5)) + EvoShoreTap(s, float2(-0.5, 0.5)) + EvoShoreTap(s, float2(0.5, -0.5)) + EvoShoreTap(s, float2(-0.5, -0.5)));
}

#endif
