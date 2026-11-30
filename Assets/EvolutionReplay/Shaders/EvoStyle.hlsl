// The one art style every Evolution shader shares: stylized realism.
// Real light (a warm sun, a blue sky, shadows, occlusion) on simplified, painterly surfaces:
//   - soft wrapped light with a warm glow where light turns to shadow (a hint of subsurface)
//   - shadows are never grey: they fall to a cool, sky-tinted fill, so colour survives in the shade
//   - sky/ground fill follows the planet's real "up" (the radial direction), not world Y
//   - a rim of sky light on silhouettes, warmer on the sunlit side
//   - one saturation curve for everything, applied before fog
// Creatures, terrain, plants, water and clouds all go through EvoShade / EvoStylize, so nothing looks pasted in.
#ifndef EVO_STYLE_INCLUDED
#define EVO_STYLE_INCLUDED

#include "EvoClimate.hlsl"   // _EvoPlanetR (> 0 on planet runs)

half4 _EvoSkyAmbient;        // set every frame by EvoLighting
half4 _EvoGroundAmbient;

#define EVO_SATURATION 1.08  // the painterly push: richer colour than a photo, not neon
#define EVO_SHADOW_FLOOR 0.32

// "up" where the surface is: away from the planet's centre, or world up on flat runs
float3 EvoUp(float3 positionWS)
{
    return _EvoPlanetR > 0 ? normalize(positionWS) : float3(0, 1, 0);
}

half3 EvoSaturate(half3 c, half amount)
{
    half l = dot(c, half3(0.2126, 0.7152, 0.0722));
    return max(0, lerp(l.xxx, c, amount));
}

struct EvoSurface
{
    half3 albedo;
    half3 normal;
    half wrap;        // 0 hard .. 1 very soft light falloff
    half rim;         // rim light strength
    half spec;        // highlight strength (0 matte)
    half gloss;       // highlight tightness 0..1
    half sheen;       // extra rim (fur, feathers)
    half sss;         // warm glow at the terminator (skin, leaves)
};

EvoSurface EvoDefaultSurface(half3 albedo, half3 n)
{
    EvoSurface s;
    s.albedo = albedo; s.normal = n; s.wrap = 0.35; s.rim = 0.25; s.spec = 0.3; s.gloss = 0.4; s.sheen = 0; s.sss = 0.15;
    return s;
}

// shadow: 0 in shadow .. 1 lit (already including clouds); directAO / indirectAO from SSAO (1 = open)
half3 EvoShade(EvoSurface s, float3 positionWS, half3 viewDir, half3 lightDir, half3 lightColor, half shadow, half directAO, half indirectAO)
{
    half3 n = s.normal;
    half ndl = dot(n, lightDir);
    half wrapped = saturate((ndl + s.wrap) / (1 + s.wrap));
    // soft shadow edge: the lit amount eases in, so shadow boundaries read painted rather than hard
    half lit = smoothstep(0, 1, wrapped) * lerp(EVO_SHADOW_FLOOR, 1.0, shadow);
    half3 direct = lightColor * lit * directAO;

    // fill: sky above, warm bounce from the ground below, along the planet's real up
    half upness = dot(n, EvoUp(positionWS)) * 0.5 + 0.5;
    half3 fill = lerp(_EvoGroundAmbient.rgb, _EvoSkyAmbient.rgb, upness) * indirectAO;

    // the shaded side leans cool (sky colour), the lit side warm (sun colour): the stylized split
    half3 skyHue = _EvoSkyAmbient.rgb / max(1e-3, max(_EvoSkyAmbient.r, max(_EvoSkyAmbient.g, _EvoSkyAmbient.b)));
    half3 coolShade = lerp(half3(1, 1, 1), skyHue, 0.12 * (1 - lit));   // a hint: more turns foliage teal

    // warm bleed where light turns to shadow
    half terminator = saturate(1 - abs(ndl) * 2.2) * s.sss * shadow;
    half3 warmBleed = terminator * lightColor * half3(1, 0.55, 0.38);

    half3 h = normalize(lightDir + viewDir);
    half highlight = pow(saturate(dot(n, h)), 12 + 90 * s.gloss) * s.spec * shadow;

    half fres = pow(1 - saturate(dot(n, viewDir)), 3);
    half3 rimCol = lerp(_EvoSkyAmbient.rgb, lightColor * 0.9, saturate(ndl * 0.5 + 0.5) * shadow);
    half3 rim = fres * (s.rim + 0.15 * s.sheen) * indirectAO * rimCol;

    half3 color = s.albedo * (direct + fill * coolShade + warmBleed) + highlight * lightColor * 0.6 + rim;
    return EvoSaturate(color, EVO_SATURATION);
}

// for surfaces lit their own way (water, clouds): just the shared colour treatment
half3 EvoStylize(half3 color) { return EvoSaturate(color, EVO_SATURATION); }

#endif
