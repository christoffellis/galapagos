// Fire on the land, per pixel (EvoFire uploads the burn map each frame): whatever stands in a burning cell (ground,
// grass, plants, trees, stones) catches, licks of flame running up it, then is left charred, the char fading as the
// land grows back; lava glows between dark crust plates and cools to grey rock.
//
// _EvoBurnMap: one texel per cell of the sim's fire grid (SimRun.Fire.cs: the water grid, N cells along a cube face),
// the six faces side by side, 3 across and 2 down; r flame (0..1), g char (0..1), b lava (0..1), a cooled-lava rock.
#ifndef EVO_BURN_INCLUDED
#define EVO_BURN_INCLUDED

TEXTURE2D(_EvoBurnMap); SAMPLER(sampler_EvoBurnMap);
TEXTURE2D(_EvoBurnMap0);   // the fire as of its step before; drawn blended from it to _EvoBurnMap over a step, so fronts
float _EvoBurnT;           // creep into the cells they catch rather than jumping (0 the step before .. 1 the latest)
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
    float4 b1 = SAMPLE_TEXTURE2D_LOD(_EvoBurnMap, sampler_EvoBurnMap, uv, 0);
    if (_EvoBurnT >= 0.999) return b1;
    return lerp(SAMPLE_TEXTURE2D_LOD(_EvoBurnMap0, sampler_EvoBurnMap, uv, 0), b1, _EvoBurnT);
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

// The volcanoes (EvoFire sets them each frame): xyz the crater floor's middle (Unity space), w how hard it's erupting
// (0 quiet .. 1, eased). Their cones (SimRun.ShapeVolcanoes: 55 m across the base, the crater 10 m round) are dark rock.
float4 _EvoVents[8];
float _EvoVentN;

// how much of a volcano's cone this is (0 off it .. 1 its bare upper slopes), and d, the distance to that vent
float EvoVolcanoK(float3 wp, out int vi, out float d)
{
    float k = 0; vi = -1; d = 1e5;
    int n = (int)_EvoVentN;
    for (int v = 0; v < 8; v++)
    {
        if (v >= n) break;
        float dv = distance(wp, _EvoVents[v].xyz);
        if (dv < d) { d = dv; vi = v; }
    }
    if (vi < 0 || d > 120) return 0;
    float nz = EvoBurnNoise(wp * 0.11 + 7);
    return 1 - smoothstep(24, 58, d + (nz - 0.5) * 20);
}

// How much a grass blade rooted at root still stands (1 unburnt; burnt grass is gone, growing back as the char fades;
// none grows on a volcano's bare cone).
float EvoBurnGrassK(float3 root)
{
    if (_EvoPlanetR <= 0) return 1;
    int vi; float vd;
    float vk = _EvoVentN > 0 ? EvoVolcanoK(root, vi, vd) : 0;
    float g = 1 - smoothstep(0.35, 0.75, vk);
    if (_EvoBurnOn <= 0) return g;
    float4 b = EvoBurnSample(root);
    return g * (1 - 0.9 * saturate((b.g - 0.45) / 0.5)) * (1 - b.b);
}

// A volcano's cone, on the ground (EvoVertexLit _EVO_GROUND): dark basalt and scoria, gullies running down from the
// rim, streaks of pale ash; its crater's lip glowing (brighter erupting), and fresh ash fallen round it while it
// erupts. rock: raised on the bare cone (crisp light). Returns the glow (add after the shading).
half3 EvoVolcanoGround(inout half3 albedo, float3 wp, inout half rock)
{
    if (_EvoPlanetR <= 0 || _EvoVentN <= 0) return 0;
    int vi; float d;
    float k = EvoVolcanoK(wp, vi, d);
    if (vi < 0 || d > 120) return 0;
    float e = _EvoVents[vi].w;
    float3 c = _EvoVents[vi].xyz, up = normalize(c), dv = wp - c;
    float3 h = dv - up * dot(dv, up);
    float3 e1 = normalize(cross(up, float3(0.0001, 1, 0.0002))), e2 = cross(up, e1);
    float az = atan2(dot(h, e2), dot(h, e1));
    float t = _Time.y;
    half3 emit = 0;
    float n1 = EvoBurnNoise(wp * 0.6 + 3), n2 = EvoBurnNoise(wp * 2.1 + 9);
    if (k > 0.001)
    {
        // gullies: shallow channels running straight down the cone from below the rim, wandering a little
        float g = sin(az * 15 + EvoBurnNoise(wp * 0.07 + 13) * 7 + d * 0.04);
        float gully = smoothstep(0.5, 0.95, g) * smoothstep(13, 20, d) * (1 - smoothstep(42, 58, d));
        half3 dark = half3(0.04, 0.036, 0.04), mid = half3(0.105, 0.095, 0.1), scoria = half3(0.13, 0.065, 0.05);
        half3 vc = lerp(dark, mid, n1 * 0.7 + n2 * 0.3);
        vc = lerp(vc, scoria, (1 - smoothstep(9, 15, d + (n1 - 0.5) * 4)) * 0.7);     // red-brown scoria round the crater
        vc *= (1 - 0.6 * gully) * (1 + 0.35 * smoothstep(-0.2, -0.9, g) * smoothstep(13, 20, d));   // dark gullies, paler ribs between
        // pale ash streaks down from the summit
        float streak = smoothstep(0.62, 0.9, EvoBurnNoise(float3(az * 4.5, d * 0.03, vi * 7.0)));
        vc = lerp(vc, half3(0.36, 0.34, 0.33), streak * (1 - smoothstep(18, 44, d)) * 0.55 * (1 - gully));
        albedo = lerp(albedo, vc, k * 0.94);
        rock = max(rock, k * 0.75);
        // the crater: its lip glowing (the lava inside lights it), its bowl lit red from below
        float lip = exp(-pow((d - 10.8) / 1.7, 2));
        float fl = 0.85 + 0.15 * sin(t * 1.4 + az * 3 + n1 * 6);
        emit += half3(1.0, 0.3, 0.05) * lip * (0.2 + 0.8 * e) * fl;
        emit += half3(0.9, 0.16, 0.03) * (1 - smoothstep(4, 10.5, d)) * (0.15 + 0.45 * e) * fl;
    }
    // fresh ash fallen round it while it erupts (downwind of nothing in particular: all round, patchy)
    float ashK = e * (1 - smoothstep(45, 110, d + (EvoBurnNoise(wp * 0.05) - 0.5) * 40)) * smoothstep(0.35, 0.65, EvoBurnNoise(wp * 0.25 + 5) * 0.7 + n2 * 0.3);
    albedo = lerp(albedo, half3(0.16, 0.155, 0.155), ashK * 0.7 * (1 - k));     // (the cone's own dark rock stays)
    return emit;
}

