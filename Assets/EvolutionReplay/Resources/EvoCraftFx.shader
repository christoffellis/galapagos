// The craft table's small effects (EvoCraftFx): camera-facing quads, one mesh rebuilt each frame. Premultiplied
// blending, so one material draws both kinds: dust, chips, droplets and steam carry alpha (they cover what's behind),
// sparks, embers and motes carry none (they add light). uv.xy: the quad's corner (-1..1); uv.z: how soft the edge is
// (0 a crisp chip or drop, 1 a soft puff); uv.w: a lit amount (0 unlit colour as given, 1 shaded by the table's light
// from above, so dust and chips sit in the scene).
Shader "Evolution/CraftFx"
{
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+20" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "CraftFx"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes { float4 positionOS : POSITION; float4 color : COLOR; float4 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float4 color : COLOR; float4 uv : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.color = v.color;
                o.uv = v.uv;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float r = length(i.uv.xy);
                float soft = i.uv.z;
                // crisp: a disc with a thin antialiased rim; soft: a smooth falloff to the edge
                float aa = max(fwidth(r), 1e-3);
                float crisp = 1 - smoothstep(1 - aa * 1.5, 1, r);
                float puff = saturate(1 - r * r);
                puff *= puff;
                float m = lerp(crisp, puff, soft);
                // lit bits: a little shading across the disc, darker toward the bottom (a round thing lit from above)
                float shade = lerp(1, 0.75 + 0.35 * saturate(0.5 + 0.5 * i.uv.y), i.uv.w);
                half4 c = i.color;
                c.rgb *= shade;
                return half4(c.rgb * m, c.a * m);
            }
            ENDHLSL
        }
    }
}
