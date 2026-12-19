// Additive light from hot and fast matter: blackbody halos round glowing particles, stretched into streaks along
// their motion (so ejecta draw incandescent trails), and soft puffs for vapour (white steam when cool, plasma when hot).
// Quads are pulled towards the camera so a halo is not cut by the surface its particle sits on.
Shader "PlanetForge/Glow"
{
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "ForgeGlow"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite Off ZTest LEqual Cull Off Blend One One

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "ForgeCommon.hlsl"

            StructuredBuffer<Particle> _ForgeParticles;
            Texture3D<float> _ForgeVol;
            SamplerState sampler_linear_clamp;
            float3 _ForgeVolOrigin; float _ForgeVolSize; float _ForgeVolRes;

            // light reaching a point through the occupancy volume (as in ForgeParticle)
            float SunLight(float3 w, float3 L)
            {
                float vox = _ForgeVolSize / _ForgeVolRes;
                float t = vox * 1.5, stepL = vox, od = 0;
                [loop] for (int s = 0; s < 32; s++)
                {
                    float3 uv = (w + L * t - _ForgeVolOrigin) / _ForgeVolSize;
                    if (any(uv < 0) || any(uv > 1)) break;
                    od += _ForgeVol.SampleLevel(sampler_linear_clamp, uv, 0) * stepL;
                    t += stepL; stepL *= 1.1;
                }
                return exp(-od / vox * 2.5);
            }
            float3 _ForgeSunDir; float3 _ForgeSunColor;
            float _ForgeGlow, _ForgeEmission, _ForgeStreak;

            struct V2F
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                nointerpolation float4 col : TEXCOORD1;   // rgb, a = falloff sharpness
            };

            static const float2 kCorners[6] = { float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, -1), float2(1, 1), float2(-1, 1) };

            V2F vert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
            {
                V2F o = (V2F)0;
                o.pos = float4(0, 0, -2, 1);
                Particle p = _ForgeParticles[iid];
                if (!Alive(p)) return o;

                float T = p.temp;
                float vap = VaporT(p.comp);
                bool vapor = T >= vap;
                float g = GlowAmount(T) * _ForgeEmission;
                float speed = length(p.vel);
                if (g < 0.02 && !vapor) return o;

                float3 col;
                float size;
                float sharp = 3.0;
                if (vapor)
                {
                    // steam / rock vapour: lit mist, plus its own glow when hot
                    float3 mist = lerp(float3(0.8, 0.85, 0.95), float3(0.6, 0.5, 0.45), saturate(p.comp * 2.0));
                    float sunlit = 0.04 + SunLight(p.pos, _ForgeSunDir) * (0.8 + 0.4 * Hash11(iid * 0.71));
                    col = mist * _ForgeSunColor * 0.018 * sunlit + Blackbody(T) * g * 0.18;
                    size = p.radius * 2.3;
                    sharp = 2.0;
                }
                else
                {
                    col = Blackbody(T) * g * 0.16;
                    size = p.radius * (1.6 + 2.4 * saturate(g * 0.08));
                }
                col *= _ForgeGlow;
                float flick = 0.85 + 0.3 * Hash11(iid * 0.37 + floor(_Time.y * 12.0) * 0.17);
                col *= flick;

                float3 toCam = _WorldSpaceCameraPos - p.pos;
                float dist = length(toCam);
                toCam /= max(dist, 1e-4);
                float3 up = UNITY_MATRIX_V[1].xyz;
                float3 right = normalize(cross(up, toCam));
                up = cross(toCam, right);

                // streak along the motion seen on screen; the trail lies behind the particle
                float3 vperp = p.vel - dot(p.vel, toCam) * toCam;
                float vl = length(vperp);
                float trail = vl * _ForgeStreak;
                float3 ax = vl > 1e-3 ? vperp / vl : right;
                float3 ay = normalize(cross(toCam, ax));
                float2 c = kCorners[vid];
                float3 center = p.pos - ax * trail * 0.5 + toCam * min(size, dist * 0.5);
                float3 wp = center + ax * c.x * (size + trail * 0.5) + ay * c.y * size;
                // keep the energy of a streak about constant as it stretches
                col *= size / (size + trail * 0.5);

                o.pos = TransformWorldToHClip(wp);
                o.uv = c;
                o.col = float4(col, sharp);
                return o;
            }

            float4 frag(V2F i) : SV_Target
            {
                float r2 = dot(i.uv, i.uv);
                if (r2 > 1.0) discard;
                float f = pow(1.0 - r2, i.col.a) ;
                f += exp(-r2 * 30.0) * 0.6;   // hot core
                return float4(i.col.rgb * f, 0);
            }
            ENDHLSL
        }
    }
}
