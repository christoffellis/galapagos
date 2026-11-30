// Light from glowing animals (bioluminescence) and alarm-call flashes. EvoCreatures uploads up to
// EVO_MAX_GLOW little point lights each frame (the ones nearest the camera); every Evolution shader adds
// their light, so a glowing animal lights the ground, plants, water and its neighbours, most of all at night.
#ifndef EVO_GLOW_LIGHTS_INCLUDED
#define EVO_GLOW_LIGHTS_INCLUDED

#define EVO_MAX_GLOW 64
float4 _EvoGlowPos[EVO_MAX_GLOW];   // xyz world position, w radius
float4 _EvoGlowCol[EVO_MAX_GLOW];   // rgb colour * intensity
float _EvoGlowCount;

half3 EvoGlowLight(float3 p, float3 n)
{
    half3 sum = 0;
    int count = (int)_EvoGlowCount;
    for (int k = 0; k < count; k++)
    {
        float3 d = _EvoGlowPos[k].xyz - p;
        float r = _EvoGlowPos[k].w;
        float dd = dot(d, d);
        if (dd > r * r) continue;
        float att = saturate(1 - dd / (r * r));
        att *= att;
        float ndl = saturate(dot(n, d * rsqrt(dd + 1e-4)) * 0.7 + 0.3);   // soft wrap: glow spills round shapes
        sum += _EvoGlowCol[k].rgb * (att * ndl);
    }
    return sum;
}
#endif
