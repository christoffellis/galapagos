// A small fire (a burning stick, the hearth), drawn in the shader as a volume, after the game-fire references in
// Inspo/ (maxresdefault.jpg, 93b820aa-...jpg): a turbulent body of flame, white-hot at its heart and blooming, through
// orange to deep red at the torn tips; dark soot curling off the top; a few embers drifting up; all moving smoothly.
//
// EvoFire.Torch draws a box round it (object space x,z -0.5..0.5, y 0..1, stood on the planet's up, on a fixed heading)
// and each pixel marches its view ray through: emission (the flame's light, by temperature) and absorption (soot).
// Flame fills the lower part of the box (to y ~0.65), the soot and embers the rest. _Seed gives each fire its own phase
// (fixed per fire: never taken from where the box is, as it moves).
Shader "Evolution/Flame"
{
    Properties
    {
        _Bright ("Brightness (HDR: the core blooms)", Float) = 1.6
        _Rise ("How fast the flame rises (box heights a second)", Float) = 0.32
        _Soot ("Soot", Range(0, 1)) = 0.55
        _FlameTime ("Time override (tests; 0 = the clock)", Float) = 0
        _Seed ("Phase (per fire, set by EvoFire)", Float) = 0
        _Tint ("Tint (rgb; a: how much: a torch's coloured flame, EvoFire.Torch)", Vector) = (1, 1, 1, 0)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+2" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "Flame"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha          // premultiplied: the flame adds light, the soot darkens what's behind
            ZWrite Off
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "EvoCurve.hlsl"
            #include "EvoStyle.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Bright, _Rise, _Soot, _FlameTime, _Seed;
                float4 _Tint;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 posOS : TEXCOORD0; float3 camOS : TEXCOORD1; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformWorldToHClip(EvoCurve(TransformObjectToWorld(v.positionOS.xyz)));
                o.posOS = v.positionOS.xyz;
                o.camOS = TransformWorldToObject(_WorldSpaceCameraPos);
                return o;
            }

            float N3(float3 p) { return EvoNoise3(p); }
            // turbulence: five octaves, each rising a little faster than the one below (small licks race up the big ones)
            float Turb(float3 p, float t)
            {
                float s = 0, a = 0.5, f = 1;
                for (int o = 0; o < 5; o++)
                {
                    s += a * N3(p * f - float3(0, t * _Rise * (3 + 1.2 * o), 0) + o * 7.31);
                    f *= 2.03; a *= 0.5;
                }
                return s;
            }

            float2 Lean(float t) { return (float2(N3(float3(t * 0.11, 1.7, 0)), N3(float3(t * 0.09, 5.3, 2))) - 0.5) * 0.14; }

            // ridged turbulence (sum of |noise|): sharp creases between soft swells, the shapes of licks of flame
            float Ridged(float3 p, float t)
            {
                float s = 0, a = 0.55, f = 1;
                for (int o = 0; o < 4; o++)
                {
                    s += a * abs(N3(p * f - float3(0, t * _Rise * (3 + 1.5 * o), 0) + o * 5.17) * 2 - 1);
                    f *= 2.1; a *= 0.5;
                }
                return s;                                                    // ~0.1 .. ~0.9, mean ~0.45
            }

            // the fire at p: flame temperature (0..1+) and soot density
            void Fire(float3 p, float t, out float temp, out float soot)
            {
                float y = p.y;
                // a slow breeze leans it, more the higher up
                float2 lean = Lean(t);
                float3 q = float3(p.x - lean.x * y * y, y, p.z - lean.y * y * y);
                // domain warp: the turbulence pushes the flame about, more higher up (the base is anchored to the fuel)
                float3 wq = q * 2.2 - float3(0, t * _Rise * 2, 0);
                float2 w = float2(N3(wq + 3.1), N3(wq + 8.7)) - 0.5;
                q.xz += w * 0.35 * saturate(y * 2.5);
                float rid = Ridged(q * float3(5.2, 2.4, 5.2), t);
                // the envelope: a wide mound of flame at the foot, narrowing upward; gone by y ~0.7
                float h = y / 0.7;
                float R = 0.34 * sqrt(saturate(1 - h)) * (0.85 + 0.15 * saturate(1 - h * 2));
                float r = length(q.xz);
                float shape = h < 1 ? saturate(1 - r / max(R, 1e-3)) : 0;
                // licks: the ridged turbulence cut out of the body, more the higher up (tongues and torn tips), and it
                // cools as it rises
                temp = shape * 1.35 - rid * (0.5 + 1.5 * h) - 0.4 * h * h;
                temp *= smoothstep(0.0, 0.04, y);
                temp = max(temp, 0);
                // soot: what the flame gives off, rising from the tips and spreading, thinning as it goes
                float sy = saturate((y - 0.35) / 0.65);
                float sr = 0.12 + 0.25 * sy;
                float sw = Turb(q * float3(2.2, 1.4, 2.2) + 11.3, t * 0.7);
                soot = saturate((1 - length(q.xz - w * 0.2) / sr) * 1.4) * smoothstep(0.0, 0.25, sy) * (1 - sy) * smoothstep(0.42, 0.7, sw);
            }

            half3 Blackbody(float k)
            {   // burning gas as it gets hotter (k 0..1): deep red, a rich orange body, yellow, white only at the hottest
                half3 c = lerp(half3(0.35, 0.03, 0.0), half3(0.95, 0.22, 0.02), smoothstep(0.0, 0.3, k));
                c = lerp(c, half3(1.0, 0.45, 0.06), smoothstep(0.25, 0.55, k));
                c = lerp(c, half3(1.0, 0.74, 0.25), smoothstep(0.55, 0.85, k));
                c = lerp(c, half3(1.0, 0.95, 0.8), smoothstep(0.9, 1.0, k));
                return c * (0.35 + 1.3 * k * k);
            }

            half4 frag(Varyings i) : SV_Target
            {
                float t = (_FlameTime > 0 ? _FlameTime : _Time.y) + _Seed;
                float3 ro = i.camOS, rd = normalize(i.posOS - ro);
                float3 bmin = float3(-0.5, 0, -0.5), bmax = float3(0.5, 1, 0.5);
                float3 inv = 1.0 / rd;
                float3 t0 = (bmin - ro) * inv, t1 = (bmax - ro) * inv;
                float3 tmn = min(t0, t1), tmx = max(t0, t1);
                float tin = max(max(max(tmn.x, tmn.y), tmn.z), 0), tout = min(min(tmx.x, tmx.y), tmx.z);
                if (tout <= tin) discard;
                const int N = 48;
                float dt = (tout - tin) / N;
                float jitter = EvoHash13(float3(i.positionCS.xy, 7));     // hides the step bands (fixed per pixel: no shimmer)
                // the flame: its colour from the hottest gas the ray passes (so the turbulence shows, rather than
                // summing to white), how solid it looks from how much it passes through; soot in front darkens it
                float3 col = 0; float trans = 1, maxT = 0, thick = 0, sootIn = 1;
                for (int s = 0; s < N; s++)
                {
                    float3 p = ro + rd * (tin + (s + jitter) * dt);
                    float temp, soot;
                    Fire(p, t, temp, soot);
                    if (temp > 0.001) { maxT = max(maxT, temp); thick += temp * dt; }
                    if (soot > 0.001)
                    {
                        float a = 1 - exp(-soot * _Soot * 9 * dt);
                        if (maxT < 0.05) sootIn *= 1 - a;                    // soot in front of the flame
                        trans *= 1 - a;
                    }
                }
                float cover = 1 - exp(-thick * 9);
                col = Blackbody(saturate(maxT * 0.85)) * cover * sootIn;
                trans *= 1 - cover * 0.6;
                // embers: a few sparks drifting up out of the fire on wavering paths, fading as they cool
                for (int e = 0; e < 7; e++)
                {
                    float life = 2.6 + 1.4 * EvoHash13(float3(e, 3, 1));
                    float ph = (t + EvoHash13(float3(e, 1, 9)) * 9) / life;
                    float u = frac(ph), gen = floor(ph);
                    float a0 = EvoHash13(float3(e, gen, 2)) * 6.283;
                    float3 c = float3(cos(a0) * 0.12, 0.15 + u * 0.8, sin(a0) * 0.12);
                    c.xz += float2(sin(u * 5 + e), cos(u * 4.3 + e * 1.7)) * 0.08 * u + Lean(t) * c.y * c.y;
                    float3 oc = c - ro; float along = max(dot(oc, rd), 0);      // the ray's nearest pass by the spark
                    float d = length(oc - rd * along);
                    float glow = exp(-pow(d / 0.012, 2)) * (1 - u) * smoothstep(0.0, 0.1, u);
                    if (along > tin - 0.01 && along < tout + 0.01) col += Blackbody(0.65) * glow * 2.5 * trans;
                }
                // a coloured flame (a torch's): its brightness kept, its hue the tint's (the hottest core stays pale)
                float lum = dot(col, float3(0.3, 0.55, 0.15));
                col = lerp(col, lerp(lum * _Tint.rgb * 2.2, lum.xxx * 1.4, saturate(lum * 0.9 - 0.6)), _Tint.a);
                return half4(col * _Bright, saturate(1 - trans));
            }
            ENDHLSL
        }
    }
}
