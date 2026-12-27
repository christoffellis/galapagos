// The den studio's paper world (EvoPaper.cs): everything turns white paper (light faces near white, shade a cool pale
// grey, distance and sky a white haze), except a column round the animal that keeps its colour. The paper spreads from
// the animal as a wave (_PaperWave, metres). Linear colour space.
Shader "Hidden/Evolution/Paper"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        Pass
        {
            Name "Paper"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float3 _PaperCentre;    // the animal's feet
            float3 _PaperUp;
            float4 _PaperKeep;      // x: radius kept in colour, y: height kept, z: amount
            float _PaperLand;       // 1: your tribe's land keeps its colour instead of the column (the village view)
            float _EvoTerrN;        // its circles, as the territory line has them (EvoTerritory.hlsl): xyz centre, w radius; colour a 0: yours
            float4 _EvoTerr[32];
            float4 _EvoTerrCol[32];
            float _PaperWave;       // the paper reaches this far from the animal

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                half3 col = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, 0).rgb;
                float raw = SampleSceneDepth(uv);
                #if UNITY_REVERSED_Z
                bool sky = raw <= 1e-6;
                #else
                bool sky = raw >= 1 - 1e-6;
                #endif
                float3 wp = ComputeWorldSpacePosition(uv, raw, UNITY_MATRIX_I_VP);
                float3 rel = wp - _PaperCentre;
                float v = dot(rel, _PaperUp);
                float hd = length(rel - _PaperUp * v);
                float d = sky ? 290.0 : length(rel);
                float camD = sky ? 1e4 : length(wp - _WorldSpaceCameraPos);

                // the island that keeps its colour: a column round the animal, soft at its edges
                float keep = (1 - smoothstep(_PaperKeep.x, _PaperKeep.x + 0.35, hd))
                           * (1 - smoothstep(_PaperKeep.y, _PaperKeep.y + 0.5, v))
                           * smoothstep(-0.8, -0.35, v);
                if (_PaperLand > 0.5)
                {   // your land, and whatever stands up from it (measured along the ground, so a tall tree goes with its foot)
                    float land = 1e5; float3 dir = normalize(wp);
                    for (int k = 0; k < (int)min(_EvoTerrN, 32); k++)
                    {
                        if (_EvoTerrCol[k].a > 0.5) continue;
                        float e = distance(dir * length(_EvoTerr[k].xyz), _EvoTerr[k].xyz) - _EvoTerr[k].w;
                        float h = saturate(0.5 + 0.5 * (e - land) / 3.0);
                        land = lerp(e, land, h) - 3.0 * h * (1 - h);
                    }
                    keep = 1 - smoothstep(-0.6, 1.4, land);
                }
                if (sky) keep = 0;
                float wave = 1 - smoothstep(_PaperWave - 4.0, _PaperWave, d);
                float amt = _PaperKeep.z * wave * (1 - keep);

                // paper: brightness kept as shading, colour gone; shade goes a cool pale blue-grey
                half lum = dot(col, half3(0.2126, 0.7152, 0.0722));
                half t = pow(saturate(lum / 0.32), 0.65);
                half3 paper = lerp(half3(0.5, 0.64, 0.7), half3(0.96, 0.96, 0.95), t);
                if (_PaperLand > 0.5)
                {   // seen from above it wants more drawing in it: the woods, the shores and the hills still read
                    half u = smoothstep(0.02, 0.42, lum);
                    paper = lerp(half3(0.36, 0.43, 0.45), half3(0.8, 0.79, 0.74), u);
                }
                half haze = sky ? 1 : 1 - exp(-camD / 280.0);
                paper = lerp(paper, half3(0.9, 0.94, 0.95), haze * 0.6);
                // a faint grey rim where the island meets the paper (it sits on a cut-out of real ground)
                float rim = smoothstep(0.0, 0.12, keep) * (1 - smoothstep(0.12, 0.5, keep)) * (1 - sky) * wave;
                paper *= 1 - 0.18 * rim * (1 - _PaperLand);
                return half4(lerp(col, paper, amt), 1);
            }
            ENDHLSL
        }
    }
}
