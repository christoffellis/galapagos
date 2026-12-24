// What the grass shader (EvoGrass.shader) and the ground (EvoVertexLit, _EVO_GROUND) share, so the blades and the soil
// under them agree: where the grass grows in patches, the colour each kind of grass is, and how its hue leans toward the
// woods round about. The patch mask is also worked out on the CPU (EvoGroundCover.GrassPatch / GrassCut, which places
// the clumps): keep the two alike.
#ifndef EVO_GRASS_INCLUDED
#define EVO_GRASS_INCLUDED

// the dry country (EvoArid.cs): a latitude-longitude map of aridity (1 - the climate's mean rain) from runs made with the
// rain map. Without one (_EvoAridOn 0) the dry belt is the hottest ground, as it always was. EvoArid.Dry is the CPU's.
TEXTURE2D(_EvoArid); SAMPLER(sampler_EvoArid);
float _EvoAridOn;
float EvoAridDry(float3 p, float T)
{
    if (_EvoAridOn < 0.5) return saturate((T - 0.86) * 6);
    float3 un = normalize(p);
    float2 uv = float2(atan2(un.z, un.x) * 0.15915494 + 0.5, asin(clamp(un.y, -1, 1)) * 0.31830989 + 0.5);
    float a = SAMPLE_TEXTURE2D_LOD(_EvoArid, sampler_EvoArid, uv, 0).r;
    return smoothstep(0.45, 0.85, a) * smoothstep(0.3, 0.55, T);
}

// value noise from a sin-free hash (as EvoStyle's EvoNoise3; repeated here so this file stands alone, and ported
// exactly to C# in EvoGroundCover.Noise3)
float EvoGrassHash(float3 p)
{
    p = frac(p * 0.1031);
    p += dot(p, p.zyx + 31.32);
    return frac((p.x + p.y) * p.z);
}
float EvoGrassNoise(float3 p)
{
    float3 i = floor(p), f = frac(p);
    float3 u = f * f * (3 - 2 * f);
    float a = EvoGrassHash(i), b = EvoGrassHash(i + float3(1, 0, 0)), c = EvoGrassHash(i + float3(0, 1, 0)), d = EvoGrassHash(i + float3(1, 1, 0));
    float e = EvoGrassHash(i + float3(0, 0, 1)), g = EvoGrassHash(i + float3(1, 0, 1)), h = EvoGrassHash(i + float3(0, 1, 1)), k = EvoGrassHash(i + float3(1, 1, 1));
    return lerp(lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y), lerp(lerp(e, g, u.x), lerp(h, k, u.x), u.y), u.z);
}

// the village's walkways (EvoReplayDirector.Camp.CampPaths, live play): curving paths as segments _EvoPathA[k] ->
// _EvoPathB[k] (Unity space; A.w the half width, m) and clearings _EvoPathC[k] (xyz centre, w radius), all within the
// sphere _EvoPathBound. Compared by direction (so terrain height doesn't matter) and melted together (a smooth union),
// so paths widen into the clearings they meet. On them the grass is worn away to bare earth.
#define EVO_PATH_MAX 96
#define EVO_PATHC_MAX 24
float _EvoPathN, _EvoPathCN;
float4 _EvoPathA[EVO_PATH_MAX];
float4 _EvoPathB[EVO_PATH_MAX];
float4 _EvoPathC[EVO_PATHC_MAX];
float4 _EvoPathBound;

float EvoPathSmin(float a, float b, float k) { float h = saturate(0.5 + 0.5 * (b - a) / k); return lerp(b, a, h) - k * h * (1 - h); }

// 1 on a walkway .. 0 off it (its edge fraying and wandering)
float EvoPathK(float3 p)
{
    if (_EvoPathN + _EvoPathCN < 0.5) return 0;
    float r = length(_EvoPathBound.xyz);
    float3 q = normalize(p) * r;
    if (distance(q, normalize(_EvoPathBound.xyz) * r) > _EvoPathBound.w) return 0;
    float d = 1e5;
    int n = (int)min(_EvoPathN, EVO_PATH_MAX);
    for (int k = 0; k < n; k++)
    {
        float3 a = normalize(_EvoPathA[k].xyz) * r, b = normalize(_EvoPathB[k].xyz) * r;
        float3 ab = b - a;
        float t = saturate(dot(q - a, ab) / max(dot(ab, ab), 1e-6));
        d = EvoPathSmin(d, distance(q, a + ab * t) - _EvoPathA[k].w, 0.3);
    }
    int nc = (int)min(_EvoPathCN, EVO_PATHC_MAX);
    for (int c = 0; c < nc; c++)
        d = EvoPathSmin(d, distance(q, normalize(_EvoPathC[c].xyz) * r) - _EvoPathC[c].w, 0.6);
    float wob = (EvoGrassNoise(p * 0.8 + 7.7) - 0.5) * 0.5 + (EvoGrassNoise(p * 3.1 + 2.3) - 0.5) * 0.3;
    return 1 - smoothstep(-0.2, 0.3, d + wob);
}

