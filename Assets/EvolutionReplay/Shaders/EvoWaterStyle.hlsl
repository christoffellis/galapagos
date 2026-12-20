// The one water look, shared by the lakes and sea (Evolution/Water) and the rivers (Evolution/River), so where a river
// runs into a lake only the shape of the water changes:
//   - one body colour (shallow turquoise .. deep teal) lit by the same sun and sky, with the land's shadow floor and its
//     drifting cloud shadows (EvoStyle), so a shadow or a cloud's shade runs on across the water's edge
//   - one sun glint and one sky reflection at grazing angles
//   - foam is drawn crisp (cartoon), in one colour, lit as the land is; a line thinner than a pixel fades to its
//     average cover instead of breaking into shimmering dashes
//   - glowing animals light the water by its colour, as they light the ground (not brighter than the bank beside it)
//   - ice where it is cold: the ground's ice colour (palette 8), lit through EvoShade
//   - patterns are taken on the world position in 3D (EvoNoise3): no seams along the planet's cube-face edges
// Needs Lighting.hlsl, EvoGlowLights.hlsl and EvoStyle.hlsl first.
#ifndef EVO_WATER_STYLE_INCLUDED
#define EVO_WATER_STYLE_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"

#define EVO_WATER_GLOSS 110       // sun glint tightness
#define EVO_WATER_GLINT 1.3       // sun glint strength

// 1 where v < edge, 0 beyond, with a one-pixel soft edge (crisp cartoon shapes at any distance). w: v's change across a
// pixel; pass it when v jumps somewhere (a frac), as fwidth there would smear a faint line along the jump.
float Crisp(float v, float edge, float w) { w = max(w, 1e-4); return saturate((edge - v) / w + 0.5); }
float Crisp(float v, float edge) { return Crisp(v, edge, fwidth(v)); }

// a line: 1 where v (distance from its middle, >= 0) < halfW. Narrower than a pixel it is drawn a pixel wide and dimmed
// to the share of the pixel it covers, so thin lines far off fade evenly instead of flickering on and off.
float CrispLine(float v, float halfW, float w)
{
    w = max(w, 1e-4);
    float hw = max(halfW, 0.5 * w);
    return Crisp(v, hw, w) * (halfW / hw);
}

