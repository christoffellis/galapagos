// The planet's climate, per pixel (same formulas as the sim's planet.py, uploaded by EvoPlanet each frame):
// temperature (cold poles, warm belt following the sun through the year, cooler nights, drifting fronts),
// rain bands, and clouds where it rains. Flat-world runs set _EvoPlanetR to 0 and none of this applies.
#ifndef EVO_CLIMATE_INCLUDED
#define EVO_CLIMATE_INCLUDED

float4 _EvoWeatherDir[6];     // xyz direction (Unity space), w frequency
float4 _EvoWeatherPhase[6];   // x: current phase of each wave (advanced on the CPU)
float4 _EvoSunDir;            // xyz toward the sun, w the sun's declination (season)
float _EvoPlanetR;            // planet radius; 0 on flat runs
float _EvoWarm;               // the air's greenhouse warmth, temperature units (Sim.AirEffects; 0 for Earth's air)

float EvoWave(float3 n, int k) { return sin(dot(n, _EvoWeatherDir[k].xyz) * _EvoWeatherDir[k].w + _EvoWeatherPhase[k].x); }

float EvoTemperature(float3 p)
{
    float3 n = normalize(p);
    float lat = asin(clamp(n.y, -1, 1));
    float base = max(0, cos(lat - 0.8 * _EvoSunDir.w));
    float wt = (EvoWave(n, 0) + EvoWave(n, 1) + EvoWave(n, 2)) / 3.0;
    float light = max(0, dot(n, _EvoSunDir.xyz));
    float elev = length(p) - _EvoPlanetR;                 // colder up the mountains
    return clamp(0.02 + 0.98 * pow(base, 1.6) + 0.12 * wt - 0.07 * (1 - light) - 0.02 * max(0, elev - 3) + _EvoWarm, 0, 1.1);
}

float EvoRain(float3 p)
{
    float3 n = normalize(p);
    float wr = (EvoWave(n, 3) + EvoWave(n, 4) + EvoWave(n, 5)) / 3.0;
    return saturate(0.5 + 0.7 * wr);
}

float _EvoRainForce;          // tests: rain everywhere (EvoWeatherFx.force)
// how hard it rains here, 0..1, where the rain band is wet enough to fall (wet ground, rings on the water, the drops)
float EvoRainK(float3 p) { return max(smoothstep(0.6, 0.8, EvoRain(p)), _EvoRainForce); }

float EvoCloudNoise(float3 p)
{
    float3 i = floor(p), f = frac(p);
    float3 u = f * f * (3 - 2 * f);
    float n = dot(i, float3(1, 57, 113));
    float4 h = frac(sin(float4(n, n + 1, n + 57, n + 58)) * 43758.5453);
    float4 h2 = frac(sin(float4(n + 113, n + 114, n + 170, n + 171)) * 43758.5453);
    float a = lerp(lerp(h.x, h.y, u.x), lerp(h.z, h.w, u.x), u.y);
    float b = lerp(lerp(h2.x, h2.y, u.x), lerp(h2.z, h2.w, u.x), u.y);
    return lerp(a, b, u.z);
}

// cloud cover 0..1: where the rain bands are, broken up into puffs that drift with the weather
float EvoCloud(float3 p)
{
    float3 n = normalize(p);
    float rain = EvoRain(p);
    float3 q = n * 9 + float3(_EvoWeatherPhase[3].x, _EvoWeatherPhase[4].x * 0.7, _EvoWeatherPhase[5].x * 0.5) * 0.35;
    float puff = EvoCloudNoise(q) * 0.6 + EvoCloudNoise(q * 2.3) * 0.3 + EvoCloudNoise(q * 5.1) * 0.1;
    return saturate((rain - 0.45) * 2.8 + (puff - 0.5) * 1.2);
}
#endif
