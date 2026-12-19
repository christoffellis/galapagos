// A volcano's plume, drawn in the shader as a volume (as Evolution/Flame): erupting, a column of ash billowing up out of
// the crater, leaning with the wind and spreading under the sky into a flat-topped cloud, lit by the sun from above
// and by the crater's glow from below; quiet, a thin pale wisp of steam. All of it rises slowly and smoothly.
//
// EvoFire draws a box round it (object space x,z -0.5..0.5, y 0..1, stood on the planet's up at the vent, on a fixed
// heading) and each pixel marches its view ray through it. It is drawn from the inside faces with no depth test, the
// march stopped at the ground in front (the scene's depth), so it shows with the camera inside it too.
Shader "Evolution/Plume"
{
    Properties
    {
        _Erupt ("Eruption (0 steam .. 1 a full ash column)", Range(0, 1)) = 1
        _Rise ("How fast it churns and rises", Float) = 0.018
        _Density ("Density", Float) = 9
        _Seed ("Phase (per volcano, set by EvoFire)", Float) = 0
        _Wind ("Wind (object space xz: the way it leans)", Vector) = (0.6, 0, 0.3, 0)
        _PlumeTime ("Time override (tests; 0 = the clock)", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+10" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "Plume"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha          // premultiplied
            ZWrite Off
            ZTest Always
            Cull Front

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "EvoStyle.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Erupt, _Rise, _Density, _Seed, _PlumeTime;
                float4 _Wind;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 posOS : TEXCOORD0; float3 camOS : TEXCOORD1; float3 posWS : TEXCOORD2; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.posWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.posWS);
                o.posOS = v.positionOS.xyz;
                o.camOS = TransformWorldToObject(_WorldSpaceCameraPos);
                return o;
            }

            float N3(float3 p) { return EvoNoise3(p); }
            // billows: four octaves, the small ones churning a little faster
            float Billow(float3 p, float t)
            {
                float s = 0, a = 0.5, f = 1;
                for (int o = 0; o < 4; o++)
                {
                    s += a * N3(p * f - float3(0, t * (1 + 0.4 * o), 0) + o * 9.17);
                    f *= 2.07; a *= 0.5;
                }
                return s;                     // ~0.15 .. 0.85
            }

            // the plume's shape at p (object space, y 0..1): 0 outside, up to ~1 in its heart
            float Shape(float3 p, out float umb)
            {
                float y = p.y, e = _Erupt;
                // the wind bends it over, more the higher it goes
                float2 lean = _Wind.xz * lerp(0.45, 0.3, e) * y * y;
                float2 q = p.xz - lean;
                float r = length(q);
                // the column: narrow at the vent, widening as it rises (steam: a slim wisp, fraying out)
                float colR = (0.075 + 0.26 * pow(y, 1.1)) * lerp(0.55, 1.0, e);
                float top = lerp(0.85, 0.72, e);
                float col = saturate(1 - r / colR) * smoothstep(top + 0.12, top - 0.05, y) * lerp(1 - 0.85 * y, 1, e);   // steam thins out as it rises
                // the umbrella: spreading flat under the top of the box (an eruption only)
                float uy = (y - 0.8) / 0.11;
                float ur = r / (0.22 + 0.26 * e);
                float u = saturate(1 - sqrt(uy * uy + ur * ur)) * e;
                umb = u;
                float s = max(col, u * 1.2);
                return s * smoothstep(0.0, 0.05, y) * smoothstep(1.0, 0.92, y) * smoothstep(0.5, 0.42, max(abs(p.x), abs(p.z)));
            }

            float Density(float3 p, float t, out float umb, int oct)
            {
                float s = Shape(p, umb);
                if (s <= 0) return 0;
                // churn: rounded billows (cauliflower) eaten out of the shape, rising with it; the edges eaten most
                float3 q = p * float3(13, 10.5, 13) + _Seed;
                float tt = t * _Rise * 25;
                float sum = 0, a = 0.5, f = 1;
                for (int o = 0; o < oct; o++)
                {
                    float nn = N3(q * f - float3(0, tt * (1 + 0.35 * o), 0) + o * 9.17);
                    sum += a * (1 - abs(nn * 2 - 1));          // puffy: round lobes with creases between
                    f *= 2.1; a *= 0.5;
                }
                sum /= (1 - pow(0.5, oct));
                float d = s * 1.3 - (1 - sum) * 1.0 - 0.02;
                return saturate(d * 1.5);
            }

            half4 frag(Varyings i) : SV_Target
            {
                float t = (_PlumeTime > 0 ? _PlumeTime : _Time.y) + _Seed * 13.1;
                float3 ro = i.camOS, rd = normalize(i.posOS - ro);
                float3 bmin = float3(-0.5, 0, -0.5), bmax = float3(0.5, 1, 0.5);
                float3 inv = 1.0 / rd;
                float3 t0 = (bmin - ro) * inv, t1 = (bmax - ro) * inv;
                float3 tmn = min(t0, t1), tmx = max(t0, t1);
                float tin = max(max(max(tmn.x, tmn.y), tmn.z), 0), tout = min(min(tmx.x, tmx.y), tmx.z);
                // stop at whatever stands in front (the ground, the cone itself)
                float2 suv = i.positionCS.xy / _ScaledScreenParams.xy;
                float raw = SampleSceneDepth(suv);
                float eye = LinearEyeDepth(raw, _ZBufferParams);
                float3 vWS = normalize(i.posWS - _WorldSpaceCameraPos);
                float3 fwd = -UNITY_MATRIX_V[2].xyz;
                float3 sceneWS = _WorldSpaceCameraPos + vWS * (eye / max(dot(vWS, fwd), 1e-3));
                float3 sceneOS = TransformWorldToObject(sceneWS);
                tout = min(tout, dot(sceneOS - ro, rd));
                if (tout <= tin) discard;

                Light sun = GetMainLight();
                float3 sunOS = normalize(TransformWorldToObjectDir(sun.direction));
                float3 upWS = normalize(TransformObjectToWorldDir(float3(0, 1, 0)));
                float day = saturate(dot(sun.direction, upWS) * 4 + 0.15);          // the sun up over the volcano
                half3 sunC = sun.color * day;
                half3 ambient = lerp(half3(0.02, 0.025, 0.04), half3(0.3, 0.34, 0.42), day);
                // ash: dark warm grey; steam: near white
                half3 ash = lerp(half3(0.85, 0.86, 0.88), half3(0.2, 0.185, 0.18), _Erupt);
                half3 glowC = half3(1.0, 0.3, 0.05);

                const int N = 56;
                float dt = (tout - tin) / N;
                float jitter = EvoHash13(float3(i.positionCS.xy, 3));
                float trans = 1; half3 col = 0;
                for (int s = 0; s < N; s++)
                {
                    float3 p = ro + rd * (tin + (s + jitter) * dt);
                    float umb;
                    float d = Density(p, t, umb, 4);
                    if (d < 0.003) continue;
                    // light: the plume toward the sun, two steps (coarser), as a self-shadow: lit tops, dark folds
                    float u2;
                    float sh = Density(p + sunOS * 0.03, t, u2, 2) + Density(p + sunOS * 0.08, t, u2, 1);
                    float lit = exp(-sh * 4.0);
                    float sideLit = 0.6 + 0.4 * saturate(p.y * 1.5);                  // the column's base sits in its own shade
                    half3 c = ash * (sunC * lit * 1.6 * sideLit + ambient * (0.55 + 0.45 * lit));
                    // the crater's glow on the underside of the column, flickering slowly; brighter at night
                    float glow = _Erupt * exp(-p.y * 9) * (0.85 + 0.15 * sin(t * 1.3 + p.y * 9));
                    c += glowC * glow * (1.6 - day) * 1.2;
                    float a = 1 - exp(-d * _Density * dt * lerp(0.07, 1, _Erupt) * 10);
                    col += trans * a * c;
                    trans *= 1 - a;
                    if (trans < 0.02) break;
                }
                return half4(col, 1 - trans);
            }
            ENDHLSL
        }
    }
}
