// Sun rays and a little haze in the air (EvoSunRays.cs): each pixel's line of sight is walked through the sun's shadow
// map, so the light falls in shafts between the trees that really stand there. Half resolution, blurred within a depth,
// then laid over the picture before bloom.
Shader "Hidden/Evolution/SunRays"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

        float _EvoPlanetR;
        float4 _RayAir;      // x strength, y how high the haze reaches (m), z how far the walk goes (m), w the cool haze in the shade
        float4 _RaySky;      // the sky's light, for the haze in the shade
        TEXTURE2D(_EvoCanopy); SAMPLER(sampler_EvoCanopy);
        float _EvoCanopyOn;
        float4 _RaySun;      // xyz the sun's direction, w how strongly the light favours looking toward it (0..1)
        float2 _RayStep;     // the blur's step (uv)

        float Eye(float raw) { return LinearEyeDepth(raw, _ZBufferParams); }

        // drifting banks of mist: smooth value noise
        float Hash(float3 p) { p = frac(p * 0.3183099 + 0.1); p *= 17; return frac(p.x * p.y * p.z * (p.x + p.y + p.z)); }
        float Mist(float3 x)
        {
            float3 i = floor(x), f = frac(x); f = f * f * (3 - 2 * f);
            return lerp(lerp(lerp(Hash(i), Hash(i + float3(1,0,0)), f.x), lerp(Hash(i + float3(0,1,0)), Hash(i + float3(1,1,0)), f.x), f.y),
                        lerp(lerp(Hash(i + float3(0,0,1)), Hash(i + float3(1,0,1)), f.x), lerp(Hash(i + float3(0,1,1)), Hash(i + 1), f.x), f.y), f.z);
        }

        // blur across one axis, only over what lies at the same depth (r sunlight, g eye depth, b haze)
        float3 Blur(float2 uv)
        {
            float3 c = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_PointClamp, uv, 0).rgb;
            float2 s = c.rb; float w = 1;
            [unroll] for (int i = -4; i <= 4; i++)
            {
                if (i == 0) continue;
                float3 t = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_PointClamp, uv + _RayStep * i, 0).rgb;
                float k = exp(-i * i * 0.1) * saturate(1 - abs(t.g - c.g) / (0.12 * c.g + 0.2));
                s += t.rb * k; w += k;
            }
            return float3(s.x / w, c.g, s.y / w);
        }
        ENDHLSL

        // 0: the walk
        Pass
        {
            Name "March"
            Blend Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fragment _ _MAIN_LIGHT_SHADOWS_CASCADE
            #define STEPS 16
            #define THICK 0.024        // sunlight scattered a metre at strength 1
            float Lit(float3 p)
            {
                #if defined(_MAIN_LIGHT_SHADOWS_CASCADE)
                float3 sc = mul(_MainLightWorldToShadow[ComputeCascadeIndex(p)], float4(p, 1)).xyz;
                #else
                float3 sc = mul(_MainLightWorldToShadow[0], float4(p, 1)).xyz;
                #endif
                return all(sc > 0 && sc < 1) ? SAMPLE_TEXTURE2D_SHADOW(_MainLightShadowmapTexture, sampler_LinearClampCompare, sc) : 1;
            }

            float4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float raw = SampleSceneDepth(i.texcoord);
                float3 wp = ComputeWorldSpacePosition(i.texcoord, raw, UNITY_MATRIX_I_VP), ro = _WorldSpaceCameraPos;
                float3 v = wp - ro; float len = length(v); v /= max(len, 1e-4);
                float far = min(len, _RayAir.z), dt = far / STEPS;
                float3 across = normalize(cross(_RaySun.xyz, v) + 1e-4) * 1.4;                    // to a beam's sides, as seen from here
                float t = dt * InterleavedGradientNoise(i.positionCS.xy, 0), sun = 0, air = 0;
                [loop] for (int k = 0; k < STEPS; k++, t += dt)
                {
                    float3 p = ro + v * t; float r = length(p); float3 u = p / r;
                    float wood = 0;
                    if (_EvoCanopyOn > 0) wood = SAMPLE_TEXTURE2D_LOD(_EvoCanopy, sampler_EvoCanopy, float2(atan2(u.z, u.x) * 0.15915494 + 0.5, asin(clamp(u.y, -1, 1)) * 0.31830989 + 0.5), 0).a;
                    // thin over open country, thick under the trees and low down, in slow banks
                    float a = exp(-max(r - _EvoPlanetR, 0) / _RayAir.y) * lerp(0.35, 1.0, saturate(wood * 1.6));
                    a *= 0.45 + 1.1 * Mist(p * 0.16 + _Time.y * float3(0.05, 0.02, 0.035));
                    a *= 1 - smoothstep(0.6, 1, t / _RayAir.z);
                    float lit = Lit(p);
                    // a beam is lit air with dark air beside it: out in the open the light is even and there is nothing to see
                    float shade = lit > 0.01 ? 1 - 0.5 * (Lit(p + across) + Lit(p - across)) : 0;
                    float beam = lit * shade;
                    float day = smoothstep(-0.05, 0.12, dot(u, _RaySun.xyz));                      // the planet's own night
                    sun += a * day * beam; air += a;
                }
                // brighter toward the sun, as real haze is
                float c = dot(v, _RaySun.xyz), g = 0.5, toward = min((1 - g * g) / pow(max(1 + g * g - 2 * g * c, 1e-3), 1.5) * 0.3, 1.2);
                float sky = raw == UNITY_RAW_FAR_CLIP_VALUE ? 0.4 : 1;                             // (the sky has its own haze: keep its blue)
                float s = (1 - exp(-sun * dt * THICK * _RayAir.x)) * lerp(0.35, toward, _RaySun.w) * sky;
                return float4(s, Eye(raw), (1 - exp(-air * dt * 0.018 * _RayAir.x * _RayAir.w)) * sky, 1);
            }
            ENDHLSL
        }

        // 1: the blur
        Pass
        {
            Name "Blur"
            Blend Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float4 Frag(Varyings i) : SV_Target { UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i); return float4(Blur(i.texcoord), 1); }
            ENDHLSL
        }

        // 2: over the picture: light added, what lies behind it dimmed a little (nearest in depth of the four half-size
        // pixels, so no halo round leaves)
        Pass
        {
            Name "Composite"
            Blend One SrcAlpha, Zero One
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(i);
                float d = Eye(SampleSceneDepth(i.texcoord)), w = 1e-4; float2 s = 0;
                float2 px = _BlitTexture_TexelSize.xy;
                [unroll] for (int k = 0; k < 4; k++)
                {
                    float3 t = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_PointClamp, i.texcoord + px * (float2(k & 1, k >> 1) - 0.5), 0).rgb;
                    float q = 1 / (0.02 + abs(t.g - d) / (d + 0.1)); s += t.rb * q; w += q;
                }
                s /= w;
                s.x /= 1 + 0.9 * s.x;                                                        // (never a white-out)
                // gold where the sun gets in, the sky's cool light where it doesn't
                return half4(_MainLightColor.rgb * half3(1.0, 0.88, 0.66) * s.x + _RaySky.rgb * s.y, 1 - saturate(s.x * 0.3 + s.y * 0.7));
            }
            ENDHLSL
        }
    }
}
