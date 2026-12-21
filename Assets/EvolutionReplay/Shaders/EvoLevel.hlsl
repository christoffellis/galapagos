// The standing water's level per water cell (EvoWorld.Level): one slice per cube face (EvoPlanet.FaceCoords' mapping),
// with a border from the faces beside it, filtered. x: the water's surface height above the radius where there is
// standing water, and just under the ground elsewhere (so the surface dips under the bank and the ground cuts the
// shoreline wherever the two meet); y: how big the body of water is (its deepest distance from shore: surf).
#ifndef EVO_LEVEL_INCLUDED
#define EVO_LEVEL_INCLUDED

TEXTURE2D_ARRAY(_EvoLevelTex); SAMPLER(sampler_EvoLevelTex);
float4 _EvoLevel;                    // x on (> 0.5), y water cells across a face, z texels across a slice, w border texels

float2 EvoLevelAt(float3 pw)
{
    float3 s = normalize(float3(pw.x, pw.z, pw.y));      // to the sim's axes (EvoPlanet.ToSim)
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
    float2 uv = (float2(fj, fi) * _EvoLevel.y + _EvoLevel.w) / _EvoLevel.z;
    return SAMPLE_TEXTURE2D_ARRAY_LOD(_EvoLevelTex, sampler_EvoLevelTex, uv, f, 0).xy;
}

#endif
