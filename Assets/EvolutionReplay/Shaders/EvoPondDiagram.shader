// The tide pool's diagram view (PondDiagram): a flat, top-down explainer drawn as one mesh of shapes and one of text.
// Every shape is a quad (or a few) whose uv0 says how to draw it, so edges stay crisp and smooth at any zoom:
//   uv0.z = mode   0 flat colour          1 the pool's depth map (uv0.w = water depth, metres; < 0 dry; uv0.x = 1 on rock)
//                  2 text (the font atlas's alpha at uv0.xy)
//                  3 disc / ring (uv0.xy in -1..1, uv0.w = the ring's inner radius, 0 = filled; outlined)
//                  4 a creature: an egg shape along +x (uv0.xy in -1..1), outlined darker
//                  5 a line (uv0.y across it, -1..1; uv0.w = dash period in uv0.x units, 0 = solid)
//                  6 a soft glow (uv0.xy in -1..1)
Shader "Hidden/Evolution/PondDiagram"
{
    Properties
    {
        _MainTex ("Font atlas", 2D) = "white" {}
        _Shallow ("Shallow water", Color) = (0.80, 0.93, 0.92, 1)
        _Deep ("Deep water", Color) = (0.36, 0.66, 0.74, 1)
        _Land ("Dry ground", Color) = (0.93, 0.88, 0.76, 1)
        _Rock ("Rock", Color) = (0.76, 0.75, 0.72, 1)
        _Line ("Contour ink", Color) = (0.18, 0.32, 0.38, 1)
        _Band ("Metres a contour", Float) = 0.1
        _Flat ("No depth bands", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "Diagram"
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off ZTest Always Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST, _Shallow, _Deep, _Land, _Rock, _Line;
                float _Band, _Flat;
            CBUFFER_END

            struct A { float4 pos : POSITION; float4 col : COLOR; float4 uv : TEXCOORD0; };
            struct V { float4 pos : SV_POSITION; float4 col : COLOR; float4 uv : TEXCOORD0; };

            V vert(A v)
            {
                V o;
                o.pos = TransformObjectToHClip(v.pos.xyz);
                o.col = v.col;
                o.uv = v.uv;
                return o;
            }

            // a crisp edge: 1 inside (d < 0), 0 outside, about a pixel of blend
            float Edge(float d, float fw) { return saturate(0.5 - d / max(fw, 1e-5)); }

            half4 frag(V i) : SV_Target
            {
                float mode = i.uv.z;
                float4 c = i.col;
                if (mode < 0.5) return c;
                if (mode < 1.5)
                {
                    // the depth map: banded water (a step a contour), fine contour lines, a strong shoreline
                    float d = i.uv.w;
                    float b = d / _Band;
                    float fwB = fwidth(b);
                    float band = floor(max(b, 0));
                    float fwR = max(fwidth(i.uv.x), 1e-4);
                    float rock = saturate((i.uv.x - 0.5) / fwR + 0.5);
                    float3 wet = lerp(_Shallow.rgb, _Deep.rgb, _Flat > 0.5 ? 0.35 : saturate(band / 6.0));
                    wet = lerp(wet, wet * 0.86 + _Rock.rgb * 0.14, rock);        // a submerged rock: a stony tint
                    float3 col = d < 0 ? lerp(_Land.rgb, _Rock.rgb, rock) : wet;
                    float f = abs(frac(b + 0.5) - 0.5);
                    float contour = Edge(f - 0.6 * fwB, fwB) * (d > 0.02 && _Flat < 0.5 ? 0.35 : 0);
                    float shore = Edge(abs(d) / max(fwidth(d), 1e-5) - 1.4, 1.0);
                    col = lerp(col, _Line.rgb, max(contour, shore));
                    return half4(col, c.a);
                }
                if (mode < 2.5)
                {
                    float a = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv.xy).a;
                    return half4(c.rgb, c.a * a);
                }
                if (mode < 3.5)
                {
                    float r = length(i.uv.xy), fw = fwidth(r);
                    float outer = Edge(r - 1 + fw, fw);
                    float inner = i.uv.w > 0 ? 1 - Edge(r - i.uv.w, fw) : 1;
                    return half4(c.rgb, c.a * outer * inner);
                }
                if (mode < 4.5)
                {
                    // an egg along +x: a fuller head (+x), a tapering tail; filled, its rim inked darker
                    float2 p = i.uv.xy;
                    float w = lerp(0.42, 0.62, saturate(p.x * 0.5 + 0.5));
                    float d = length(float2(p.x, p.y / w)) - 0.92;
                    float fw = fwidth(d);
                    float fill = Edge(d, fw);
                    float rim = Edge(-d - 2.2 * fw, fw);
                    float3 col = lerp(c.rgb * 0.5, c.rgb, rim);
                    return half4(col, c.a * fill);
                }
                if (mode < 5.5)
                {
                    float y = abs(i.uv.y), fw = fwidth(i.uv.y);
                    float a = Edge(y - 1 + fw, fw);
                    if (i.uv.w > 0) a *= step(frac(i.uv.x / i.uv.w), 0.55);
                    return half4(c.rgb, c.a * a);
                }
                float g = saturate(1 - length(i.uv.xy));
                return half4(c.rgb, c.a * g * g);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
