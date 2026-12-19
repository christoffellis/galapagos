// The tide pool's light shafts (god rays): sunlight focused by the surface ripples into shimmering curtains that slant
// down through the water along the refracted sun. Drawn by PondScenery on a box round the pool's water (inside faces,
// no depth test) while the camera is under the surface; each pixel marches its view ray from the camera (or where it
// enters the water) to whatever stands in front (the scene's depth) or the water's edge. At each step: where that
// point's light came in through the surface (along the refracted sun), the ripple pattern there (a small tiling
// texture, two layers drifting against each other: the shimmer), the main light's shadow (rocks and plants cut the
// shafts), and the water drinking it (deeper is dimmer, far is lost in the haze). Added on top, faint by design.
Shader "Hidden/Evolution/PondRays"
{
    Properties
    {
        _RayTex ("Ripple focus pattern (tiling, r and g two layers)", 2D) = "black" {}
        _Strength ("Strength", Range(0, 4)) = 1
        _Tint ("Tint", Color) = (0.75, 1.0, 0.95, 1)
        _Scale ("Pattern scale (world units a tile)", Float) = 24
        _Clarity ("How far the shafts carry (world units)", Float) = 80
        _Surface ("Surface (world y)", Float) = 5
        _BoxMin ("Water box min", Vector) = (0, 0, 0, 0)
        _BoxMax ("Water box max", Vector) = (40, 5, 40, 0)
        _Steps ("March steps", Range(4, 32)) = 14
        _Grad ("Haze gradient (added upward, by fog)", Color) = (0, 0, 0, 0)
        _FogDen ("Fog density (exp2, as RenderSettings)", Float) = 0.02
        _MeanF ("The pattern's mean (set by PondRays)", Float) = 0.1
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-5" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "PondRays"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE2D(_RayTex); SAMPLER(sampler_RayTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _Tint, _BoxMin, _BoxMax, _RayTex_ST, _Grad;
                float _Strength, _Scale, _Clarity, _Surface, _Steps, _MeanF, _FogDen;
            CBUFFER_END
            float4 _EvoPondCurrent;     // w: the pond's clock (seconds), as the plants' sway

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 posWS : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.posWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.posWS);
                return o;
            }

            // how far the view runs before it meets something (the background: far)
            float raw01(float2 suv, float eye, float3 rd, float3 fwd)
            {
                #if UNITY_REVERSED_Z
                bool bg = SampleSceneDepth(suv) <= 1e-6;
                #else
                bool bg = SampleSceneDepth(suv) >= 1 - 1e-6;
                #endif
                return bg ? 1e4 : eye / max(dot(rd, fwd), 1e-3);
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 ro = _WorldSpaceCameraPos, rd = normalize(i.posWS - ro);
                float3 inv = 1.0 / rd;
                float3 t0 = (_BoxMin.xyz - ro) * inv, t1 = (_BoxMax.xyz - ro) * inv;
                float3 tmn = min(t0, t1), tmx = max(t0, t1);
                float tin = max(max(max(tmn.x, tmn.y), tmn.z), 0), tout = min(min(tmx.x, tmx.y), tmx.z);
                // stop at whatever stands in front
                float2 suv = i.positionCS.xy / _ScaledScreenParams.xy;
                float rawD = SampleSceneDepth(suv);
                float eye = LinearEyeDepth(rawD, _ZBufferParams);
                float3 fwd = -UNITY_MATRIX_V[2].xyz;
                tout = min(tout, eye / max(dot(rd, fwd), 1e-3));
                // the haze's own gradient: the far water brighter toward the surface, deeper below the horizon (fog is
                // one colour; this lifts it by how fogged the pixel is, by the view's height)
                float dist = raw01(suv, eye, rd, fwd);
                float fogK = 1 - exp(-(dist * _FogDen) * (dist * _FogDen));
                float3 grad = _Grad.rgb * smoothstep(-0.25, 0.75, rd.y) * fogK;
                if (tout <= tin) return half4(grad, 0);

                Light sun = GetMainLight();
                float3 L = sun.direction;                                 // toward the sun
                if (L.y <= 0.02 || _Strength <= 0) return half4(grad, 0); // (night: the moon is too faint for shafts)
                float3 Lw = refract(-L, float3(0, 1, 0), 1.0 / 1.33);     // the light's way down through the water
                if (dot(Lw, Lw) < 1e-4) Lw = float3(0, -1, 0);
                float invDown = 1.0 / max(-Lw.y, 0.2);
                float t = _EvoPondCurrent.w;
                // forward scattering: brighter looking up the shafts toward the light, never gone looking away
                float g = saturate(dot(rd, -Lw));
                float phase = 0.35 + 1.4 * g * g * g * g + 0.4 * g;

                int n = (int)_Steps;
                float len = tout - tin, dt = len / n;
                // interleaved gradient noise: the steps start at a different place each pixel (no banding), and
                // the slow shimmer hides the grain
                float jit = frac(52.9829189 * frac(dot(i.positionCS.xy, float2(0.06711056, 0.00583715))));
                float sum = 0, mean = 0;
                float inv2 = 1.0 / _Scale;
                for (int k = 0; k < n; k++)
                {
                    float d = tin + (k + jit) * dt;
                    float3 p = ro + rd * d;
                    float below = _Surface - p.y;
                    if (below <= 0) continue;
                    float up = below * invDown;                            // how far its light has come through the water
                    float2 s = (p.xz - Lw.xz * up) * inv2;                 // where it came in through the surface
                    // two layers of the focus pattern drifting across each other: they meet in bright moving seams
                    float a = SAMPLE_TEXTURE2D_LOD(_RayTex, sampler_RayTex, s + float2(t * 0.021, t * 0.013), 0).r;
                    float b = SAMPLE_TEXTURE2D_LOD(_RayTex, sampler_RayTex, s * 0.71 + float2(-t * 0.034, t * 0.027) + 0.37, 0).g;
                    // bright seams of the one, waxing and waning where the other crosses them
                    float f = a * a * (0.3 + 0.7 * b);
                    float sh = MainLightRealtimeShadow(TransformWorldToShadowCoord(p));
                    float w = sh * exp(-up * 0.09) * exp(-d / _Clarity)
                            * smoothstep(0.0, 0.35, below)                      // not right up against the surface
                            * smoothstep(0.4, 2.5, d);                          // nor in the lens
                    sum += w * f; mean += w;
                }
                // a long view through the water crosses many seams and their light evens out into a haze; what reads as
                // a shaft is the excess over that (the pattern's mean, _MeanF), so take most of the haze away
                float shafts = max(0, sum - 0.8 * _MeanF * mean) * 3.0 + 0.12 * _MeanF * mean;
                float lum = max(sun.color.r, max(sun.color.g, sun.color.b));
                float3 col = _Tint.rgb * sun.color / max(lum, 1e-3) * saturate(lum) * shafts * dt * phase * _Strength * 0.45;
                return half4(col + grad, 0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
