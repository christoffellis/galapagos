// The planet's cloud layer: a shell above the ground, cloudy where the weather map's rain bands are.
// Lit by the sun (dark on the night side), fades out when the camera is in or right under it.
Shader "Evolution/Clouds"
{
    Properties
    {
        _Opacity ("Opacity", Range(0, 1)) = 0.8
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "Clouds"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "EvoClimate.hlsl"
            #include "EvoStyle.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half _Opacity;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float c = EvoCloud(i.positionWS);
                float3 n = normalize(i.positionWS);
                float sun = dot(n, _EvoSunDir.xyz);
                float lit = saturate(sun * 1.6 + 0.25);
                half3 col = lerp(half3(0.032, 0.033, 0.087), half3(1, 1, 1), lit);   // palette 44 .. 9 (linear)
                col = lerp(col, half3(0.973, 0.386, 0.279), saturate(1 - abs(sun) * 5) * 0.5 * lit);   // peach at dawn and dusk (palette 62, linear)
                float camDist = distance(_WorldSpaceCameraPos, i.positionWS);
                float fade = saturate((camDist - 6) / 30);
                return half4(EvoStylize(col), c * _Opacity * fade);
            }
            ENDHLSL
        }
    }
}
