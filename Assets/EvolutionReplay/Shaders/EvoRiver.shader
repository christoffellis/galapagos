// River water for the evolution replay (planet runs with river lines). All the rivers are one mesh (EvoWorld.RiverArraysP:
// a fine grid over the cube map wherever a river reaches), so where they meet, bend back or run side by side there is
// one surface: nothing overlaps. Each corner says how the water is there; this shader decides the look from it:
//   normal (not a normal): x how far downstream, continuous through junctions (streaks scroll along it, the way the
//        water level falls), y across from the nearest river's centre line
//   uv0: x distance from the nearest open water of any river (< 0 in it), y that river's open radius, z where the water
//        ends past the open water (the flat bed's edge), w opacity (fading in at a source, out at a dead end or a lake)
//   uv1: x slope (drop per unit), y foam below a fall, z slope over the stretch around (rapids), w distance from a spring
// Deep down the middle, shallows over the flat bed to the banks, streaks carried along the flow, white water in rapids
// and down falls, a lace of foam along the banks, a spring boiling up with rings spreading from it. Same light as the
// lake water (Evolution/Water); foam drawn crisp, as the sea's surf is.
Shader "Evolution/River"
{
    Properties
    {
        _Shallow ("Shallow colour (palette 41)", Color) = (0.055, 0.686, 0.608, 1)
        _Deep ("Deep colour (palette 39)", Color) = (0.043, 0.369, 0.396, 1)
        _Foam ("Foam colour (palette 8)", Color) = (0.86, 0.93, 0.92, 1)
        _Opacity ("Opacity", Range(0, 1)) = 0.8
        _Flow ("Flow speed", Range(0, 4)) = 1.2
        _SlowSpeed ("Slow water speed", Range(0, 5)) = 0.7
        _MedSpeed ("Rapids speed", Range(0, 10)) = 2.4
        _DropSpeed ("Falls speed", Range(0, 20)) = 7
        _RapidSlope ("Rapids from slope", Range(0, 1)) = 0.06
        _DropSlope ("Falls from slope", Range(0, 2)) = 0.45
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+1" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Back                     // the top only (from below, beside a river riding above its bank, it showed its underside)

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

            CBUFFER_START(UnityPerMaterial)
                half4 _Shallow;
                half4 _Deep;
                half4 _Foam;
                half _Opacity;
                half _Flow, _SlowSpeed, _MedSpeed, _DropSpeed, _RapidSlope, _DropSlope;
            CBUFFER_END
            float _EvoRiverDebug;                // 1: tint by kind (r spring, g rapids, b falls); 2: coverage (pink open water, yellow shallows)

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;        // x downstream, y across (see the top)
                float4 uv0 : TEXCOORD0;
                float4 uv1 : TEXCOORD1;
            };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 sx : TEXCOORD1;            // x downstream, y across
                float4 uv0 : TEXCOORD2;
                float4 uv1 : TEXCOORD3;
                float fogFactor : TEXCOORD4;
            };

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            // 1 where v < edge, 0 beyond, with a one-pixel soft edge (crisp cartoon shapes at any distance)
            float Crisp(float v, float edge) { float w = max(fwidth(v), 1e-4); return saturate((edge - v) / w + 0.5); }

            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                float a = Hash21(i), b = Hash21(i + float2(1, 0)), c = Hash21(i + float2(0, 1)), d = Hash21(i + float2(1, 1));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            // a 2D coordinate anywhere on the planet (the dominant plane of the position)
            float2 Plane(float3 p)
            {
                float3 a = abs(p);
                return a.x > a.y && a.x > a.z ? p.yz : a.y > a.z ? p.xz : p.xy;
            }

            // how much of each kind of water: x slow, y rapids, z falls
            float3 Kinds(float slope, float slopeWide)
            {
                float drop = smoothstep(_DropSlope * 0.7, _DropSlope * 1.5, slope);
                float med = smoothstep(_RapidSlope * 0.6, _RapidSlope * 1.8, max(slope, slopeWide)) * (1 - drop);
                return float3(1 - med - drop, med, drop);
            }

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 p = TransformObjectToWorld(v.positionOS.xyz);
                float3 up = _EvoPlanetR > 0 ? normalize(p) : float3(0, 1, 0);
                float t = _Time.y;
                float3 k = Kinds(v.uv1.x, v.uv1.z);
                // small ripples running downstream (none at the edges, so the banks stay put); choppy standing waves in rapids
                float s = v.normalOS.x, x = v.normalOS.y;
                float inner = 1 - smoothstep(-0.5, v.uv0.z, v.uv0.x);
                float h = (sin(s * 1.3 - t * _SlowSpeed * _Flow * 1.4 + x * 0.7) * 0.5 + sin(s * 0.55 + x * 1.9 - t * 0.9) * 0.5) * (0.035 * k.x + 0.02 * k.z)
                        + sin(s * 2.6 - t * _MedSpeed * _Flow * 2.2 + x * 1.3) * 0.06 * k.y;
                h *= inner;
                // a spring wells up: a low dome at the river's head, rising and settling
                h += 0.07 * (1 - smoothstep(0.0, 1.6, v.uv1.w)) * (0.75 + 0.25 * sin(t * 3.1));
                p += up * h;
                p = EvoCurve(p);
                o.positionWS = p;
                o.sx = v.normalOS.xy;
                o.positionCS = TransformWorldToHClip(p);
                o.uv0 = v.uv0;
                o.uv1 = v.uv1;
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float dU = i.uv0.x, rr = max(i.uv0.y, 0.3), shelfW = i.uv0.z, fade = i.uv0.w;
                float slope = i.uv1.x, foamV = i.uv1.y, spD = i.uv1.w;
                float t = _Time.y;
                float3 k = Kinds(slope, i.uv1.z);
                float3 up = _EvoPlanetR > 0 ? normalize(i.positionWS) : float3(0, 1, 0);
                float inWater = 1 - smoothstep(-0.15 * rr, 0, dU);    // the open channel (not the shallows)

                float s = i.sx.x, xm = i.sx.y;                      // downstream, across (units)
                float2 q = Plane(i.positionWS);

                // slow: lazy streaks drifting downstream (pools and gentle runs)
                float2 fs = float2(xm * 1.1, (s - t * _SlowSpeed * _Flow) * 0.22);
                float n1 = Noise(fs), n2 = Noise(fs * float2(2.3, 2.1) + 7.1);
                float slowN = n1 * 0.65 + n2 * 0.35;
                // rapids: tighter, quicker streaks with whitecaps breaking mid-channel
                float2 fm = float2(xm * 1.9, (s - t * _MedSpeed * _Flow) * 0.5);
                float medN = Noise(fm) * 0.6 + Noise(fm * float2(2.2, 2.6) + 3.3) * 0.4;
                float medFoam = Crisp(-medN, -0.68) * Crisp(dU, -0.3 * rr) * 0.9;
                // falls: long threads of water pouring down, white with clear water between
                float2 fd = float2(xm * 3.4, (s - t * _DropSpeed * _Flow) * 0.1);
                float dropN = Noise(fd) * 0.6 + Noise(fd * float2(1.7, 1.3) + 11.7) * 0.4;
                float dropFoam = Crisp(-dropN, -0.56) * 0.95;
                // the pool below a fall: bubbly patches drifting off slowly
                float2 fp = float2(xm * 1.5, (s - t * _SlowSpeed * _Flow * 0.6) * 0.6);
                float poolFoam = Crisp(-(Noise(fp) * 0.7 + Noise(fp * 2.7 + 5.1) * 0.3), -(0.78 - 0.22 * foamV)) * Crisp(-foamV, -0.08) * (1 - k.z);
                float streak = slowN * k.x + medN * k.y + dropN * k.z;

                // low poly: a flat normal per triangle, nudged by the streaks so the light glints along the flow
                float3 n = normalize(cross(ddy(i.positionWS), ddx(i.positionWS)));
                if (dot(n, up) < 0) n = -n;
                n = normalize(lerp(n, up, 0.25) + (streak - 0.5) * 0.25 * normalize(cross(up, ddx(i.positionWS) + 1e-5)));
                float3 viewDir = normalize(_WorldSpaceCameraPos - i.positionWS);
                Light light = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half shadow = lerp(0.45, 1.0, light.shadowAttenuation);
                half fres = pow(1 - saturate(dot(n, viewDir)), 4);

                // deep down the open water, shallower over the flat bed; shaded as the lakes are
                float depth = 1 - smoothstep(-0.7 * rr, 0.05 * rr, dU);
                half3 water = lerp(_Shallow.rgb, _Deep.rgb, (0.55 + 0.45 * saturate(1 - fres * 2)) * lerp(0.7, 1.0, depth));

                // white water: whitecaps in rapids, the falls, the pool below, and a lace of foam along the banks (where the
                // open water meets the shelf: one surface for all the rivers, so never across a junction)
                // (a steady pattern: flowing, its two phases crossed into a hatch along the thin band)
                float laceN = Noise(q * 0.45 + 5.3) * 0.7 + Noise(q * 1.1 + 9.1) * 0.3;
                float bankFoam = Crisp(-dU, 0.16 * rr) * Crisp(dU, 0.35) * Crisp(-laceN, -0.5) * (0.7 + 0.3 * k.y);
                // a spring: the water boils up at its head (churning white), rings spread out over its pool and fade
                float bubbles = 0;
                if (spD < 5)
                {
                    float boilN = Noise(q * 2.6 + float2(t * 0.9, -t * 1.3)) * 0.6 + Noise(q * 5.3 - t * 1.7) * 0.4;
                    float boil = Crisp(-boilN, -0.5) * Crisp(spD, 0.9);
                    float wave = frac(spD * 0.9 - t * 0.55);                     // rings, ~1.1 apart, moving outward
                    float ring = Crisp(abs(wave - 0.5), 0.05) * Crisp(spD, 3.5) * Crisp(-spD, -0.8);
                    bubbles = saturate(boil + ring * 0.45) * (1 - smoothstep(-0.2, 0.5, dU));   // on its pool's open water only
                }
                float foam = saturate(medFoam * k.y + dropFoam * k.z * inWater + poolFoam * inWater + bankFoam + bubbles);

                half3 color = water * (light.color * saturate(dot(n, light.direction)) * 0.6 * shadow + _EvoSkyAmbient.rgb)
                            + _EvoSkyAmbient.rgb * fres * 1.2
                            + EvoGlowLight(i.positionWS, n) * (0.35 + fres);
                half3 hv = normalize(light.direction + viewDir);
                color += light.color * pow(saturate(dot(n, hv)), 140) * 0.9 * shadow * (0.5 + streak);
                half3 foamCol = _Foam.rgb * (light.color * (0.55 + 0.45 * saturate(dot(up, light.direction))) * shadow + _EvoSkyAmbient.rgb * 1.2);
                color = lerp(color, foamCol, foam);

                // solid water over the whole flat bed, fading out only in its last 1.5 units before the bank rises
                float edge = 1 - smoothstep(max(0, shelfW - 1.5), shelfW, dU);
                half alpha = saturate(_Opacity + 0.1 * depth + fres * 0.25) * lerp(0.6, 1, 1 - smoothstep(-0.5 * rr, 0, dU));
                alpha = lerp(alpha, 0.9, k.z * inWater);             // a fall is a solid sheet of water
                alpha = max(alpha, foam * 0.95) * edge * fade;

                if (_EvoPlanetR > 0)
                {
                    // frozen where it is cold enough (still water freezes first; fast water stays open a little longer)
                    float ice = smoothstep(0.13, 0.06, EvoTemperature(i.positionWS)) * (1 - saturate(slope * 2) * 0.6);
                    half3 iceCol = light.color * saturate(dot(up, light.direction)) * shadow + _EvoSkyAmbient.rgb * 1.4;
                    color = lerp(color, iceCol, ice);
                    alpha = lerp(alpha, edge * fade, ice);
                }
                if (_EvoRiverDebug > 1.5)
                {
                    if (edge * fade < 0.02) discard;
                    return half4(dU < 0 ? half3(1, 0, 1) : half3(1, 1, 0), 1);
                }
                if (_EvoRiverDebug > 0.5)
                {
                    color = lerp(color, half3(1 - smoothstep(1.5, 6.0, spD), k.y, k.z), 0.85);
                    alpha = max(alpha, 0.9 * edge);
                }
                return half4(MixFog(EvoStylize(color), i.fogFactor), alpha);
            }
            ENDHLSL
        }
    }
}
