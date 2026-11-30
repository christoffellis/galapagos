// Lake water for the evolution replay: gentle waves, fresnel, sun glint, soft shadows, fog.
// The sea and big lakes (planet runs) also get surf: lines of foam rolling in to the beach and the waterline washing up
// and back down the sand. Now and then a stretch of coast glows at night where the waves break (bioluminescent plankton).
// uv0 (planet): distance from shore (> 0 in the water), size of this body of water, 1 = valid, near a river's mouth (no surf)
Shader "Evolution/Water"
{
    Properties
    {
        _Shallow ("Shallow colour (palette 41)", Color) = (0.055, 0.686, 0.608, 1)
        _Deep ("Deep colour (palette 39)", Color) = (0.043, 0.369, 0.396, 1)
        _Opacity ("Opacity", Range(0, 1)) = 0.78
        _WaveHeight ("Wave height", Range(0, 0.5)) = 0.14
        _Foam ("Foam colour (palette 8)", Color) = (0.86, 0.93, 0.92, 1)
        _GlowCol ("Plankton glow (palette 42)", Color) = (0.2, 0.9, 0.8, 1)
        _Surf ("Surf strength", Range(0, 2)) = 1
        _SurfSize ("Water size for full surf", Range(1, 60)) = 14
        _Plankton ("Plankton glow", Range(0, 3)) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "EvoGlowLights.hlsl"
            #include "EvoCurve.hlsl"
            #include "EvoClimate.hlsl"
            #include "EvoStyle.hlsl"
            #include "EvoShore.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Shallow;
                half4 _Deep;
                half _Opacity;
                half _WaveHeight;
                half4 _Foam;
                half4 _GlowCol;
                half _Surf, _SurfSize, _Plankton;
            CBUFFER_END


            struct Attributes { float4 positionOS : POSITION; float4 uv0 : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float fogFactor : TEXCOORD2;
                float4 shore : TEXCOORD3;          // distance from shore, surf amount (0 small or old water), 1 valid, how big the water is (0..1)
            };

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                float a = Hash21(i), b = Hash21(i + float2(1, 0)), c = Hash21(i + float2(0, 1)), d = Hash21(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            // a 2D coordinate that works anywhere on the planet (the dominant plane of the position)
            float2 Plane(float3 p)
            {
                float3 a = abs(p);
                return a.x > a.y && a.x > a.z ? p.yz : a.y > a.z ? p.xz : p.xy;
            }

            // 1 where v < edge, 0 beyond, with a one-pixel soft edge (crisp at any distance)
            float Crisp(float v, float edge) { float w = max(fwidth(v), 1e-4); return saturate((edge - v) / w + 0.5); }

            // the swash: the waterline runs up the beach and back, every few seconds
            float Swash(float d, float t) { return sin(t * 0.85 - d * 0.9); }

            float wave(float2 p, float t)
            {
                return sin(p.x * 0.35 + t * 1.1) * 0.6 + sin(p.y * 0.27 - t * 0.8) * 0.5 + sin((p.x + p.y) * 0.9 + t * 2.1) * 0.25;
            }

            Varyings VertCore(float3 p, float4 uv0)
            {
                Varyings o;
                float t = _Time.y;
                float h = wave(p.xz, t) * _WaveHeight;
                float hx = wave(p.xz + float2(0.5, 0), t) * _WaveHeight - h;
                float hz = wave(p.xz + float2(0, 0.5), t) * _WaveHeight - h;
                float surf = uv0.z > 0.5 ? saturate(uv0.y / _SurfSize) * _Surf : 0;
                surf *= 1 - saturate(uv0.w);                      // no surf rolling in across a river's mouth
                o.shore = float4(uv0.x, surf, uv0.z, uv0.z > 0.5 ? saturate(uv0.y / _SurfSize) : 0);
                if (_EvoPlanetR > 0)
                {
                    float3 upv = normalize(p);
                    // near a big water's shore the surface surges up the sand and drains back (the edge laps)
                    float nearShore = 1 - smoothstep(0.5, 5, abs(uv0.x - 0.5));
                    h += Swash(uv0.x, _Time.y) * 0.1 * surf * nearShore;
                    p += upv * h;                                  // waves rise along the local up on the planet
                    o.normalWS = upv;
                }
                else
                {
                    p.y += h;
                    o.normalWS = normalize(float3(-hx * 2, 1, -hz * 2));
                }
                p = EvoCurve(p);                                    // the globe bend (flat runs)
                o.positionWS = p;
                o.positionCS = TransformWorldToHClip(p);
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            Varyings vert(Attributes v) { return VertCore(TransformObjectToWorld(v.positionOS.xyz), v.uv0); }

            // x: the shore's signed distance, y: distance from the nearest river's edge
            float2 ShoreSd(float3 pw) { return EvoShore(pw).xy; }

            half4 frag(Varyings i) : SV_Target
            {
                // low poly: one flat normal per triangle, from the screen-space derivatives of the waved surface
                float3 n = normalize(cross(ddy(i.positionWS), ddx(i.positionWS)));
                if (dot(n, i.normalWS) < 0) n = -n;               // face up (the local up on the planet)
                n = normalize(lerp(n, normalize(i.normalWS), 0.15));
                float3 viewDir = normalize(_WorldSpaceCameraPos - i.positionWS);
                float big = _EvoPlanetR > 0 ? i.shore.w : 0;
                // the distance from the shore, per pixel where the field is up (see ShoreSd), wandering a little
                float dS = i.shore.x, rE = 20;
                if (_EvoPlanetR > 0 && _EvoShoreOn > 0.5 && i.shore.z > 0.5)
                {
                    float2 sh = ShoreSd(i.positionWS);
                    dS = sh.x + (Noise(Plane(i.positionWS) * 0.6) - 0.5) * 0.5;
                    rE = sh.y;
                }
                Light light = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half shadow = lerp(0.45, 1.0, light.shadowAttenuation);
                half fres = pow(1 - saturate(dot(n, viewDir)), 4);
                half3 water = lerp(_Shallow.rgb, _Deep.rgb, 0.5 + 0.5 * saturate(1 - fres * 2));
                if (_EvoPlanetR > 0 && i.shore.z > 0.5)
                {
                    // turquoise over the shallows by the shore, deeper and darker out over the deep water
                    float deep = smoothstep(1.0, 14.0, dS);
                    water = lerp(lerp(_Shallow.rgb, water, 0.5), _Deep.rgb * lerp(1.0, 0.8, big), deep);
                }
                half3 color = water * (light.color * saturate(dot(n, light.direction)) * 0.6 * shadow + _EvoSkyAmbient.rgb)
                            + _EvoSkyAmbient.rgb * fres * 1.2
                            + EvoGlowLight(i.positionWS, n) * (0.35 + fres);   // glowing animals light the water
                half3 h = normalize(light.direction + viewDir);
                color += light.color * pow(saturate(dot(n, h)), 90) * 1.6 * shadow;
                half alpha = saturate(_Opacity + fres * 0.3);

                // surf (sea and big lakes): foam lines rolling in to the beach, breaking up along the shore, and a band of
                // white where the wash runs up the sand
                float d = dS, surfAmt = i.shore.y, t = _Time.y;
                if (surfAmt > 0.001)
                {
                    float2 q = Plane(i.positionWS);
                    // cartoon foam, crisp edged (each edge a pixel wide, from fwidth): a solid band hugging the shore that runs
                    // up the sand and back, and thin lines rolling in from further out, broken into dashes and thinning as
                    // they go out. (It used to be soft gradients: blurry glowing smudges up close.)
                    float swash = Swash(0, t) * 0.5 + 0.5;
                    float band = Crisp(d, 0.35 + 0.45 * swash) * Crisp(-d, 1.2);
                    float ph = d * 0.5 + t * 0.3;                        // lines move shoreward
                    float lineV = abs(frac(ph) - 0.5) / 0.5;            // distance from the line, in d units
                    float halfW = lerp(0.22, 0.05, saturate((d - 1.0) / 5.0));
                    float dash = Crisp(-(Noise(q * 0.22 + float2(t * 0.04, 0)) * 0.7 + Noise(q * 0.6) * 0.3), -0.42);
                    float lines = Crisp(lineV, halfW) * dash * Crisp(-d, -1.1) * Crisp(d, 6.0);
                    float foam = max(band, lines) * Crisp(-surfAmt, -0.15);
                    half3 foamCol = _Foam.rgb * (light.color * (0.5 + 0.5 * saturate(dot(normalize(i.normalWS), light.direction))) * shadow + _EvoSkyAmbient.rgb * 1.3);
                    color = lerp(color, foamCol, foam);
                    alpha = max(alpha, foam * 0.95);

                    // bioluminescence: only some stretches of coast, and only in the dark, glow where the waves break,
                    // with a few sparks flickering in the swell beyond
                    float night = smoothstep(0.55, 0.2, dot(light.color, half3(0.2126, 0.7152, 0.0722)) * saturate(dot(normalize(i.normalWS), light.direction) + 0.2));
                    float patch = smoothstep(0.66, 0.85, Noise(q / 38.0 + float2(t * 0.004, 0)));
                    float spark = step(0.992, Hash21(floor(q * 2.5) + floor(t * 1.5))) * (1 - smoothstep(2, 9, d));
                    float glow = patch * night * _Plankton * saturate(surfAmt) * (foam * 1.8 + spark * 1.2);
                    color += _GlowCol.rgb * glow;
                    alpha = max(alpha, saturate(glow));
                }
                // where a river runs in: its water pushes out into the lake or sea in crisp lines rolling away from the
                // mouth (the surf is held off there), thinning as they spread
                if (rE < 9 && d > -0.5)
                {
                    float tt = _Time.y;
                    float outV = abs(frac(rE * 0.45 - tt * 0.35) - 0.5) / 0.5;
                    float halfW = lerp(0.16, 0.04, saturate(rE / 8));
                    float2 q2 = Plane(i.positionWS);
                    float dash2 = Crisp(-(Noise(q2 * 0.3 - float2(0, tt * 0.05)) * 0.7 + Noise(q2 * 0.8) * 0.3), -0.38);
                    float outL = Crisp(outV, halfW) * dash2 * Crisp(rE, 8.5) * Crisp(-rE, -0.3) * Crisp(-d, -0.6);
                    half3 outCol = _Foam.rgb * (light.color * 0.75 * shadow + _EvoSkyAmbient.rgb * 1.2);
                    color = lerp(color, outCol, outL * 0.9);
                    alpha = max(alpha, outL * 0.9);
                }
                if (_EvoPlanetR > 0)
                {
                    // frozen where it is cold enough: polar lakes and winter ponds turn to ice
                    float ice = smoothstep(0.13, 0.06, EvoTemperature(i.positionWS));
                    half3 iceCol = (light.color * saturate(dot(normalize(i.normalWS), light.direction)) * shadow + _EvoSkyAmbient.rgb * 1.4);
                    color = lerp(color, iceCol, ice);
                    alpha = lerp(alpha, 1, ice);
                }
                // a little past the shore the surface fades out (it is under the bank there, except where it runs on into
                // a river's carved channel: EvoWorld.WaterArraysP)
                if (i.shore.z > 0.5) alpha *= smoothstep(-2.0, -0.6, d);   // gone before the mesh ends (its edge is the 3.2 grid's sawtooth)
                // standing water lies flat: a facet tilted far past any wave (where the level map steps, at a river's
                // mouth or a corner off its neighbours) fades out instead of showing as a bright sloping plate
                if (_EvoPlanetR > 0)
                {
                    float3 fn = normalize(cross(ddy(i.positionWS), ddx(i.positionWS)));
                    float tilt = 1 - abs(dot(fn, normalize(i.positionWS)));
                    alpha *= 1 - smoothstep(0.03, 0.08, tilt);
                }
                return half4(MixFog(EvoStylize(color), i.fogFactor), alpha);
            }
            ENDHLSL
        }
    }
}
