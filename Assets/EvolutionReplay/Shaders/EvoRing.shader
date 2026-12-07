// The planet's ring: a thin banded annulus round the equator, lit by the sun, darkened where the planet's shadow
// falls across it. Seen from the ground it is a pale arc across the sky (an alien world at a glance).
Shader "Evolution/Ring"
{
    Properties
    {
        _Opacity ("Opacity", Range(0, 1)) = 0.6
        _Inner ("Inner colour (palette 63)", Color) = (0.992, 0.796, 0.69, 1)
        _Outer ("Outer colour (palette 52)", Color) = (0.659, 0.518, 0.953, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-50" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "Ring"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "EvoStyle.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half _Opacity;
                half4 _Inner, _Outer;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float r : TEXCOORD1; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.r = v.uv.x;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float r = i.r;                                         // 0 inner edge .. 1 outer edge
                // bands of denser and thinner material, with a dark gap two thirds of the way out
                float bands = 0.55 + 0.25 * sin(r * 97.0) * sin(r * 41.0 + 1.3) + 0.2 * sin(r * 13.0 + 0.4);
                float gap = 1 - 0.85 * exp(-pow((r - 0.66) / 0.025, 2));
                float edge = smoothstep(0, 0.06, r) * smoothstep(1, 0.9, r);
                float alpha = saturate(bands * gap * edge) * _Opacity;
                half3 col = lerp(_Inner.rgb, _Outer.rgb, r);
                float3 sun = _EvoSunDir.xyz;
                float lit = 0.35 + 0.65 * saturate(dot(normalize(i.positionWS), sun) * 0.5 + 0.5);
                // the planet's shadow on the ring (the far side, within the planet's radius of the sun line)
                float along = dot(i.positionWS, sun);
                float off = length(i.positionWS - along * sun);
                if (along < 0 && off < _EvoPlanetR) lit *= 0.2;
                return half4(EvoStylize(col * lit * 1.2), alpha);
            }
            ENDHLSL
        }
    }
}
