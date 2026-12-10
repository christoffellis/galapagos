// Procedural skin for the creatures, drawn per pixel in the creature's own (object) space so it moves with it.
// The mesher writes a mix of four skins into UV0 for skin vertices:
//   x fish scales (built for water), y fur, z feathers, w lizard scales
// Each makes a height pattern; that bends the normal (bump) and shades the grooves, so the surface reads
// as scaly / furry / feathered without any extra triangles. Detail fades out where it would shimmer.
// Every edge in a height pattern is soft (smoothstep over a good part of a tile, never a step): the bump is taken from
// screen-space derivatives, which go blocky and pixelated on a sharp edge.
// UV1 (CreatureBuilder.skinStyle, from the genes) says how each skin is worn:
//   x pattern scale: small bodies get bigger scales and tufts (so every size reads; chunky, cartoony)
//   y coarseness: armour (spikes, shell) -> bigger, knobbier lizard tiles with a keeled ridge down the back;
//     a heavy coat -> longer, shaggier, clumpier fur; bigger feathers
//   z wetness (built for water): glossier scales and fur; lizard skin turns smooth, glossy and warty (amphibian)
//   w the lineage's variant: round or diamond fish scales, clumped or banded fur, sleek or downy feathers, pebbly or
//     row-tiled (scute) lizard skin. Related species share it.
#ifndef EVO_SKIN_INCLUDED
#define EVO_SKIN_INCLUDED

float EvoHash1(float3 p) { return frac(sin(dot(p, float3(12.9898, 78.233, 37.719))) * 43758.5453); }
float3 EvoHash3(float3 p)
{
    p = float3(dot(p, float3(127.1, 311.7, 74.7)), dot(p, float3(269.5, 183.3, 246.1)), dot(p, float3(113.5, 271.9, 124.6)));
    return frac(sin(p) * 43758.5453);
}

float EvoNoise(float3 p)
{
    float3 i = floor(p), f = frac(p);
    float3 u = f * f * (3 - 2 * f);
    float a = EvoHash1(i), b = EvoHash1(i + float3(1, 0, 0)), c = EvoHash1(i + float3(0, 1, 0)), d = EvoHash1(i + float3(1, 1, 0));
    float e = EvoHash1(i + float3(0, 0, 1)), g = EvoHash1(i + float3(1, 0, 1)), h = EvoHash1(i + float3(0, 1, 1)), k = EvoHash1(i + float3(1, 1, 1));
    return lerp(lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y), lerp(lerp(e, g, u.x), lerp(h, k, u.x), u.y), u.z);
}

// F1, F2 distances and the nearest cell's random value
float3 EvoVoronoi(float3 p)
{
    float3 i = floor(p), f = frac(p);
    float f1 = 9, f2 = 9, id = 0;
    for (int z = -1; z <= 1; z++)
        for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            {
                float3 o = float3(x, y, z);
                float3 r = o + EvoHash3(i + o) * 0.85 - f;
                float d = dot(r, r);
                if (d < f1) { f2 = f1; f1 = d; id = EvoHash1(i + o); }
                else if (d < f2) f2 = d;
            }
    return float3(sqrt(f1), sqrt(f2), id);
}

// rows of overlapping scales wrapped round the body axis (model +x is forward): each scale's rounded free
// edge faces the tail and lies over the one behind it
float EvoScaleRows(float3 p, float along, float around, float2 shape, out float tint, out float shaft)
{
    float r = max(length(p.yz), 0.05);
    float a = atan2(p.z, p.y);
    float2 q = float2(-p.x * along, a * r * around);
    float row = floor(q.x);
    q.y += 0.5 * (row - 2 * floor(row * 0.5));          // alternate rows offset half a scale
    float col = floor(q.y);
    float2 f = frac(q);
    float d = length(float2(f.x * shape.x, (f.y - 0.5) * shape.y));
    tint = EvoHash1(float3(row, col, 7));
    shaft = saturate(1 - abs(f.y - 0.5) * 22) * saturate(1 - f.x);
    return smoothstep(0, 1, saturate(1 - d)) * smoothstep(0, 0.45, f.x);   // a soft dome rising from the overlapped edge to the free edge
}

