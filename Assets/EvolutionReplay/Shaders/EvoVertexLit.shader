// Soft, clay-like lit shader for the evolution replay: creatures, terrain and plants.
// Albedo comes from vertex colours (stored sRGB); vertex alpha is glow (emissive).
// Wrap lighting + sky/ground ambient + rim + a soft highlight, soft main-light shadows, SSAO, fog.
// Works with GPU instancing (Graphics.RenderMeshInstanced) and with plain MeshRenderers.
Shader "Evolution/VertexLit"
{
    Properties
    {
        _Smoothness ("Highlight", Range(0, 1)) = 0.45
        _Wrap ("Wrap lighting", Range(0, 1)) = 0.35
        _Rim ("Rim light", Range(0, 1)) = 0.25
        _GlowBoost ("Glow strength", Range(0, 10)) = 3
        [Header(Creatures (_EVO_SKIN))]
        _ChromaCap ("Colour intensity cap (1 = off)", Range(0.2, 1)) = 1
        _SkinDetail ("Skin pattern strength", Range(0, 1)) = 1
        _SkinScale ("Skin pattern scale", Range(0.3, 2)) = 1
        [Header(Imported models (_EVO_TEXTURED))]
        _BaseMap ("Texture", 2D) = "white" {}
        _BaseColor ("Colour", Color) = (1, 1, 1, 1)
        _Tint ("Gene tint (a = amount)", Color) = (1, 1, 1, 0)
        _Cutoff ("Alpha cutoff", Range(0, 1)) = 0
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }

    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
    #include "EvoCurve.hlsl"
    #include "EvoFlex.hlsl"

    CBUFFER_START(UnityPerMaterial)
        half _Smoothness;
        half _Wrap;
        half _Rim;
        half _GlowBoost;
        half _ChromaCap, _SkinDetail, _SkinScale;
        float4 _BaseMap_ST;
        half4 _BaseColor;
        half4 _Tint;
        half _Cutoff;
    CBUFFER_END
    float _EvoRiverDebug;      // > 0: the ground shows its sand by source (r beach, g river bank, b low ground: RiverShots)
    TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);

    // imported models: their own texture (and colour), cut out where transparent (leaf cards); leaves can be re-tinted
    // by the plant's genes from the texture's brightness, so evolving lineages keep their colours
    half3 EvoTextured(float2 uv, out half alpha)
    {
        half4 t = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv) * _BaseColor;
        alpha = t.a;
        half lum = dot(t.rgb, half3(0.299, 0.587, 0.114));
        return lerp(t.rgb, lum * 1.9 * _Tint.rgb, _Tint.a);
    }

    // a colour (sRGB) eased into the world's range of colour intensity: chroma (max - min channel) up to 70% of cap
    // stays, beyond that it bends softly toward cap, so a neon pink or lime turns to the palette's richer mid tones the
    // land and plants wear while keeping its hue; greys and whites (teeth, horn, eyes) are untouched. Off at cap >= 1.
    half3 EvoTameColour(half3 srgb, half cap)
    {
        if (cap >= 0.999) return srgb;
        half mx = max(srgb.r, max(srgb.g, srgb.b)), mn = min(srgb.r, min(srgb.g, srgb.b));
        half c = mx - mn, k = cap * 0.7;
        if (c <= k) return srgb;
        half c2 = k + (cap - k) * (1 - exp(-(c - k) / (cap - k)));
        half l = dot(srgb, half3(0.2126, 0.7152, 0.0722));
        return l + (srgb - l) * (c2 / c);
    }
    ENDHLSL

    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fog
            #pragma multi_compile_local _ _EVO_SKIN
            #pragma multi_compile_local _ _EVO_SNOW
            #pragma multi_compile_local _ _EVO_GROUND
            #pragma multi_compile_local _ _EVO_SWAY
            #pragma multi_compile_local _ _EVO_BREATHE
            #pragma multi_compile_local _ _EVO_NIGHTGLOW
            #pragma multi_compile_local _ _EVO_TEXTURED
            #pragma multi_compile_local _ _EVO_RECOLOR
            #pragma multi_compile_local _ _EVO_FLEX

            // skin, texture and ground share the vertex streams (TEXCOORD0/1), so a mesh is only ever one of them:
            // the same priority as the Attributes/Varyings below. The player build compiles every keyword combination,
            // and without this the unused ones (skin + textured, textured + ground...) read fields that don't exist.
            #if defined(_EVO_SKIN)
                #undef _EVO_TEXTURED
                #undef _EVO_GROUND
            #elif defined(_EVO_TEXTURED)
                #undef _EVO_GROUND
            #endif

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "EvoGlowLights.hlsl"
            #include "EvoSkin.hlsl"
            #include "EvoClimate.hlsl"
            #include "EvoStyle.hlsl"

            #if defined(_EVO_GROUND)
            // the planet's tree cover (EvoCanopy): a latitude-longitude map, 0 open ground .. 1 under woods, kept up to date
            TEXTURE2D(_EvoCanopy); SAMPLER(sampler_EvoCanopy);
            float _EvoCanopyOn;

            // the ground's climate: EvoTemperature without the day/night swing (the ground shouldn't change colour every
            // evening), so it follows the seasons and the drifting fronts
            float EvoGroundTemperature(float3 p)
            {
                float3 un = normalize(p);
                float lat = asin(clamp(un.y, -1, 1));
                float base = max(0, cos(lat - 0.8 * _EvoSunDir.w));
                float wt = (EvoWave(un, 0) + EvoWave(un, 1) + EvoWave(un, 2)) / 3.0;
                float elev = length(p) - _EvoPlanetR;
                return clamp(0.02 + 0.98 * pow(base, 1.6) + 0.12 * wt - 0.035 - 0.02 * max(0, elev - 3), 0, 1.1);
            }

            // the ground's bumps at a point, by what it's made of (weights as in the frag); grassH out for the mottling.
            // fine (0..1) fades out the patterns too small for the pixel to show: the underwater ripples (~0.9 apart) and
            // the finest sand grain. Seen from further off they aliased into big wavy moire bands across the riverbeds.
            float EvoGroundHeight(float3 wp, float grassK, float sandK, float soilK, float rockK, float landK, float dirtK,
                                  float wetK, float canopy, float fine, out float grassH)
            {
                grassH = EvoNoise(wp * 1.5) * 0.65 + EvoNoise(wp * 3.8 + 11) * 0.28 + EvoNoise(wp * 9.0 + 23) * 0.07;
                float sandH = EvoNoise(wp * 9.0 + 3) * 0.6 + (EvoNoise(wp * 22.0 + 7) - 0.5) * 0.4 * fine + 0.2;
                float crack = 1 - abs(EvoNoise(wp * 2.2 + 31) * 2 - 1);
                float rockH = crack * crack * crack + 0.3 * EvoNoise(wp * 7.0 + 13);
                float dirtH = EvoNoise(wp * 4.5 + 17) * 0.7 + EvoNoise(wp * 11.0 + 19) * 0.3;
                float3 upv = normalize(wp);
                float3 along = normalize(cross(upv, float3(0, 1, 0)) + float3(1e-4, 0, 1e-4));
                float ripple = sin(dot(wp, along) * 7.0 + EvoNoise(wp * 0.6 + 41) * 5.0) * 0.5 + 0.5;
                return grassK * grassH * 0.15 * (1 + 0.4 * canopy)
                     + sandK * soilK * sandH * 0.03
                     + rockK * landK * rockH * 0.06
                     + dirtK * soilK * dirtH * 0.07
                     + wetK * (ripple * ripple * 0.03 * fine + sandH * 0.008);
            }
            #endif

            #if defined(_EVO_RECOLOR)
            // each animal in its own colour (EvoCreatures.Recolour): x hue turn, y saturation scale, z brightness scale,
            // w amount. Coloured skin turns with it; greys and whites (teeth, horn, eye whites) barely change
            UNITY_INSTANCING_BUFFER_START(EvoRecolProps)
                UNITY_DEFINE_INSTANCED_PROP(float4, _EvoRecol)
            UNITY_INSTANCING_BUFFER_END(EvoRecolProps)

            half3 EvoRgbToHsv(half3 c)
            {
                half4 K = half4(0.0, -1.0 / 3.0, 2.0 / 3.0, -1.0);
                half4 p = c.g < c.b ? half4(c.bg, K.wz) : half4(c.gb, K.xy);
                half4 q = c.r < p.x ? half4(p.xyw, c.r) : half4(c.r, p.yzx);
                half d = q.x - min(q.w, q.y);
                return half3(abs(q.z + (q.w - q.y) / (6.0 * d + 1e-4)), d / (q.x + 1e-4), q.x);
            }
            half3 EvoHsvToRgb(half3 c)
            {
                half3 p = abs(frac(c.xxx + half3(1.0, 2.0 / 3.0, 1.0 / 3.0)) * 6.0 - 3.0);
                return c.z * lerp(half3(1, 1, 1), saturate(p - 1.0), c.y);
            }
            half3 EvoRecolour(half3 srgb, float4 rc)
            {
                if (rc.w <= 0.0) return srgb;
                half3 hsv = EvoRgbToHsv(srgb);
                half w = saturate((hsv.y - 0.08) / 0.12) * rc.w;
                half3 o = EvoHsvToRgb(half3(frac(hsv.x + rc.x), saturate(hsv.y * rc.y), saturate(hsv.z * rc.z)));
                return lerp(srgb, o, w);
            }
            #endif

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
                #if defined(_EVO_SKIN)
                float4 skin : TEXCOORD0;          // skin texture mix: fish scales, fur, feathers, lizard
                float4 skinStyle : TEXCOORD1;     // how it's worn: pattern scale, coarseness, wetness, lineage variant
                #elif defined(_EVO_TEXTURED)
                float2 uv : TEXCOORD0;
                #elif defined(_EVO_GROUND)
                float4 ground : TEXCOORD0;        // what the ground is (EvoWorld): x sand, y rock, z under water, w bare dirt
                float4 face : TEXCOORD1;          // its triangle's flat normal (rock is drawn chiselled by it); w distance to water
                #endif
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                half4 color : TEXCOORD2;
                float fogFactor : TEXCOORD3;
                #if defined(_EVO_SKIN)
                float3 positionOS : TEXCOORD4;
                float4 skin : TEXCOORD5;
                float4 skinStyle : TEXCOORD6;
                #elif defined(_EVO_TEXTURED)
                float2 uv : TEXCOORD4;
                #elif defined(_EVO_GROUND)
                float4 ground : TEXCOORD4;
                float4 faceWS : TEXCOORD5;        // xyz the face normal, w the signed distance to water (> 0 in it)
                #endif
            };

            Varyings vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                float3 posOS = v.positionOS.xyz, nrmOS = v.normalOS;
                half mouthIn = EvoFlex(posOS, nrmOS, v.color.rgb);   // creatures: the trunk bends, the jaw drops
                float3 wp = TransformObjectToWorld(posOS);
                #if defined(_EVO_SWAY) || defined(_EVO_BREATHE)
                // motion by height above the plant's base, in world units (any model scale works)
                float3 root = TransformObjectToWorld(float3(0, 0, 0));
                float3 upv = EvoUp(root);
                float3 t1 = normalize(cross(upv, abs(upv.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0))), t2 = cross(upv, t1);
                float h = dot(wp - root, upv);
                #endif
                #if defined(_EVO_SWAY)
                {
                    // grass and flowers in the wind: tips move, roots stay; each clump has its own phase, and gusts roll
                    float k = saturate(h * 2.8); k *= k;
                    float ph = _Time.y * 1.6 + dot(root, float3(0.31, 0.17, 0.23));
                    float gust = 0.6 + 0.4 * sin(_Time.y * 0.45 + dot(root, float3(0.05, 0.03, 0.04)));
                    wp += (t1 * sin(ph) + t2 * cos(ph * 0.83)) * 0.055 * k * gust * (1.0 + max(0.0, h - 0.5) * 0.6);   // tall weed (kelp) waves wider up its length
                }
                #endif
                #if defined(_EVO_BREATHE)
                {
                    // plants breathe: crowns swell and settle slowly and lean a little in the wind (the base stays put)
                    float ph = _Time.y * 0.9 + dot(root, float3(0.13, 0.07, 0.11));
                    float yk = saturate(h / 3.0);
                    float3 rel = wp - root, lat = rel - upv * dot(rel, upv);
                    wp += lat * 0.03 * sin(ph) * yk + (t1 * sin(ph * 0.7) + t2 * cos(ph * 0.6)) * 0.025 * h * yk;
                }
                #endif
                o.positionWS = EvoCurve(wp);     // the globe bend
                o.normalWS = TransformObjectToWorldNormal(nrmOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                half3 c = v.color.rgb;
                #if defined(_EVO_RECOLOR)
                c = EvoRecolour(c, UNITY_ACCESS_INSTANCED_PROP(EvoRecolProps, _EvoRecol));
                #endif
                c = lerp(c, half3(0.30, 0.07, 0.09), mouthIn);   // an open mouth: its dark red inside (whatever its colour)
                c = EvoTameColour(c, _ChromaCap);    // (after the recolour: its saturation scale could push past the palette)
                #if !defined(UNITY_COLORSPACE_GAMMA)
                c = SRGBToLinear(c);
                #endif
                o.color = half4(c, v.color.a);
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                #if defined(_EVO_SKIN)
                o.positionOS = v.positionOS.xyz;
                o.skin = v.skin;
                o.skinStyle = v.skinStyle;
                #elif defined(_EVO_TEXTURED)
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                #elif defined(_EVO_GROUND)
                o.ground = v.ground;
                o.faceWS = float4(TransformObjectToWorldNormal(v.face.xyz), v.face.w);
                #endif
                return o;
            }

            half4 frag(Varyings i, bool front : SV_IsFrontFace) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                half glowA = i.color.a;
                #if defined(_EVO_TEXTURED)
                half texA;
                half3 texCol = EvoTextured(i.uv, texA);
                clip(texA - _Cutoff);
                if (!front) n = -n;                                  // two-sided leaf cards light from the side you see
                glowA = 0;
                #endif
                float3 viewDir = normalize(_WorldSpaceCameraPos - i.positionWS);
                Light light = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half shadow = light.shadowAttenuation * light.distanceAttenuation;

                half directAO = 1, indirectAO = 1;
                #if defined(_SCREEN_SPACE_OCCLUSION)
                AmbientOcclusionFactor ao = GetScreenSpaceAmbientOcclusion(GetNormalizedScreenSpaceUV(i.positionCS));
                directAO = ao.directAmbientOcclusion;
                indirectAO = ao.indirectAmbientOcclusion;
                #endif

                half3 albedo = i.color.rgb;
                float3 dbgSand = 0; float dbgOn = 0;
                #if defined(_EVO_TEXTURED)
                albedo = texCol;
                #endif
                half specK = 1, sheen = 0;
                #if defined(_EVO_SKIN)
                {
                    // fade the detail out where a pixel covers several scales (no shimmer at a distance), sooner for a finer
                    // pattern (skinStyle.x)
                    // _SkinScale / _SkinDetail: the creatures wear their skins chunky and soft, a pattern painted on clay
                    // rather than fine realistic relief (it set them apart from the smooth, big-shaped plants and land)
                    float4 style = i.skinStyle;
                    if (style.x > 0) style.x *= _SkinScale;
                    float fw = length(fwidth(i.positionOS));
                    float fade = saturate(1.8 - fw * 34 * max(1, style.x)) * saturate(dot(i.skin, 1) * 4) * _SkinDetail;
                    EvoSkinOut sk = EvoSkin(i.positionOS, i.skin, style);
                    if (fade > 0.001)
                    {
                        // the bump from the pattern's height a small step either way along the surface (object space), not
                        // from screen-space derivatives: those are shared by each 2x2 block of pixels and turned the
                        // pattern blocky. The step grows with the pixel's footprint, which also smooths the pattern
                        // as it shrinks into the distance instead of letting it alias.
                        float3 nO = TransformWorldToObjectNormal(n);
                        float3 t1 = normalize(cross(nO, abs(nO.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0)));
                        float3 t2 = cross(nO, t1);
                        float e = clamp(fw * 0.75, 0.0015, 0.02);
                        float h1 = EvoSkin(i.positionOS + t1 * e, i.skin, style).height;
                        float h2 = EvoSkin(i.positionOS + t2 * e, i.skin, style).height;
                        float3 grad = (t1 * (h1 - sk.height) + t2 * (h2 - sk.height)) / e;
                        n = TransformObjectToWorldNormal(normalize(nO - grad * fade));
                    }
                    albedo *= lerp(1, saturate(sk.tone), fade);
                    specK = max(0.1, 1 + sk.spec * fade);
                    sheen = sk.sheen * fade;
                }
                #endif
                half groundRock = 0;
                #if defined(_EVO_GROUND)
                {
                    // The ground. Colour: the baked base (EvoWorld: grass greening by water, bare patches, beaches, rock)
                    // tinted live by the climate (khaki in the hot belt, pale sage toward the cold, icy at the poles; snow
                    // is _EVO_SNOW's) and darkened to forest floor under the woods (EvoCanopy), so it follows the seasons,
                    // the fronts and the woods as they spread or die. Texture by what it is, fading with distance (no
                    // shimmer far off): grass soft and lumpy, sand finely grained, rock hard and cracked, bare earth
                    // crumbly, the bed under water in still ripples. No branches around the bump: it needs derivatives.
                    float3 wp = i.positionWS;
                    dbgOn = 1;
                    float gfade = saturate(1.6 - distance(_WorldSpaceCameraPos, wp) / 45);
                    float sandK = saturate(i.ground.x), rockK = saturate(i.ground.y), wetK = saturate(i.ground.z), dirtK = saturate(i.ground.w);
                    // break the rock's edge up with a little noise, so it wanders instead of following the triangles
                    float edgeN = EvoNoise(wp * 0.45 + 51) * 0.7 + EvoNoise(wp * 1.3 + 53) * 0.3;
                    float rockE = saturate(rockK + (edgeN - 0.5) * 0.9 * saturate(rockK * (1 - rockK) * 4));
                    albedo = lerp(albedo, SRGBToLinear(half3(0.498, 0.439, 0.541)), saturate(rockE - rockK) * 0.8);   // palette 6
                    rockK = rockE;
                    groundRock = rockK;
                    if (_EvoPlanetR > 0)
                    {
                        // the shore, per pixel from the distance to the water (EvoWorld bakes only that per corner: the
                        // beach and the wet bed baked per corner zigzagged along the triangles). A little noise lets it
                        // wander instead of running in straight segments.
                        float wd = i.faceWS.w + (EvoNoise(wp * 0.35 + 61) - 0.5) * 1.2 + (EvoNoise(wp * 1.1 + 67) - 0.5) * 0.4;
                        float wetS = smoothstep(-0.2, 0.2, wd);
                        float beach = saturate((wd + 2.6) / 1.8) * (1 - wetS) * (1 - rockK);
                        half3 sandC = SRGBToLinear(half3(0.992, 0.796, 0.69));         // palette 63
                        half3 bedC = SRGBToLinear(half3(0.565, 0.527, 0.470));         // sand and palette 35 mud, as EvoWorld's
                        // low ground is sand too (EvoWorld bakes it only where it's cold enough for ice instead)
                        float hh = length(wp) - _EvoPlanetR + (EvoNoise(wp * 0.5 + 81) - 0.5) * 0.25;
                        float warm = smoothstep(0.15, 0.19, EvoGroundTemperature(wp));
                        // (ground.z on the planet: distance from the nearest river's edge, EvoWorld.RiverEdge)
                        float riverD = i.ground.z + (EvoNoise(wp * 0.4 + 91) - 0.5) * 1.2;
                        // low ground is sand only toward a lake or the sea (inland hollows stay as they are: a spring in
                        // one sat in a sandy disc), and not by rivers (their banks are by distance, below)
                        float low = saturate((0.9 - hh) / 0.5) * smoothstep(7.0, 11.0, riverD) * (1 - smoothstep(8.0, 18.0, -i.faceWS.w));
                        float bank = 1 - smoothstep(1.5, 4.5, riverD);                           // a sandy strip along each river
                        dbgSand = float3(beach, bank, low);
                        beach = max(beach, saturate(max(low, bank)) * (1 - wetS) * (1 - rockK) * warm);
                        albedo = lerp(albedo, sandC * (0.95 + 0.1 * EvoNoise(wp * 0.8 + 71)), beach);
                        albedo = lerp(albedo, bedC, wetS);
                        // a river's bed is wet and dark under its water, damp a little way up the bank: bright beach sand there
                        // showed through as pale patches wherever the water ran thin (at junctions, bends)
                        float wetR = (1 - smoothstep(-0.5, 1.2, riverD)) * (1 - rockK);
                        float dampR = (1 - smoothstep(1.2, 3.2, riverD)) * (1 - wetR) * (1 - rockK);
                        half3 riverBedC = SRGBToLinear(half3(0.40, 0.45, 0.38));   // (matched on screen to the river's water between core and shallows)
                        albedo = lerp(albedo, riverBedC, wetR * 0.9);
                        albedo *= 1 - 0.3 * dampR;                  // wet sand along the waterline (EvoRiver ends its water ~1.4..2.5 out)
                        sandK = max(sandK, beach);
                        wetK = wetS;                 // (ground.z is the river distance on the planet, not wetness)
                        rockK *= 1 - wetS;
                    }
                    // rock is chiselled: lean toward each triangle's flat face by the rock amount (soft ground stays smooth)
                    float3 faceN = i.faceWS.xyz;
                    if (dot(faceN, faceN) > 0.25) n = normalize(lerp(n, normalize(faceN), rockK * 0.9));
                    float landK = 1 - wetK;
                    float soilK = (1 - rockK) * landK;                       // anything that isn't rock or under water
                    float grassK = (1 - sandK) * (1 - dirtK) * soilK;
                    float canopy = 0;
                    if (_EvoPlanetR > 0 && _EvoCanopyOn > 0)
                    {
                        float3 un = normalize(wp);
                        float2 cuv = float2(atan2(un.z, un.x) * 0.15915494 + 0.5, asin(clamp(un.y, -1, 1)) * 0.31830989 + 0.5);
                        canopy = SAMPLE_TEXTURE2D_LOD(_EvoCanopy, sampler_EvoCanopy, cuv, 0).r;
                    }
                    if (_EvoPlanetR > 0)
                    {
                        float T = EvoGroundTemperature(wp);
                        // palette 4 (dry khaki), 38 (tundra sage), 8 (ice), forest floor between 24 and 25
                        half3 dryC = SRGBToLinear(half3(0.671, 0.580, 0.478)), tundraC = SRGBToLinear(half3(0.698, 0.729, 0.565));
                        half3 iceC = SRGBToLinear(half3(0.780, 0.863, 0.816)), forestC = SRGBToLinear(half3(0.35, 0.31, 0.17));
                        albedo = lerp(albedo, dryC, saturate((T - 0.86) * 6) * 0.8 * grassK);
                        albedo = lerp(albedo, tundraC, saturate((0.34 - T) * 6) * soilK);
                        albedo = lerp(albedo, iceC, saturate((0.17 - T) * 10) * soilK);
                        float under = canopy * (1 - sandK) * soilK;
                        albedo = lerp(albedo, forestC, under * 0.45) * (1 - 0.12 * under);
                    }
                    // the bump from the height a small step either way along the ground, not from screen-space
                    // derivatives (shared by each 2x2 block of pixels: blocky on rock). The step grows with the pixel's
                    // footprint, which smooths the pattern into the distance instead of letting it alias.
                    float grassH, gh_;
                    float fine = smoothstep(0.25, 0.08, length(fwidth(wp)));   // the pixel's footprint on the ground
                    float h0 = EvoGroundHeight(wp, grassK, sandK, soilK, rockK, landK, dirtK, wetK, canopy, fine, grassH);
                    if (gfade > 0.001)
                    {
                        float3 t1 = normalize(cross(n, abs(n.y) < 0.9 ? float3(0, 1, 0) : float3(1, 0, 0)));
                        float3 t2 = cross(n, t1);
                        float e = clamp(length(fwidth(wp)) * 0.75, 0.01, 0.2);
                        float h1 = EvoGroundHeight(wp + t1 * e, grassK, sandK, soilK, rockK, landK, dirtK, wetK, canopy, fine, gh_);
                        float h2 = EvoGroundHeight(wp + t2 * e, grassK, sandK, soilK, rockK, landK, dirtK, wetK, canopy, fine, gh_);
                        n = normalize(n - (t1 * (h1 - h0) + t2 * (h2 - h0)) / e * gfade);
                    }
                    float mott = EvoNoise(wp * 0.9 + 5);
                    albedo *= lerp(1, (0.86 + 0.28 * mott) * (0.9 + 0.12 * grassH), gfade * soilK);
                    albedo *= lerp(1, 0.9 + 0.2 * EvoNoise(wp * 6.0 + 9), gfade * rockK);
                }
                #endif
                #if defined(_EVO_SNOW)
                if (_EvoPlanetR > 0)
                {
                    // snow settles where it is cold enough (follows the seasons and the weather) on upward faces
                    float3 upv = normalize(i.positionWS);
                    float T = EvoTemperature(i.positionWS);
                    float snow = smoothstep(0.17, 0.07, T) * saturate((dot(n, upv) - 0.35) * 2.5);
                    albedo = lerp(albedo, half3(1, 1, 1), snow);   // snow: palette 9
                }
                #endif
                shadow *= EvoCloudShadow(i.positionWS);       // cloud shadows drift over the land (and on over the water)
                // the shared style (EvoStyle.hlsl): soft wrapped sun, cool sky fill, warm terminator, rim, saturation
                EvoSurface s = EvoDefaultSurface(albedo, n);
                s.wrap = _Wrap; s.rim = _Rim; s.spec = _Smoothness * lerp(1, specK, 0.5) * 0.6;   // per-hair / per-scale highlights stay subtle (no sparkle)
                s.gloss = _Smoothness; s.sheen = sheen;
                s.sss = 0.12 + 0.5 * _Wrap;                                            // soft skin and leaves glow more at the edge
                // rock is hard: crisper light, a little shine, no soft glow at the terminator
                s.wrap *= 1 - 0.75 * groundRock; s.spec += 0.3 * groundRock; s.gloss = lerp(s.gloss, 0.7, groundRock); s.sss *= 1 - groundRock;
                half glowK = 1;
                #if defined(_EVO_NIGHTGLOW)
                // bioluminescence (plants, lichen, algae): wakes as the light goes
                glowK = _EvoPlanetR > 0 ? saturate(0.25 - dot(EvoUp(i.positionWS), _EvoSunDir.xyz) * 3) : 0.3;
                #endif
                half3 color = EvoShade(s, i.positionWS, viewDir, light.direction, light.color, shadow, directAO, indirectAO)
                            + albedo * EvoGlowLight(i.positionWS, n)
                            + albedo * glowA * _GlowBoost * glowK
                              * (0.75 + 0.25 * sin(_Time.y * 2.2 + dot(i.positionWS, float3(0.7, 0.3, 0.5)) * 1.3));   // glowing parts pulse softly
                if (_EvoRiverDebug > 0.5 && dbgOn > 0.5) color = lerp(color, dbgSand, 0.8);
                return half4(MixFog(color, i.fogFactor), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On
            ColorMask 0
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ _EVO_TEXTURED
            #pragma multi_compile_local _ _EVO_FLEX

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Shadows.hlsl"

            float3 _LightDirection;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct ShadowV { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            ShadowV vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                float3 posOS = v.positionOS.xyz, nrmOS = v.normalOS;
                EvoFlex(posOS, nrmOS, half3(0, 0, 0));
                float3 positionWS = EvoCurve(TransformObjectToWorld(posOS));
                float3 normalWS = TransformObjectToWorldNormal(nrmOS);
                ShadowV o;
                o.positionCS = ApplyShadowClamping(TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, _LightDirection)));
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                return o;
            }

            half4 frag(ShadowV i) : SV_Target
            {
                #if defined(_EVO_TEXTURED)
                half a; EvoTextured(i.uv, a); clip(a - _Cutoff);
                #endif
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ _EVO_TEXTURED
            #pragma multi_compile_local _ _EVO_FLEX

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct DepthV { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            DepthV vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                DepthV o;
                float3 posOS = v.positionOS.xyz, nrmOS = float3(0, 1, 0);
                EvoFlex(posOS, nrmOS, half3(0, 0, 0));
                o.positionCS = TransformWorldToHClip(EvoCurve(TransformObjectToWorld(posOS)));
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                return o;
            }

            half frag(DepthV i) : SV_Target
            {
                #if defined(_EVO_TEXTURED)
                half a; EvoTextured(i.uv, a); clip(a - _Cutoff);
                #endif
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            // needed so SSAO sees these surfaces
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }
            ZWrite On
            Cull [_Cull]

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile_local _ _EVO_TEXTURED
            #pragma multi_compile_local _ _EVO_FLEX

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; float2 uv : TEXCOORD1; };

            Varyings vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                float3 posOS = v.positionOS.xyz, nrmOS = v.normalOS;
                EvoFlex(posOS, nrmOS, half3(0, 0, 0));
                o.positionCS = TransformWorldToHClip(EvoCurve(TransformObjectToWorld(posOS)));
                o.normalWS = TransformObjectToWorldNormal(nrmOS);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                #if defined(_EVO_TEXTURED)
                half a; EvoTextured(i.uv, a); clip(a - _Cutoff);
                #endif
                return half4(NormalizeNormalPerPixel(i.normalWS), 0);
            }
            ENDHLSL
        }
    }
}
