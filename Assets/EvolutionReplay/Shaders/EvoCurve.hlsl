// Globe look: the world falls away from the camera like the surface of a planet of radius R.
// Every Evolution shader bends its vertices with this (all passes, so shadows and depth match).
// Purely visual: the sim and all positions stay flat (and the world still wraps).
#ifndef EVO_CURVE_INCLUDED
#define EVO_CURVE_INCLUDED

float _EvoCurve;          // 1 / (2 R); 0 = flat. Set each frame by EvoReplayDirector
float4 _EvoCurveCenter;   // xz: where the bend is centred (the camera)

float3 EvoCurve(float3 positionWS)
{
    float2 d = positionWS.xz - _EvoCurveCenter.xz;
    positionWS.y -= dot(d, d) * _EvoCurve;
    return positionWS;
}
#endif
