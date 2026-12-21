// Lake water for the evolution replay: gentle waves, fresnel, sun glint, soft shadows, fog.
// The sea and big lakes (planet runs) also get surf: lines of foam rolling in to the beach and the waterline washing up
// and back down the sand. Now and then a stretch of coast glows at night where the waves break (bioluminescent plankton).
// uv0 (planet): distance from shore (> 0 in the water), size of this body of water, 1 = valid, near a river's mouth (no surf)
// Planet, level water (_EvoLevel.x on: EvoWorld.Level): the mesh is a fixed shell over the ground's grid; each vertex is
// lifted to the standing water's level from a texture (EvoLevel.hlsl), which dips just under the ground where there is no
// water, so the ground itself cuts the shoreline where the two meet (no surface can hang over dry land). uv0 is unused:
// the shore's distance, the water's size and the river mouths come from the textures.
Shader "Evolution/Water"
{
    Properties
    {
        _Shallow ("Shallow colour (palette 41)", Color) = (0.055, 0.686, 0.608, 1)
        _Deep ("Deep colour (palette 39)", Color) = (0.043, 0.369, 0.396, 1)
        _Opacity ("Opacity", Range(0, 1)) = 0.78
        _WaveHeight ("Wave height", Range(0, 0.5)) = 0.14
        _Foam ("Foam colour (palette 8)", Color) = (0.86, 0.93, 0.92, 1)
        _GlowCol ("Plankton glow (palette 42)", Color) = (0.2, 0.9, 0.8, 1)
        _Surf ("Surf strength", Range(0, 2)) = 1
        _SurfSize ("Water size for full surf", Range(1, 60)) = 14
        _Plankton ("Plankton glow", Range(0, 3)) = 1
        _Absorb ("How quickly the water closes over the bed (per unit)", Range(0.05, 4)) = 0.45
        _Bend ("Refraction", Range(0, 0.2)) = 0.04
        _Ripple ("Ripples", Range(0, 1)) = 0.2
        _Rim ("Foam rim where it meets things", Range(0, 0.5)) = 0.12
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "EvoGlowLights.hlsl"
            #include "EvoCurve.hlsl"
            #include "EvoClimate.hlsl"
            #include "EvoStyle.hlsl"
            #include "EvoShore.hlsl"
            #include "EvoLevel.hlsl"
            #include "EvoWaterStyle.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            float _EvoWaterSoft;                 // 1: the camera has a depth texture (EvoReplayDirector)

            CBUFFER_START(UnityPerMaterial)
                half4 _Shallow;
                half4 _Deep;
                half _Opacity;
                half _WaveHeight;
                half4 _Foam;
                half4 _GlowCol;
                half _Surf, _SurfSize, _Plankton;
                half _Absorb, _Bend, _Ripple, _Rim;
            CBUFFER_END


            struct Attributes { float4 positionOS : POSITION; float4 uv0 : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float fogFactor : TEXCOORD2;
                float4 shore : TEXCOORD3;          // distance from shore, surf amount (0 small or old water), 1 valid, how big the water is (0..1)
            };

            // the swash: the waterline runs up the beach and back, every few seconds
            float Swash(float d, float t) { return sin(t * 0.85 - d * 0.9); }

            float wave(float2 p, float t)
            {
                return sin(p.x * 0.35 + t * 1.1) * 0.6 + sin(p.y * 0.27 - t * 0.8) * 0.5 + sin((p.x + p.y) * 0.9 + t * 2.1) * 0.25;
            }

            Varyings VertCore(float3 p, float4 uv0)
            {
                Varyings o;
                if (_EvoPlanetR > 0 && _EvoLevel.x > 0.5)
                {
                    // level water: up to the water's level here; the shore's distance and the river mouths from the shore field
                    float2 lv = EvoLevelAt(p);
                    float4 sh = _EvoShoreOn > 0.5 ? EvoShore(p) : float4(20, 20, 20, 20);
                    p = normalize(p) * (length(p) + lv.x);
                    uv0 = float4(sh.x, lv.y, 1, 1 - smoothstep(0, 1, (sh.y - 3) / 9));
                }
                float t = _Time.y;
                float h = wave(p.xz, t) * _WaveHeight;
                float hx = wave(p.xz + float2(0.5, 0), t) * _WaveHeight - h;
                float hz = wave(p.xz + float2(0, 0.5), t) * _WaveHeight - h;
                float surf = uv0.z > 0.5 ? saturate(uv0.y / _SurfSize) * _Surf : 0;
                surf *= 1 - saturate(uv0.w);                      // no surf rolling in across a river's mouth
                o.shore = float4(uv0.x, surf, uv0.z, uv0.z > 0.5 ? saturate(uv0.y / _SurfSize) : 0);
                if (_EvoPlanetR > 0)
                {
                    float3 upv = normalize(p);
                    // near a big water's shore the surface surges up the sand and drains back (the edge laps)
                    float nearShore = 1 - smoothstep(0.5, 5, abs(uv0.x - 0.5));
                    h += Swash(uv0.x, _Time.y) * 0.1 * surf * nearShore;
                    p += upv * h;                                  // waves rise along the local up on the planet
                    o.normalWS = upv;
                }
                else
                {
                    p.y += h;
                    o.normalWS = normalize(float3(-hx * 2, 1, -hz * 2));
                }
                p = EvoCurve(p);                                    // the globe bend (flat runs)
                o.positionWS = p;
                o.positionCS = TransformWorldToHClip(p);
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            Varyings vert(Attributes v) { return VertCore(TransformObjectToWorld(v.positionOS.xyz), v.uv0); }

            // x: the shore's signed distance, y: distance from the nearest river's edge
            float2 ShoreSd(float3 pw) { return EvoShore(pw).xy; }

            half4 frag(Varyings i) : SV_Target
            {
                // smooth, softly rippling (the stylized CG look; it used to be one flat normal per triangle)
                float3 n = EvoWaterRipple(i.positionWS, normalize(i.normalWS), _Time.y, _Ripple);
                half rainRing = EvoRainRings(n, i.positionWS, normalize(i.normalWS), _Time.y);   // drops landing
                float3 viewDir = normalize(_WorldSpaceCameraPos - i.positionWS);
                float big = _EvoPlanetR > 0 ? i.shore.w : 0;
                // the distance from the shore, per pixel where the field is up (see ShoreSd), wandering a little
                float dS = i.shore.x, rE = 20;
                if (_EvoPlanetR > 0 && _EvoShoreOn > 0.5 && i.shore.z > 0.5)
                {
                    float2 sh = ShoreSd(i.positionWS);
                    dS = sh.x + (EvoNoise3(i.positionWS * 0.6) - 0.5) * 0.5;
                    rE = sh.y;
                }
                float3 pw = i.positionWS;
                half3 up = normalize(i.normalWS);
                Light light = GetMainLight(TransformWorldToShadowCoord(pw));
                half shadow = EvoWaterShadow(light, pw);
                half fres = pow(1 - saturate(dot(n, viewDir)), 4);
                half3 water = lerp(_Shallow.rgb, _Deep.rgb, 0.5 + 0.5 * saturate(1 - fres * 2));
                if (_EvoPlanetR > 0 && i.shore.z > 0.5)
                {
                    // turquoise over the shallows by the shore, deeper and darker out over the deep water
                    float deep = smoothstep(1.0, 14.0, dS);
                    water = lerp(lerp(_Shallow.rgb, water, 0.5), _Deep.rgb * lerp(1.0, 0.8, big), deep);
                }
                // seen into: the bed through the shallows, closing over into the lit water as it deepens (it used to be a
                // flat 78% see-through sheet, the same over a beach as over the deep)
                EvoUnder under = EvoWaterUnder(i.positionCS, pw, n, _Bend);
                half3 color = EvoWaterSeen(under, EvoWaterShade(water, pw, n, light, shadow, fres, 1), _Shallow.rgb, _Absorb, fres, light, shadow, _Time.y, up)
                            + EvoWaterGlint(n, viewDir, light, shadow);
                half alpha = 1;
                half3 foamCol = EvoFoamColor(_Foam.rgb, up, light, shadow);
                color = lerp(color, foamCol, EvoContactFoam(under, pw, _Time.y, _Rim) * 0.9);   // a rim round rocks, legs, the shore
                color = lerp(color, foamCol, rainRing * 0.35);                                  // the rain's rings, faintly white

                // surf (sea and big lakes): foam lines rolling in to the beach, breaking up along the shore, and a band of
                // white where the wash runs up the sand
                float d = dS, surfAmt = i.shore.y, t = _Time.y;
                if (surfAmt > 0.001)
                {
                    // cartoon foam, crisp edged (each edge a pixel wide, from fwidth): a solid band hugging the shore that runs
                    // up the sand and back, and thin lines rolling in from further out, broken into dashes and thinning as
                    // they go out. (It used to be soft gradients: blurry glowing smudges up close.) Far off, where a line
                    // gets thinner than a pixel, it fades to its average instead of flickering (CrispLine).
                    float wD = fwidth(d);
                    float swash = Swash(0, t) * 0.5 + 0.5;
                    float band = Crisp(d, 0.35 + 0.45 * swash, wD) * Crisp(-d, 1.2, wD);
                    float ph = d * 0.5 + t * 0.3;                        // lines move shoreward
                    float lineV = abs(frac(ph) - 0.5) / 0.5;            // distance from the line, in d units
                    float halfW = lerp(0.22, 0.05, saturate((d - 1.0) / 5.0));
                    float dash = Crisp(-(EvoNoise3(pw * 0.22 + float3(t * 0.04, 0, 0)) * 0.7 + EvoNoise3(pw * 0.6) * 0.3), -0.42);
                    float lines = CrispLine(lineV, halfW, wD) * dash * Crisp(-d, -1.1, wD) * Crisp(d, 6.0, wD);
                    float foam = max(band, lines) * Crisp(-surfAmt, -0.15);
                    color = lerp(color, foamCol, foam);
                    alpha = max(alpha, foam * 0.95);

                    // bioluminescence: only some stretches of coast, and only in the dark, glow where the waves break,
                    // with a few sparks flickering in the swell beyond
                    float night = smoothstep(0.55, 0.2, dot(light.color, half3(0.2126, 0.7152, 0.0722)) * saturate(dot(up, light.direction) + 0.2));
                    float patch = smoothstep(0.66, 0.85, EvoNoise3(pw / 38.0 + float3(t * 0.004, 0, 0)));
                    float spark = step(0.992, EvoHash13(floor(pw * 2.5) + floor(t * 1.5))) * (1 - smoothstep(2, 9, d));
                    float glow = patch * night * _Plankton * saturate(surfAmt) * (foam * 1.8 + spark * 1.2);
                    color += _GlowCol.rgb * glow;
                    alpha = max(alpha, saturate(glow));
                }
                // where a river runs in: its water pushes out into the lake or sea in crisp lines rolling away from the
                // mouth (the surf is held off there), thinning as they spread
                if (rE < 9 && d > -0.5)
                {
                    float tt = _Time.y;
                    float wE = fwidth(rE) * 0.9;
                    float outV = abs(frac(rE * 0.45 - tt * 0.35) - 0.5) / 0.5;
                    float halfW = lerp(0.16, 0.04, saturate(rE / 8));
                    float dash2 = Crisp(-(EvoNoise3(pw * 0.3 - float3(0, tt * 0.05, 0)) * 0.7 + EvoNoise3(pw * 0.8) * 0.3), -0.38);
                    float outL = CrispLine(outV, halfW, wE) * dash2 * Crisp(rE, 8.5) * Crisp(-rE, -0.3) * Crisp(-d, -0.6);
                    color = lerp(color, foamCol, outL * 0.9);
                    alpha = max(alpha, outL * 0.9);
                }
                if (_EvoPlanetR > 0)
                {
                    // frozen where it is cold enough: polar lakes and winter ponds turn to ice
                    float ice = smoothstep(0.13, 0.06, EvoTemperature(pw));
                    color = lerp(color, EvoIceColor(pw, up, viewDir, light, shadow), ice);
                    alpha = lerp(alpha, 1, ice);
                }
                // a little past the shore the surface fades out (it is under the bank there, except where it runs on into
                // a river's carved channel: EvoWorld.WaterArraysP)
                // (level water: the ground cuts the surface just past the shore; this fade, along the smooth shore field, draws
                // the waterline itself)
                // (level water lies flat out over the bank, so on a near-flat beach the ground meets it along its 3.2 facets:
                // the fade ends it just past the sim's shore instead)
                if (i.shore.z > 0.5) alpha *= _EvoLevel.x > 0.5 ? smoothstep(-1.0, -0.15, d) : smoothstep(-2.0, -0.6, d);   // gone before the mesh ends (its edge is the 3.2 grid's sawtooth)
                // standing water lies flat: a facet tilted far past any wave (where the level map steps, at a river's
                // mouth or a corner off its neighbours) fades out instead of showing as a bright sloping plate
                // (level water too: there a tilted facet is the step from a level down to dry ground under it, which belongs
                // under the ground: walls of white round a pocket otherwise)
                if (_EvoPlanetR > 0)
                {
                    float3 fn = normalize(cross(ddy(i.positionWS), ddx(i.positionWS)));
                    float tilt = 1 - abs(dot(fn, normalize(i.positionWS)));
                    alpha *= 1 - smoothstep(0.03, 0.08, tilt);
                }
                // a soft waterline: the water fades in over its first few tens of cm (along the view, from the scene's depth),
                // so wherever the flat surface meets the ground it feathers out instead of ending on the ground's facets
                if (_EvoWaterSoft > 0.5)
                {
                    float sceneEye = LinearEyeDepth(SampleSceneDepth(GetNormalizedScreenSpaceUV(i.positionCS)), _ZBufferParams);
                    alpha *= saturate((sceneEye - i.positionCS.w) / 0.35);
                }
                return half4(MixFog(EvoStylize(color), i.fogFactor), alpha);
            }
            ENDHLSL
        }
    }
}
