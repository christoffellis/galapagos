#ifndef PLANETFORGE_COMMON
#define PLANETFORGE_COMMON

// Shared by ForgeSim.compute and the render shaders. Layouts must match PlanetBuilder.GpuParticle / ForgeSim.cs.

struct Particle
{
    float3 pos; float radius;
    float3 vel; float mass;
    float temp; float comp; uint albedo; uint flags;   // flags: bit0 alive, bits 8-11 bond count, 16+ body id
};

struct Deriv
{
    float3 acc; float dT;      // acceleration from contacts and bonds, temperature rate (K/s)
    float3 nrm; float surf;    // sum of directions away from neighbours (outward normal), exposure 0 buried .. 1 alone
    float4 info;               // x worst bond strain / breaking strain, y neighbour count, z dissipated power / mass, w unused
};

#define BOND_SLOTS 12

// ---- material model from composition c: 0 volatiles (water / ice), 0.3-0.7 silicate rock, 1 iron (mirrors Materials.cs)
float MeltT(float c)  { return lerp(273.0, 1350.0, saturate(c * 4.0)) + 450.0 * saturate((c - 0.25) / 0.75); }
float VaporT(float c) { return lerp(373.0, 3200.0, saturate(c * 4.0)) + 1300.0 * saturate((c - 0.25) / 0.75); }
float HeatCap(float c) { return c < 0.5 ? lerp(4.0, 1.0, c * 2.0) : lerp(1.0, 0.5, (c - 0.5) * 2.0); }

bool Alive(Particle p) { return (p.flags & 1u) != 0u; }

// ---- colour helpers
float3 UnpackSrgb(uint c)
{
    float3 s = float3(c & 255u, (c >> 8) & 255u, (c >> 16) & 255u) / 255.0;
    return s * (s * (s * 0.305306011 + 0.682171111) + 0.012522878);   // fast sRGB -> linear
}

// Planckian colour (linear RGB, max component ~1) for a temperature in kelvin
float3 Blackbody(float T)
{
    float t = clamp(T, 600.0, 40000.0) / 100.0;
    float r = t <= 66.0 ? 1.0 : saturate(1.29293618606 * pow(t - 60.0, -0.1332047592));
    float g = t <= 66.0 ? saturate(0.39008157876 * log(t) - 0.63184144378) : saturate(1.12989086089 * pow(t - 60.0, -0.0755148492));
    float b = t >= 66.0 ? 1.0 : (t <= 19.0 ? 0.0 : saturate(0.54320678911 * log(t - 10.0) - 1.19625408914));
    float3 c = float3(r, g, b);
    c = lerp(float3(1.0, 0.05, 0.0), c, smoothstep(700.0, 1300.0, T));   // dull red at the first glow
    return c * c;   // rough sRGB -> linear
}

// emitted radiance scale: nothing below ~650 K, ~0.6 at 1500 K, ~1.3 at 2000 K, steep after
float GlowAmount(float T)
{
    return smoothstep(650.0, 1150.0, T) * min(0.25 + pow(T / 1900.0, 4.0), 30.0);
}

// false colour ramp for the heat / speed views
float3 Inferno(float x)
{
    x = saturate(x);
    float3 a = float3(0.0015, 0.0005, 0.014), b = float3(0.34, 0.06, 0.43), c = float3(0.87, 0.32, 0.22), d = float3(0.99, 0.73, 0.15), e = float3(0.99, 1.0, 0.64);
    float3 col = x < 0.25 ? lerp(a, b, x / 0.25) : x < 0.5 ? lerp(b, c, (x - 0.25) / 0.25) : x < 0.75 ? lerp(c, d, (x - 0.5) / 0.25) : lerp(d, e, (x - 0.75) / 0.25);
    return col * col;
}

float Hash11(float n) { return frac(sin(n * 12.9898) * 43758.5453); }
float Hash31(float3 p) { p = frac(p * 0.3183099 + 0.1); p *= 17.0; return frac(p.x * p.y * p.z * (p.x + p.y + p.z)); }

float ValueNoise(float3 x)
{
    float3 i = floor(x), f = frac(x); f = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(lerp(Hash31(i), Hash31(i + float3(1, 0, 0)), f.x), lerp(Hash31(i + float3(0, 1, 0)), Hash31(i + float3(1, 1, 0)), f.x), f.y),
                lerp(lerp(Hash31(i + float3(0, 0, 1)), Hash31(i + float3(1, 0, 1)), f.x), lerp(Hash31(i + float3(0, 1, 1)), Hash31(i + float3(1, 1, 1)), f.x), f.y), f.z);
}

float Fbm3(float3 p, int oct)
{
    float v = 0.0, a = 0.5, n = 0.0;
    for (int k = 0; k < oct; k++) { v += a * ValueNoise(p); n += a; p = p * 2.03 + 17.1; a *= 0.5; }
    return v / n;
}

#endif