// rows of diamond scales (ganoid, like a gar's): the same rows turned 45 degrees, each tile a pointed dome
float EvoDiamondRows(float3 p, float along, float around, out float tint)
{
    float r = max(length(p.yz), 0.05);
    float a = atan2(p.z, p.y);
    float2 q = float2(-p.x * along, a * r * around);
    float2 d = float2(q.x + q.y, q.x - q.y) * 0.7071;
    float2 c = floor(d), f = frac(d) - 0.5;
    tint = EvoHash1(float3(c, 11));
    float m = abs(f.x) + abs(f.y);                       // 0 at the tile's centre .. 0.5 at its corners
    return smoothstep(0, 1, saturate(1.15 - 2.3 * m)) * saturate(0.6 + f.x * 1.2);   // higher toward the free (tail-ward) side
}

struct EvoSkinOut { float height; float tone; float spec; float sheen; };

EvoSkinOut EvoSkin(float3 p, float4 w, float4 st)
{
    EvoSkinOut o; o.height = 0; o.tone = 1; o.spec = 0; o.sheen = 0;
    if (st.x <= 0) st = float4(1, 0, 0, 0.25);           // bodies built before the style existed: the plain look
    float k = st.x, coarse = st.y, wet = st.z, vr = st.w;
    float tint, shaft;
    if (w.x > 0.01)
    {
        // fish scales: small, glossy, edged; round (cycloid) or diamond (ganoid) by lineage; glossier the wetter
        float f = 12 * k;
        float h = vr < 0.5 ? EvoScaleRows(p, f, f, float2(1.0, 1.15), tint, shaft) : EvoDiamondRows(p, f * 0.85, f * 0.85, tint);
        o.height += w.x * h * 0.009;
        o.tone += w.x * ((h - 0.5) * 0.2 + (tint - 0.5) * 0.06);
        o.spec += w.x * (0.5 + 0.2 * wet);
    }
    if (w.y > 0.01)
    {
        // fur: fibres combed toward the tail with a soft sheen at the edges. A heavy coat grows longer, shaggier and
        // clumpier; the lineage clumps it at random or in soft bands (tabby); wet fur (an otter's) is a touch glossy
        float len = lerp(1, 0.55, coarse);
        float n = EvoNoise(p * float3(7 * len, 85, 85) * k) * 0.6 + EvoNoise(p * float3(3.5 * len, 40, 40) * k) * 0.4;
        float clump = EvoNoise(p * 9 * k);
        float shag = EvoNoise(p * float3(4 * len, 14, 14) * k);
        float tuft = vr < 0.5 ? clump : 0.5 + 0.5 * sin(p.x * 30 * k + clump * 4);
        o.height += w.y * (n * 0.004 + coarse * shag * 0.004);
        o.tone += w.y * ((n - 0.5) * 0.35 + (tuft - 0.5) * (0.12 + 0.06 * coarse) + (shag - 0.5) * 0.08 * coarse);
        o.spec += w.y * lerp(-0.5, 0.15, wet);
        o.sheen += w.y;
    }
    if (w.z > 0.01)
    {
        // feathers: overlapping rows. Sleek: long rounded vanes, each with a pale shaft and fine barbs. Downy: rounder,
        // fluffier, the shafts hidden. Bigger on a coarse (big-boned) body
        float fk = k * lerp(1, 0.75, coarse);
        float h, tone;
        if (vr < 0.5)
        {
            h = EvoScaleRows(p, 7 * fk, 10 * fk, float2(0.7, 1.7), tint, shaft);
            float barbs = 0.5 + 0.5 * sin((p.x * 140 + p.y * 60 + p.z * 60) * fk);
            h += barbs * 0.1;
            tone = (h - 0.5) * 0.25 + shaft * 0.18 + (tint - 0.5) * 0.06;
        }
        else
        {
            h = EvoScaleRows(p, 9 * fk, 12 * fk, float2(1.0, 1.25), tint, shaft);
            float fluff = EvoNoise(p * 60 * fk);
            h = h * 0.8 + fluff * 0.2;
            tone = (h - 0.5) * 0.2 + (fluff - 0.5) * 0.12 + (tint - 0.5) * 0.05;
        }
        o.height += w.z * h * 0.010;
        o.tone += w.z * tone;
        o.sheen += w.z * 0.4;
    }
    if (w.w > 0.01)
    {
        // lizard: domed tiles with dark grooves between: pebbly, or set in rows like scutes (by lineage). Armour makes
        // them bigger and knobbier with a keeled ridge of raised plates down the back. Built for water, the skin turns
        // smooth, glossy and warty instead (a frog's, a newt's)
        float lf = 15 * k * lerp(1, 0.75, coarse);
        float3 v = EvoVoronoi(p * lf);
        float tile = smoothstep(0.0, 0.32, v.y - v.x) * (0.7 + 0.3 * smoothstep(1.0, 0.0, v.x));   // pillowy, wide soft grooves
        if (vr >= 0.5)
        {
            float rows = EvoScaleRows(p, lf * 0.35, lf * 0.45, float2(0.45, 1.0), tint, shaft);
            tile = lerp(tile, rows, 0.6);
        }
        float dome = tile * (0.85 + 0.15 * coarse);
        float up = normalize(p.yz + 1e-4).x;                 // 1 along the spine .. -1 along the belly
        float keel = coarse * smoothstep(0.75, 0.95, up) * smoothstep(0.6, 0.0, v.x);
        float dryH = dome * 0.007 + keel * 0.007;
        float dryT = (tile - 0.6) * 0.3 + (v.z - 0.5) * 0.07 + keel * 0.05;
        float wetH = 0, wetT = 0;
        if (wet > 0.05)
        {
            float wart = smoothstep(0.45, 0.0, EvoVoronoi(p * lf * 0.45).x);
            wetH = wart * 0.006 + EvoNoise(p * lf * 0.3) * 0.002;
            wetT = (wart - 0.3) * 0.1;
        }
        o.height += w.w * lerp(dryH, wetH, wet);
        o.tone += w.w * lerp(dryT, wetT, wet);
        o.spec += w.w * lerp(0.05, 0.4, wet);
    }
    return o;
}

