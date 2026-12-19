// A creature's portrait (EvoPortraits): the forged body (CreatureForge) drawn alone into a small picture for the
// creature library's tiles, in a studio of its own: none of the world's state (the globe's bend, climate, night, fog,
// shadow maps), so it works on the main menu before any world exists. Its colours are the mesh's own (vertex colour,
// sRGB) with the mesher's baked crease darkening (uv2.x), lit by a warm key, a cool fill and a rim, over a soft
// sky/ground ambient. The background stays clear (alpha 0) so the tile shows through.
Shader "Hidden/Evolution/Portrait"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            ZWrite On ZTest LEqual Cull Off   // (closed bodies: depth hides the inside; no winding to trust after a flip)

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

            float4 _EvoPortraitView;     // xyz: towards the camera (object space of the portrait), for the rim

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR; float4 surf : TEXCOORD2; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; half3 color : TEXCOORD1; half cav : TEXCOORD2; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.color = SRGBToLinear(v.color.rgb);
                o.cav = v.surf.x + v.surf.y > 0.001 ? lerp(1.0, saturate(v.surf.x), 0.7) : 1.0;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                float3 key = normalize(float3(-0.45, 0.75, -0.5)), fill = normalize(float3(0.7, 0.25, -0.4));
                float3 v = normalize(_EvoPortraitView.xyz);
                half wrapKey = saturate((dot(n, key) + 0.25) / 1.25);
                half wrapFill = saturate((dot(n, fill) + 0.5) / 1.5);
                half rim = pow(saturate(1.0 - dot(n, v)), 3.0);
                half3 sky = half3(0.62, 0.68, 0.78), ground = half3(0.32, 0.27, 0.24);
                half3 amb = lerp(ground, sky, n.y * 0.5 + 0.5) * 0.55;
                half3 light = amb + wrapKey * half3(1.0, 0.94, 0.84) * 0.95 + wrapFill * half3(0.55, 0.65, 0.85) * 0.3;
                half3 c = i.color * light * i.cav + rim * half3(0.9, 0.95, 1.0) * 0.35;
                return half4(c, 1);
            }
            ENDHLSL
        }
    }
}
