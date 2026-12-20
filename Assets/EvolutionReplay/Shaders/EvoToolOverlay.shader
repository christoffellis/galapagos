// The world tools' marks on the ground (EvoToolOverlay, EvoReplayDirector.Terra): rings, zones, lines and paths that hug
// the terrain to show where a disaster will strike and how far it reaches, the brush under the pointer, a river being
// drawn; and the incoming asteroid's glowing head and trail. Unlit (it reads by night as by day), alpha blended, drawn
// over the ground (a depth offset keeps the marks on the slopes from flickering into them).
//
// Vertex colour is the colour (linear) and opacity. TEXCOORD0: x along the mark (metres / dash length), y across it
// (-1 .. 1), z the kind: 0 a soft-edged band, 1 a dashed band (the dashes march), 2 a soft round glow (x, y -1 .. 1),
// 3 a fill (opacity as the vertices give it).
Shader "Evolution/ToolOverlay"
{
    Properties
    {
        _DashSpeed ("Dash march (dashes a second)", Float) = 0.8
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+50" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "ToolOverlay"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off
            Offset -1, -8

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _DashSpeed;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; float4 color : COLOR; float4 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float4 color : COLOR; float4 uv : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformWorldToHClip(TransformObjectToWorld(v.positionOS.xyz));
                o.color = v.color;
                o.uv = v.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float a = i.color.a, kind = i.uv.z;
                if (kind < 2.5)
                {
                    if (kind > 1.5)
                    {   // a soft round glow
                        float r2 = dot(i.uv.xy, i.uv.xy);
                        float g = saturate(1.0 - r2);
                        a *= g * g;
                    }
                    else
                    {   // a band: soft along both edges (antialiased by the screen-space width of the band)
                        float e = abs(i.uv.y), w = max(fwidth(i.uv.y), 1e-4);
                        a *= saturate((1.0 - e) / (2.0 * w));
                        if (kind > 0.5)
                        {   // dashed, the dashes marching along
                            float d = frac(i.uv.x - _Time.y * _DashSpeed), dw = max(fwidth(i.uv.x), 1e-4);
                            a *= saturate((0.55 - d) / dw) * saturate(d / dw + 0.5);
                        }
                    }
                }
                return half4(i.color.rgb, a);
            }
            ENDHLSL
        }
    }
}
