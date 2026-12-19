// Deep-space skybox: a domain-warped emission nebula, a galactic band with dust lanes, three layers of twinkling
// stars coloured by temperature, and the sun (granulated, limb-darkened disc, corona with slowly turning rays).
// Everything is HDR so bloom picks up the sun and the brightest stars.
Shader "PlanetForge/Sky"
{
    Properties
    {
        _NebA ("Nebula A", Color) = (0.55, 0.12, 0.35, 1)
        _NebB ("Nebula B", Color) = (0.08, 0.25, 0.55, 1)
        _NebStrength ("Nebula", Float) = 1
        _SunSize ("Sun angular radius (rad)", Float) = 0.035
    }
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" "RenderPipeline" = "UniversalPipeline" }
        Cull Off ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "ForgeCommon.hlsl"

            float4 _NebA, _NebB;
            float _NebStrength, _SunSize;
            float3 _ForgeSunDir; float3 _ForgeSunColor;

            struct A { float4 v : POSITION; };
            struct V { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; };

            V vert(A i)
            {
                V o;
                o.pos = TransformObjectToHClip(i.v.xyz);
                o.dir = i.v.xyz;
                return o;
            }

            float3 Stars(float3 d, float scale, float density, float seed)
            {
                float3 p = d * scale + seed;
                float3 cell = floor(p);
                float h = Hash31(cell);
                if (h < density) return 0;
                float3 o = float3(Hash31(cell + 11.3), Hash31(cell + 27.1), Hash31(cell + 41.7));
                float3 sp = cell + 0.2 + 0.6 * o;
                float3 dv = p - sp;
                dv -= dot(dv, d) * d;   // distance across the view direction only
                float r2 = dot(dv, dv);
                float k = (h - density) / (1.0 - density);
                float bright = pow(k, 6.0) * 30.0 + 0.4;
                float tw = 0.75 + 0.25 * sin(_Time.y * (2.0 + 5.0 * o.x) + o.y * 60.0);
                float3 tint = Blackbody(2800.0 + 12000.0 * o.z * o.z) ;
                tint /= max(max(tint.r, tint.g), max(tint.b, 1e-3));
                return tint * bright * tw * exp(-r2 * 90.0);
            }

            float4 frag(V i) : SV_Target
            {
                float3 d = normalize(i.dir);

                // galactic plane, tilted
                float3 gN = normalize(float3(0.35, 1.0, 0.15));
                float lat = dot(d, gN);
                float band = exp(-lat * lat * 7.0);

                // nebula: warped fBm, two hues, dust lanes
                float3 q = d * 2.1;
                float w1 = Fbm3(q * 1.3 + 3.7, 4);
                float w2 = Fbm3(q * 1.3 - 8.1, 4);
                float3 wq = q + float3(w1, w2, w1 * w2) * 2.2;
                float n1 = Fbm3(wq, 6);
                float n2 = Fbm3(wq * 1.9 + 21.0, 5);
                float neb = smoothstep(0.42, 0.85, n1);
                float3 col = _NebA.rgb * neb * neb * (0.25 + 1.2 * band) * 0.45;
                col += _NebB.rgb * smoothstep(0.48, 0.9, n2) * (0.15 + band) * 0.35;
                col += float3(0.85, 0.75, 1.0) * pow(smoothstep(0.62, 0.95, n1 * n2 * 1.9), 2.0) * band * 0.25;   // bright knots
                float dust = smoothstep(0.5, 0.72, Fbm3(wq * 3.3 + 5.0, 5));
                col *= lerp(1.0, 0.18, dust * band);
                col += float3(0.45, 0.42, 0.55) * band * 0.012 * (1.0 - dust);
                col *= _NebStrength;

                // stars: dense faint field concentrated on the band, plus sparse bright ones
                float3 st = Stars(d, 210.0, lerp(0.985, 0.955, band), 0.0) * 0.55
                          + Stars(d, 520.0, lerp(0.992, 0.97, band), 7.0) * 0.3
                          + Stars(d, 90.0, 0.994, 3.0) * 1.2;
                col += st * (1.0 - dust * band * 0.8);

                // the sun
                float cs = dot(d, _ForgeSunDir);
                float ang = acos(clamp(cs, -1.0, 1.0));
                float rr = ang / _SunSize;
                if (rr < 12.0)
                {
                    float3 sc = _ForgeSunColor;
                    float mu = sqrt(saturate(1.0 - rr * rr));
                    float limb = 0.4 + 0.6 * mu;
                    float3 lp = d / _SunSize * 0.35;
                    float gran = 0.75 + 0.5 * Fbm3(lp * 3.0 + _Time.y * 0.08, 4) - 0.25 * Fbm3(lp * 9.0 - _Time.y * 0.15, 3);
                    float disc = smoothstep(1.0, 0.985, rr);
                    col = lerp(col, sc * 60.0 * limb * gran * float3(1.0, 0.92, 0.8), disc);
                    // corona: soft glow with radial streamers turning slowly
                    float3 t1 = normalize(cross(_ForgeSunDir, float3(0, 1, 0.001)));
                    float3 t2 = cross(_ForgeSunDir, t1);
                    float phi = atan2(dot(d, t2), dot(d, t1));
                    float rays = 0.55 + 0.45 * Fbm3(float3(cos(phi) * 3.0, sin(phi) * 3.0, _Time.y * 0.03), 4);
                    float corona = (exp(-(rr - 1.0) * 1.1) * rays * 2.5 + exp(-(rr - 1.0) * 0.35) * 0.2) * smoothstep(12.0, 6.0, rr);
                    col += sc * corona * (1.0 - disc) * step(1.0, rr);
                }
                return float4(col, 1);
            }
            ENDHLSL
        }
    }
}
