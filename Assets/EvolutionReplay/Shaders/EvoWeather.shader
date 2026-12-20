// Rain and snow round the camera (EvoWeatherFx): one static mesh of quads, every drop placed and moved here.
//
// Each drop has a seed (uv0: xyz its place in a box, w its kind and whether it shows). Its place moves with the fall
// and the wind and wraps round a box about the camera, anchored in the world (walking through the rain doesn't drag
// it along). Then it asks the weather map at its own place (EvoClimate.hlsl): no rain band there, it isn't drawn (the
// quad folds to a point); heavier rain shows more drops. The cold of the ground in view turns a share into snow: slow,
// swaying flakes instead of fast streaks. Fades out near the box's edge, right at the camera, above the cloud deck.
Shader "Evolution/Weather"
{
    Properties
    {
        _Show ("Shown (eased in and out by EvoWeatherFx)", Range(0, 1)) = 1
        _Force ("Rain everywhere (tests)", Range(0, 1)) = 0
        _Box ("Box round the camera (m)", Float) = 34
        _Snow ("Share of snow (EvoWeatherFx: the cold of the ground in view)", Range(0, 1)) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+20" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "Weather"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "EvoStyle.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Show, _Force, _Box, _Snow;
            CBUFFER_END

            struct Attributes { float3 positionOS : POSITION; float4 seed : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;           // -1..1 across, along
                half4 col : TEXCOORD1;           // rgb lit colour, a its opacity
                half snow : TEXCOORD2;
            };

            static const float CloudDeck = 64.0;   // EvoReplayDirector.BuildClouds

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 cam = _WorldSpaceCameraPos;
                float3 up = normalize(cam);
                float S = _Box;
                float4 sd = v.seed;

                // snow: a share of the drops by how cold the ground in view is (EvoWeatherFx), so a change is sleet
                float snow = step(sd.w, _Snow);

                // the wind: along the ground, the way the rain bands drift
                float3 wd = _EvoWeatherDir[3].xyz - up * dot(_EvoWeatherDir[3].xyz, up);
                wd = dot(wd, wd) > 1e-6 ? normalize(wd) : normalize(cross(up, float3(0, 0, 1)));
                float speed = lerp(9.0, 1.1, snow);
                float3 vel = -up * speed + wd * lerp(1.6, 0.9, snow);

                // where it is: moved by the fall, wrapped round the camera (in box units, the clock kept small)
                float t = _Time.y;
                float3 q = frac(sd.xyz + frac(vel * (t / S)) - cam / S);
                float3 p = cam + (q - 0.5) * S;
                float3 t1 = normalize(cross(up, wd)), t2 = cross(up, t1);
                p += (t1 * sin(t * 1.3 + sd.w * 40.0) + wd * cos(t * 1.1 + sd.x * 30.0)) * 0.28 * snow;   // flakes sway

                // is it raining here, and how hard: heavier rain, more drops
                float rain = max(EvoRainK(p), _Force);
                float keep = rain * _Show;
                float pick = frac(sd.x * 13.7 + sd.z * 7.1 + sd.y * 3.3);
                float d = distance(p, cam);
                float hgt = length(p) - _EvoPlanetR;
                float fade = smoothstep(S * 0.5, S * 0.3, d) * smoothstep(0.7, 1.8, d)
                           * smoothstep(CloudDeck, CloudDeck - 6.0, hgt) * smoothstep(-0.6, 0.2, hgt);
                bool on = pick < keep && fade > 0.003;

                // the quad: a streak along the fall for rain (as long as it falls in a frame or two), a round flake facing
                // the camera for snow; never thinner than about a pixel, fainter instead
                float3 V = normalize(cam - p);
                float px = d * 0.0011;                                    // about a pixel at 1080p, 60° (m)
                float3 axis, side; float len, wid, a;
                if (snow > 0.5)
                {
                    float3 camR = UNITY_MATRIX_V[0].xyz, camU = UNITY_MATRIX_V[1].xyz;
                    float sz = lerp(0.045, 0.085, frac(sd.y * 5.3));
                    wid = max(sz, px * 1.6); len = wid;
                    axis = camU; side = camR;
                    a = 0.85 * min(1.0, sz / wid);
                }
                else
                {
                    axis = normalize(vel);
                    side = normalize(cross(axis, V));
                    len = lerp(0.45, 0.75, frac(sd.z * 3.9));
                    wid = max(0.011, px);
                    a = 0.32 * min(1.0, 0.011 / wid * 1.5);
                }
                float k = on ? 1.0 : 0.0;
                float3 wp = p + (axis * (v.positionOS.y * len) + side * (v.positionOS.x * wid)) * k;
                o.positionCS = TransformWorldToHClip(wp);
                o.uv = v.positionOS.xy * 2.0;

                // lit as the air is: the sky's light, and the sun's when it is up (under rain cloud: a dimmer sun)
                Light L = GetMainLight();
                float day = saturate(dot(up, L.direction) * 2.0 + 0.1);
                half3 lit = _EvoSkyAmbient.rgb * 1.3 + L.color * day * 0.45;
                half3 tint = lerp(half3(0.78, 0.86, 0.95), half3(1, 1, 1), snow);
                o.col = half4(tint * lit, a * fade * k * lerp(0.6 + 0.4 * rain, 1.0, snow));
                o.snow = snow;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half a;
                if (i.snow > 0.5) a = smoothstep(1.0, 0.35, length(i.uv));                         // a soft round flake
                else a = (1 - abs(i.uv.x)) * smoothstep(1.0, 0.1, abs(i.uv.y)) * (0.6 + 0.4 * (i.uv.y * 0.5 + 0.5));   // a streak, brighter at its head
                a *= i.col.a;
                clip(a - 0.003);
                return half4(i.col.rgb, a);
            }
            ENDHLSL
        }
    }
}
