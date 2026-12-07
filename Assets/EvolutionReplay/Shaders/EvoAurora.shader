// Aurora (EvoAurora.cs): curtains of light high above the cloud deck, additive. Each curtain is a ribbon: uv.x runs
// along it in metres, uv.y from its foot (0) to its top (1), uv.z along it 0..1 (to fade the ends), uv.w a seed.
// The vertex colour is the foot's colour, TEXCOORD1 the top's. Rays shimmer along it and drift; the sheet sways
// along its normal, more at the top. Only on the night side: each fragment fades by the sun at its own place.
// Hidden behind the planet by the depth test.
Shader "Evolution/Aurora"
{
    Properties { _Strength ("Strength", Float) = 1 }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-400" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "Aurora"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "EvoClimate.hlsl"          // _EvoSunDir (xyz toward the sun)
            CBUFFER_START(UnityPerMaterial)
                float _Strength;
            CBUFFER_END
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR; float4 uv : TEXCOORD0; half4 top : TEXCOORD1; };
            struct Varyings { float4 positionCS : SV_POSITION; half4 foot : COLOR; float4 uv : TEXCOORD0; half4 top : TEXCOORD1; float night : TEXCOORD2; };

            float Hash1(float n) { return frac(sin(n) * 43758.5453); }
            float Noise1(float x) { float i = floor(x), f = frac(x); f = f * f * (3.0 - 2.0 * f); return lerp(Hash1(i), Hash1(i + 1.0), f); }

            Varyings vert(Attributes i)
            {
                Varyings o;
                float t = _Time.y, u = i.uv.x, s = i.uv.w;
                float sway = sin(u * 0.045 + t * 0.35 + s) * 4.0 + sin(u * 0.17 - t * 0.8 + s * 2.3) * 1.2;
                float3 p = TransformObjectToWorld(i.positionOS.xyz) + TransformObjectToWorldDir(i.normalOS) * sway * (0.35 + i.uv.y);
                o.positionCS = TransformWorldToHClip(p);
                o.foot = i.color; o.top = i.top; o.uv = i.uv;
                o.night = saturate((0.08 - dot(normalize(p), _EvoSunDir.xyz)) * 4.0);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float t = _Time.y, u = i.uv.x, v = i.uv.y, s = i.uv.w;
                // rays: soft, uneven streaks (layered noise, not a regular sine), leaning a little with height, drifting
                float x = u + v * 6.0;
                float rays = 0.6 * Noise1(x * 0.07 + t * 0.12 + s * 13.0)
                           + 0.28 * Noise1(x * 0.21 - t * 0.3 + s * 7.0)
                           + 0.12 * Noise1(x * 0.6 + t * 0.6 + s * 3.0);
                rays = smoothstep(0.2, 0.85, rays);
                // a bright, sharp lower edge fading up into the top
                float vert = smoothstep(0.0, 0.05, v) * pow(saturate(1.0 - v), 1.7) * (1.0 + 1.6 * exp(-v * 10.0));
                float ends = smoothstep(0.0, 0.12, i.uv.z) * smoothstep(1.0, 0.88, i.uv.z);
                float fold = 0.55 + 0.45 * sin(u * 0.06 + t * 0.22 + s);           // slow brightening along its length
                half3 col = lerp(i.foot.rgb, i.top.rgb, smoothstep(0.12, 0.85, v));
                float k = vert * ends * fold * (0.4 + 0.6 * rays) * i.night * i.foot.a * _Strength;
                return half4(col * k, 1);
            }
            ENDHLSL
        }
    }
}
