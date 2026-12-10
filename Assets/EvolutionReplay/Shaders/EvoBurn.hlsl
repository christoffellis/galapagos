// Fire on the land, per pixel (EvoFire uploads the burn map each frame): whatever stands in a burning cell (ground,
// grass, plants, trees, stones) catches, licks of flame running up it, then is left charred, the char fading as the
// land grows back; lava glows between dark crust plates and cools to grey rock.
//
// _EvoBurnMap: one texel per cell of the sim's fire grid (SimRun.Fire.cs: the water grid, N cells along a cube face),
// the six faces side by side, 3 across and 2 down; r flame (0..1), g char (0..1), b lava (0..1), a cooled-lava rock.
#ifndef EVO_BURN_INCLUDED
#define EVO_BURN_INCLUDED

TEXTURE2D(_EvoBurnMap); SAMPLER(sampler_EvoBurnMap);
float _EvoBurnOn;          // 0: nothing burns or is burnt anywhere (nothing is sampled)
float _EvoBurnN;           // cells along a face edge
float4 _EvoBurnCols[6];    // linear, from EvoPalette: 0 char, 1 ash, 2 lava rock, 3 flame red, 4 flame orange, 5 flame yellow

// the cell's texel at a Unity-space point: SimPlanet.CellOf (sim space is Unity's x, z, y), equal-angle cube faces
float4 EvoBurnSample(float3 pU)
{
    float3 s = float3(pU.x, pU.z, pU.y), a = abs(s);
    float3 n, u, v; float f;
    if (a.x >= a.y && a.x >= a.z)
    {
        if (s.x > 0) { f = 0; n = float3(1, 0, 0); u = float3(0, 1, 0); v = float3(0, 0, 1); }
        else         { f = 1; n = float3(-1, 0, 0); u = float3(0, 0, 1); v = float3(0, 1, 0); }
    }
    else if (a.y >= a.z)
    {
        if (s.y > 0) { f = 2; n = float3(0, 1, 0); u = float3(0, 0, 1); v = float3(1, 0, 0); }
        else         { f = 3; n = float3(0, -1, 0); u = float3(1, 0, 0); v = float3(0, 0, 1); }
    }
    else
    {
        if (s.z > 0) { f = 4; n = float3(0, 0, 1); u = float3(1, 0, 0); v = float3(0, 1, 0); }
        else         { f = 5; n = float3(0, 0, -1); u = float3(0, 1, 0); v = float3(1, 0, 0); }
    }
    float N = _EvoBurnN, pn = dot(s, n);
    float fi = (atan2(dot(s, u), pn) * 0.63661977 + 0.5) * N;     // (a / (2 QP) + 0.5) * N
    float fj = (atan2(dot(s, v), pn) * 0.63661977 + 0.5) * N;
    fi = clamp(fi, 0.5, N - 0.5); fj = clamp(fj, 0.5, N - 0.5);   // don't blend into the next face's texels
    float fx = f - 3 * floor(f / 3), fy = floor(f / 3);
    float2 uv = float2((fx * N + fj) / (3 * N), (fy * N + fi) / (2 * N));
    return SAMPLE_TEXTURE2D_LOD(_EvoBurnMap, sampler_EvoBurnMap, uv, 0);
}

float EvoBurnHash(float3 p)
{
    p = frac(p * 0.1031);
    p += dot(p, p.zyx + 31.32);
    return frac((p.x + p.y) * p.z);
}
float EvoBurnNoise(float3 p)
{
    float3 i = floor(p), f = frac(p);
    float3 w = f * f * (3 - 2 * f);
    float a = EvoBurnHash(i), b = EvoBurnHash(i + float3(1, 0, 0)), c = EvoBurnHash(i + float3(0, 1, 0)), d = EvoBurnHash(i + float3(1, 1, 0));
    float e = EvoBurnHash(i + float3(0, 0, 1)), g = EvoBurnHash(i + float3(1, 0, 1)), h = EvoBurnHash(i + float3(0, 1, 1)), k = EvoBurnHash(i + float3(1, 1, 1));
    return lerp(lerp(lerp(a, b, w.x), lerp(c, d, w.x), w.y), lerp(lerp(e, g, w.x), lerp(h, k, w.x), w.y), w.z);
}

// How much a grass blade rooted at root still stands (1 unburnt; burnt grass is gone, growing back as the char fades).
float EvoBurnGrassK(float3 root)
{
    if (_EvoBurnOn <= 0 || _EvoPlanetR <= 0) return 1;
    float4 b = EvoBurnSample(root);
    return (1 - 0.9 * saturate((b.g - 0.45) / 0.5)) * (1 - b.b);
}

// Chars albedo where the land has burnt and returns the light of flames and lava at wp (add it after the shading).
half3 EvoBurnApply(inout half3 albedo, float3 wp)
{
    if (_EvoBurnOn <= 0 || _EvoPlanetR <= 0) return 0;
    float4 b = EvoBurnSample(wp);
    if (b.r + b.g + b.b < 0.004) return 0;
    float3 up = normalize(wp);
    float t = _Time.y;
    float nz = EvoBurnNoise(wp * 0.7), fleck = EvoBurnNoise(wp * 3.3 + 17);
    // char: blackened, flecked with pale ash; cooled lava is grey rock
    float charK = saturate(b.g * 1.3 + (nz - 0.5) * 0.6);
    half3 charC = lerp(_EvoBurnCols[0].rgb, _EvoBurnCols[1].rgb, smoothstep(0.62, 0.85, fleck) * 0.8);
    charC = lerp(charC, _EvoBurnCols[2].rgb, b.a);
    albedo = lerp(albedo, charC, charK * 0.94);
    half3 emit = 0;
    // flames: tongues of fire rising up whatever burns (scrolling noise along the planet's up), ragged at the fire's edge
    float fk = saturate((b.r - 0.2 + (nz - 0.5) * 0.7) * 2.5);
    if (fk > 0)
    {
        float3 q = wp * 1.6 - up * t * 2.4;
        float lick = EvoBurnNoise(q) * 0.6 + EvoBurnNoise(q * 2.4 + 5) * 0.4;
        float flame = saturate((lick - 0.7 + 0.5 * fk) * 3.5);
        half3 fc = lerp(_EvoBurnCols[3].rgb, _EvoBurnCols[4].rgb, saturate(flame * 1.7));
        fc = lerp(fc, _EvoBurnCols[5].rgb, saturate(flame * 2 - 1));
        float flicker = 0.8 + 0.2 * sin(t * 13 + nz * 40);
        emit += fc * flame * 3.2 * flicker + _EvoBurnCols[3].rgb * fk * (0.35 + 0.15 * sin(t * 5 + fleck * 30));   // and embers glowing under it
    }
    // lava: molten, glowing through the cracks between crust plates that drift slowly
    float lk = saturate((b.b - 0.2 + (nz - 0.5) * 0.5) * 3);
    if (lk > 0)
    {
        float3 lq = wp * 0.55 + float3(t * 0.05, t * 0.02, t * 0.04);
        float plate = EvoBurnNoise(lq) * 0.7 + EvoBurnNoise(lq * 2.7 + 3) * 0.3;
        float crack = 1 - smoothstep(0.04, 0.14, abs(plate - 0.5));
        albedo = lerp(albedo, _EvoBurnCols[0].rgb, lk);
        half3 lc = lerp(_EvoBurnCols[3].rgb, _EvoBurnCols[5].rgb, crack);
        emit += lc * lk * (0.5 + 3.0 * crack) * (0.9 + 0.1 * sin(t * 2 + plate * 9));
    }
    return emit;
}
#endif