// bend a normal by a height field using its screen-space derivatives (no tangents needed)
float3 EvoBump(float3 n, float3 posWS, float height)
{
    float3 dpdx = ddx(posWS), dpdy = ddy(posWS);
    float dhx = ddx(height), dhy = ddy(height);
    float3 r1 = cross(dpdy, n), r2 = cross(n, dpdx);
    float det = dot(dpdx, r1);
    float3 grad = (dhx * r1 + dhy * r2) * sign(det);
    return normalize(abs(det) * n - grad);
}

// ---- the CG skin (Inspo/STYLE.md 11): what the alien-forest creatures wear. Rich two- and three-tone colouring, fine
// pores, dark warm creases. All in the creature's own (object) space, so it moves with it.

half3 EvoSkRgbToHsv(half3 c)
{
    half4 K = half4(0.0, -1.0 / 3.0, 2.0 / 3.0, -1.0);
    half4 p = c.g < c.b ? half4(c.bg, K.wz) : half4(c.gb, K.xy);
    half4 q = c.r < p.x ? half4(p.xyw, c.r) : half4(c.r, p.yzx);
    half d = q.x - min(q.w, q.y);
    return half3(abs(q.z + (q.w - q.y) / (6.0 * d + 1e-4)), d / (q.x + 1e-4), q.x);
}
half3 EvoSkHsvToRgb(half3 c)
{
    half3 p = abs(frac(c.xxx + half3(1.0, 2.0 / 3.0, 1.0 / 3.0)) * 6.0 - 3.0);
    return c.z * lerp(half3(1, 1, 1), saturate(p - 1.0), c.y);
}