float EvoHash12(float2 p)
{
    float3 p3 = frac(p.xyx * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.x + p3.y) * p3.z);
}
float EvoNoise2(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * (3 - 2 * f);
    float a = EvoHash12(i), b = EvoHash12(i + float2(1, 0)), c = EvoHash12(i + float2(0, 1)), d = EvoHash12(i + float2(1, 1));
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

// the sun's shadow on the water, 0 shaded .. 1 lit, with the clouds' shadows as the land has them
half EvoWaterShadow(Light light, float3 positionWS) { return light.shadowAttenuation * EvoCloudShadow(positionWS); }

// the water's own colour, lit: the sun (falling to the land's shadow floor in shade, not to black), the sky's fill, the
// sky reflected at grazing angles (reflK scales it: less over clear shallows, where it turned the water milky), and the
// glowing animals' light
half3 EvoWaterShade(half3 body, float3 positionWS, half3 n, Light light, half shadow, half fres, half reflK)
{
    half direct = saturate(dot(n, light.direction)) * 0.6 * lerp(EVO_SHADOW_FLOOR, 1.0, shadow);
    return body * (light.color * direct + _EvoSkyAmbient.rgb)
         + _EvoSkyAmbient.rgb * fres * 1.2 * reflK
         + EvoGlowLight(positionWS, n) * (body + 0.25 * fres);
}

// the sun's glint off the water (none in shadow)
half3 EvoWaterGlint(half3 n, half3 viewDir, Light light, half shadow)
{
    half3 h = normalize(light.direction + viewDir);
    return light.color * pow(saturate(dot(n, h)), EVO_WATER_GLOSS) * EVO_WATER_GLINT * shadow;
}

// foam (surf, white water, a river's lace), lit as the land is
half3 EvoFoamColor(half3 foam, half3 up, Light light, half shadow)
{
    return foam * (light.color * (0.5 + 0.5 * saturate(dot(up, light.direction))) * lerp(EVO_SHADOW_FLOOR, 1.0, shadow)
                 + _EvoSkyAmbient.rgb * 1.25);
}

// ice: the ground's ice colour, glossy, lit through the shared style (unsaturated: the water stylizes it with the rest)
half3 EvoIceColor(float3 positionWS, half3 up, half3 viewDir, Light light, half shadow)
{
    EvoSurface s = EvoDefaultSurface(SRGBToLinear(half3(0.780, 0.863, 0.816)), up);   // palette 8, as EvoVertexLit's ice
    s.wrap = 0.5; s.rim = 0.3; s.spec = 0.6; s.gloss = 0.8; s.sss = 0;
    return EvoShadeRaw(s, positionWS, viewDir, light.direction, light.color, shadow, 1, 1);
}

// ---- the stylized CG water (Inspo/STYLE.md section 10): you see into it. The scene behind the surface (URP's depth and
// opaque textures) gives how much water a pixel looks through; the bed shows through the shallows, bent a little by the
// ripples and tinted turquoise, and fades into the lit deep colour as the water thickens; light ripples across the
// shallow bed; and wherever the water meets something (a bank, a rock, a leg) a crisp foam rim hugs it.

// the ripples' height: two layers of noise drifting different ways
float EvoRippleH(float3 p, float t)
{
    return EvoNoise3(p * 0.9 + float3(t * 0.35, t * 0.1, t * 0.2)) * 0.6 + EvoNoise3(p * 2.3 - float3(t * 0.2, t * 0.5, t * 0.3) + 7.0) * 0.4;
}
// a smooth rippled normal about up (amp: how much they tilt it), calmer in the distance where they would only shimmer
float3 EvoWaterRipple(float3 pw, float3 up, float t, float amp)
{
    float3 t1 = normalize(cross(up, abs(up.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0))), t2 = cross(up, t1);
    float e = 0.12;
    float h0 = EvoRippleH(pw, t), h1 = EvoRippleH(pw + t1 * e, t), h2 = EvoRippleH(pw + t2 * e, t);
    float far = saturate(1 - length(fwidth(pw)) * 4);
    return normalize(up - (t1 * (h1 - h0) + t2 * (h2 - h0)) / e * amp * far);
}

// ---- rain on the water: rings spreading from where the drops land, where it rains (EvoClimate.hlsl EvoRain), not
// where it snows, and only while the rain is falling round the camera (_EvoRainShow, EvoWeatherFx, eased). Each cell of
// a 3D grid (cut by the surface) holds one drop at a time: it lands at a random spot, its ring spreads and fades, then
// the next lands somewhere else in the cell. Two grids, offset, so the rings don't line up. The rings bend the normal
// (they catch the light) and return a little brightness. Gone past ~40 m, where a ring would be under a pixel.
float _EvoRainShow;

float EvoRingLayer(float3 pw, float3 up, float t, float cell, float seed, float dens, inout float3 bend)
{
    float3 c = floor(pw / cell);
    float period = 0.85 + 0.3 * EvoHash13(c + seed);
    float ph = t / period + EvoHash13(c + seed + 7.1);
    float cyc = floor(ph), tt = frac(ph);
    float3 h = float3(EvoHash13(c + cyc * 17.3 + seed), EvoHash13(c + cyc * 31.7 + seed + 3.3), EvoHash13(c + cyc * 11.1 + seed + 5.9));
    if (EvoHash13(c + cyc * 7.7 + seed + 9.4) > dens) return 0;              // no drop here this time (light rain)
    float3 ctr = (c + 0.3 + 0.4 * h) * cell;
    float3 v = pw - ctr; v -= up * dot(v, up);                                // across the surface
    float dist = length(v);
    float r = tt * 0.3 * cell, w = (0.018 + 0.03 * tt) * cell;
    float fadeT = (1 - tt) * (1 - tt);
    float x = (dist - r) / w;
    float ring = exp(-x * x) * fadeT;
    bend += (v / max(dist, 1e-4)) * (2 * x / w * ring) * 0.004 * cell;        // the slope of the ring's bump
    float splash = exp(-dist * dist / (0.0009 * cell * cell)) * smoothstep(0.18, 0.0, tt);   // the drop going in
    return ring + splash * 1.5;
}

half EvoRainRings(inout float3 n, float3 pw, float3 up, float t)
{
    if (_EvoRainShow <= 0.001 || _EvoPlanetR <= 0) return 0;
    float far = saturate(1.6 - distance(_WorldSpaceCameraPos, pw) / 25.0) * saturate(1 - length(fwidth(pw)) * 5);
    if (far <= 0.001) return 0;
    float k = _EvoRainShow * EvoRainK(pw) * smoothstep(0.1, 0.16, EvoTemperature(pw));
    if (k <= 0.001) return 0;
    float3 bend = 0;
    float b = EvoRingLayer(pw, up, t, 1.1, 0.0, 0.35 + 0.6 * k, bend)
            + EvoRingLayer(pw + 0.55, up, t * 1.13, 0.8, 41.0, 0.25 + 0.55 * k, bend);
    n = normalize(n - bend * k * far);
    return (half)saturate(b * k * far);
}

struct EvoUnder
{
    half3 bed;       // the scene under the water (refracted)
    float depth;     // how far the view travels through the water to reach it (world units)
    float edge;      // the same, straight down to the first thing under the surface (unbent: for the foam rim)
    float3 bedWS;    // where on the bed
};
// what lies under the water at this pixel. positionCS: the fragment's SV_POSITION; n: the surface normal (bends the view)
EvoUnder EvoWaterUnder(float4 positionCS, float3 pw, float3 n, float bend)
{
    EvoUnder u;
    float2 uv = GetNormalizedScreenSpaceUV(positionCS);
    float surfEye = LinearEyeDepth(positionCS.z, _ZBufferParams);
    float sceneEye = LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams);
    float thick = max(0, sceneEye - surfEye);
    // the depth texture says something is in front of this visible water pixel: it is not in the colour (a depth-only
    // or half-res mismatch). Read nothing through it: treat the water there as deep
    bool blind = sceneEye < surfEye - 0.25;
    if (blind) thick = 50;
    float rayK = length(pw - _WorldSpaceCameraPos) / max(surfEye, 1e-4);   // world length per unit of eye depth
    u.edge = blind ? 50 : thick * rayK;
    // refraction: the view bends with the ripples, more through deeper water; not where the bent view lands on
    // something in front of the water (it would pull a bank or a leg into the water)
    float3 nV = mul((float3x3)UNITY_MATRIX_V, n);
    float2 uv2 = uv + nV.xy * bend * saturate(thick * 1.5) / max(surfEye * 0.15, 1);
    float scene2 = LinearEyeDepth(SampleSceneDepth(uv2), _ZBufferParams);
    if (blind) uv2 = uv; else if (scene2 > surfEye) thick = scene2 - surfEye; else uv2 = uv;
    u.bed = SampleSceneColor(uv2);
    u.depth = blind ? 1e4 : thick * rayK;   // 1e4: closed (EvoWaterSeen)
    u.bedWS = _WorldSpaceCameraPos + (pw - _WorldSpaceCameraPos) * ((surfEye + thick) / max(surfEye, 1e-4));
    return u;
}

