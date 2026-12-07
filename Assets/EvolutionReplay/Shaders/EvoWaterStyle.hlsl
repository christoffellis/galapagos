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

#endif