// Mottling: the main colour (base), the body's spot colour (a deeper, hue-turned shade from its genes) and a third
// tone made here (a lighter colour turned the other way round the wheel: the reference's orange with purple and
// teal patches). The lineage variant picks the motif: soft blotches, rosettes, or fine pale speckle. amt: how
// spotted (genes); fade: 0 where a pixel covers too much for the detail (the broad colour washes stay).
half3 EvoMottle(float3 p, half3 base, half3 spot, half amt, float k, float vr, float fade)
{
    // big soft washes of the third tone over the body (they stay at a distance: they are big)
    half3 hb = EvoSkRgbToHsv(max(base, 1e-4));
    half turn = (frac(vr * 7.31) < 0.5 ? 0.13 : -0.15);
    half3 third = EvoSkHsvToRgb(half3(frac(hb.x + turn), saturate(hb.y * 1.1), saturate(hb.z * 1.18 + 0.05)));
    float3 q = p * 1.6 * k;
    float3 warp = float3(EvoNoise(q * 0.7 + 11), EvoNoise(q * 0.7 + 23), EvoNoise(q * 0.7 + 37)) - 0.5;
    float wash = smoothstep(0.42, 0.75, EvoNoise(q * 0.55 + warp * 1.4 + 3));
    half3 c = lerp(base, third, wash * 0.55 * amt);
    // the motif, at a smaller scale
    float3 r = p * 4.2 * k + warp * 1.6;
    float n1 = EvoNoise(r) * 0.65 + EvoNoise(r * 2.3 + 7) * 0.35;
    if (vr < 0.4)
    {
        // blotches of the spot colour with a darker rim, a few freckles of it between
        float b = smoothstep(0.56, 0.6, n1);
        float rim = smoothstep(0.5, 0.56, n1) - b;
        float frk = smoothstep(0.74, 0.8, EvoNoise(p * 26 * k + 5)) * (1 - b);
        c = lerp(c, spot, saturate(b + frk * 0.8) * amt * fade);
        c *= 1 - 0.35 * rim * amt * fade;
    }
    else if (vr < 0.7)
    {
        // rosettes: rings of the spot colour round paler, warmer centres
        float3 v = EvoVoronoi(p * 3.4 * k + warp * 0.6);
        float ring = smoothstep(0.2, 0.3, v.x) * (1 - smoothstep(0.42, 0.55, v.x));
        float ctr = 1 - smoothstep(0.1, 0.25, v.x);
        c = lerp(c, lerp(c, third, 0.6), ctr * amt * fade);
        c = lerp(c, spot, ring * amt * fade * 0.9);
    }
    else
    {
        // a deeper body scattered with small pale dots (the reference's dark creature with white spots)
        c = lerp(c, spot, 0.45 * amt);
        float3 v = EvoVoronoi(p * 9.0 * k);
        float dot_ = (1 - smoothstep(0.13, 0.2, v.x)) * step(0.35, v.z);
        c = lerp(c, lerp(third, half3(0.95, 0.92, 0.85), 0.55), dot_ * amt * fade);
    }
    return c;
}

// fine pores and small bumps (bare skin up close): pits and a little lumpiness, in metres
float EvoPoreH(float3 p, float k)
{
    float a = EvoNoise(p * 55 * k), b = EvoNoise(p * 120 * k + 17), c = EvoNoise(p * 14 * k + 3);
    return -smoothstep(0.62, 0.8, a) * 0.6 - smoothstep(0.66, 0.82, b) * 0.35 + c * 0.5;
}
#endif