// light rippling across a shallow bed: thin bright lines where two drifting noise fields cross their middle value
float EvoCaustic(float3 p, float t)
{
    float a = 1 - abs(EvoNoise3(p * 1.7 + float3(t * 0.3, t * 0.2, 0)) * 2 - 1);
    float b = 1 - abs(EvoNoise3(p * 2.3 - float3(0, t * 0.25, t * 0.3) + 5.0) * 2 - 1);
    return pow(saturate(a), 10) + pow(saturate(b), 10);
}

// the water's colour, seen into: the bed (tinted toward the shallow colour as it sinks, with caustics where the sun
// reaches it) fading into `lit` (the water body, lit and reflecting the sky) as the view goes deeper. absorb: how
// quickly (per unit) the water closes over the bed
half3 EvoWaterSeen(EvoUnder u, half3 lit, half3 shallow, half absorb, half fres, Light light, half shadow, float t, float3 up)
{
    // never fully closes (the bed always shows a little: toon water), unless the bed can't be read (EvoWaterUnder 'blind')
    half a = u.depth > 1e3 ? 1 : (1 - exp(-u.depth * absorb)) * 0.82;
    half tintK = saturate(u.depth * 1.2);
    half3 bed = u.bed * lerp(half3(1, 1, 1), shallow * 1.8, tintK * 0.8);
    float fw = length(fwidth(u.bedWS));
    half caus = EvoCaustic(u.bedWS, t) * saturate(1 - fw * 3) * (1 - a) * saturate(dot(up, light.direction) * 2) * shadow;
    bed += light.color * shallow * caus * 0.6;
    // a film at the edge stays clear, even edge-on
    return lerp(bed, lit, saturate(max(a, fres * 0.55 * saturate(u.depth * 2.5))));
}

// the foam rim where the water meets anything: a crisp, wobbling band (1 on it)
float EvoContactFoam(EvoUnder u, float3 pw, float t, float width)
{
    float wob = EvoNoise3(pw * 3.0 + float3(t * 0.4, 0, t * 0.3)) * 0.6 + EvoNoise3(pw * 7.0 - float3(0, t * 0.6, 0)) * 0.4;
    return Crisp(u.edge, width * (0.6 + 0.8 * wob), fwidth(u.edge) + 1e-4);
}

#endif