// The crust plates of a lava flow at q: 1 in the hot cracks between them, 0 on a plate
float EvoLavaCracks(float3 q, float open)
{
    float c1 = abs(EvoBurnNoise(q) - 0.5);
    float c2 = abs(EvoBurnNoise(q * 2.3 + 11) - 0.5);
    float k1 = 1 - smoothstep(0.015, 0.06 + 0.07 * open, c1);
    float k2 = 1 - smoothstep(0.01, 0.035 + 0.04 * open, c2);
    return max(k1, k2 * 0.55);
}

// Chars albedo where the land has burnt and returns the light of flames and lava at wp (add it after the shading).
// nrm: the ground's normal there (lava flows downhill along it).
half3 EvoBurnApply(inout half3 albedo, float3 wp, float3 nrm)
{
    if (_EvoBurnOn <= 0 || _EvoPlanetR <= 0) return 0;
    // the fire grid's cells are ~2 m: warp where the map is read so fronts and flows have ragged, rounded edges
    // rather than the cells' squares
    float3 wq = wp * 0.3;
    float3 warp = float3(EvoBurnNoise(wq), EvoBurnNoise(wq + 11.7), EvoBurnNoise(wq + 23.1)) - 0.5;
    float4 b = EvoBurnSample(wp + warp * 2.8);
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
    // lava: a flow with a dark crust broken into plates, the molten rock glowing through the cracks between them; the
    // plates ride slowly downhill (two layers sliding in turn, so it never stretches), the cracks wider and the glow
    // stronger in the middle of the flow, a black cooled rim at its edges
    float lv = b.b + (nz - 0.5) * 0.25;
    float lk = smoothstep(0.26, 0.4, lv);
    if (lk > 0)
    {
        float core = smoothstep(0.42, 0.92, lv);
        float3 nh = nrm - up * dot(nrm, up);
        float sl = length(nh);
        float3 flow = sl > 1e-3 ? nh / sl : 0;
        float L = 2.5 + 6.0 * saturate(sl * 3);                 // metres a cycle: faster on steep ground
        float ph = t * 0.06;
        float p0 = frac(ph), p1 = frac(ph + 0.5), w1 = abs(p0 * 2 - 1);
        float3 lq = wp * 0.42;
        float cr0 = EvoLavaCracks(lq - flow * (p0 * L * 0.42), core);
        float cr1 = EvoLavaCracks(lq - flow * (p1 * L * 0.42) + 17.3, core);
        float crack = lerp(cr0, cr1, w1);
        half3 crust = _EvoBurnCols[0].rgb * (0.55 + 0.35 * fleck);
        albedo = lerp(albedo, crust, lk);
        float hot = saturate(crack * (0.55 + 0.45 * core) + core * 0.22);
        half3 lc = lerp(_EvoBurnCols[3].rgb, _EvoBurnCols[4].rgb, saturate(hot * 1.6));
        lc = lerp(lc, _EvoBurnCols[5].rgb, saturate(hot * 2.2 - 1.2));
        float rim = smoothstep(0.0, 0.55, lk);                  // the cooled edge barely glows
        emit += lc * hot * rim * 4.0 * (0.92 + 0.08 * sin(t * 0.9 + nz * 9));
        emit += _EvoBurnCols[3].rgb * core * 0.35;              // the whole molten middle smoulders red
    }
    return emit;
}
half3 EvoBurnApply(inout half3 albedo, float3 wp) { return EvoBurnApply(albedo, wp, normalize(wp)); }
#endif