// the patch noise at a point of the base sphere (direction * planet radius): 0..1
float EvoGrassPatchRaw(float3 pb)
{
    return EvoGrassNoise(pb * 0.17 + 31.7) * 0.72 + EvoGrassNoise(pb * 0.45 + 3.1) * 0.28;
}

// how thick the grass is here: 1 inside a patch .. 0 bare earth between. wd: signed distance to water (< 0 on land),
// T: the ground's temperature, under: tree cover 0..1
float EvoGrassPatch(float3 pb, float wd, float T, float under)
{
    float wetness = smoothstep(-30, -6, wd), dryness = EvoAridDry(pb, T);
    float cut = lerp(0.42, 0.2, wetness) + 0.1 * dryness + 0.12 * under;
    return smoothstep(cut - 0.08, cut + 0.14, EvoGrassPatchRaw(pb)) * (1 - EvoPathK(pb));
}

// the grass's base colour here (sRGB), as EvoGroundCover's kinds: lush by water, meadow inland, golden in dry country
half3 EvoGrassBase(float wd, float T, float3 p)
{
    half3 lush = half3(0.5, 0.72, 0.2), meadow = half3(0.6, 0.74, 0.24), dry = half3(0.72, 0.7, 0.32);
    half3 c = lerp(meadow, lush, smoothstep(-30, -6, wd));
    return lerp(c, dry, EvoAridDry(p, T) * 0.8);
}

half3 EvoGrassRgbToHsv(half3 c)
{
    half4 K = half4(0.0, -1.0 / 3.0, 2.0 / 3.0, -1.0);
    half4 p = c.g < c.b ? half4(c.bg, K.wz) : half4(c.gb, K.xy);
    half4 q = c.r < p.x ? half4(p.xyw, c.r) : half4(c.r, p.yzx);
    half d = q.x - min(q.w, q.y);
    return half3(abs(q.z + (q.w - q.y) / (6.0 * d + 1e-4)), d / (q.x + 1e-4), q.x);
}
half3 EvoGrassHsvToRgb(half3 c)
{
    half3 p = abs(frac(c.xxx + half3(1.0, 2.0 / 3.0, 1.0 / 3.0)) * 6.0 - 3.0);
    return c.z * lerp(half3(1, 1, 1), saturate(p - 1.0), c.y);
}

// a grass colour (sRGB) taking on the woods' (wood: EvoCanopy rgb, sRGB; grey = few plants, no pull): any colour, so
// a pink wood's meadow is pink, a teal one's teal. Hue the short way round the wheel; saturation and value follow too.
// k: how far (0..1)
half3 EvoGrassWoodHue(half3 srgb, half3 wood, half k)
{
    half3 hsv = EvoGrassRgbToHsv(srgb);
    half3 w = EvoGrassRgbToHsv(wood);
    k *= saturate(w.y * 4.0);                           // grey (no woods about): no pull
    half dh = frac(w.x - hsv.x + 0.5) - 0.5;
    hsv.x = frac(hsv.x + dh * k);
    hsv.y = lerp(hsv.y, clamp(w.y * 1.1, 0.25, 0.8), k * 0.8);
    hsv.z = lerp(hsv.z, clamp(w.z * 1.1, hsv.z * 0.6, max(hsv.z * 1.25, 0.85)), k * 0.6);
    return EvoGrassHsvToRgb(saturate(hsv));
}

float2 EvoGrassCanopyUV(float3 p)
{
    float3 un = normalize(p);
    return float2(atan2(un.z, un.x) * 0.15915494 + 0.5, asin(clamp(un.y, -1, 1)) * 0.31830989 + 0.5);
}

#endif
