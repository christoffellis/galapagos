// River water for the evolution replay (planet runs with river lines). All the rivers are one mesh (EvoWorld.RiverArraysP:
// a fine grid over the cube map wherever a river reaches), so where they meet, bend back or run side by side there is
// one surface: nothing overlaps. Each corner says how the water is there; this shader decides the look from it:
//   normal (not a normal): x how far downstream, continuous through junctions (streaks scroll along it, the way the
//        water level falls), y across from the centre lines of the rivers near (blended, so it runs on through junctions)
//   uv0: x distance from the nearest open water of any river (< 0 in it), y that river's open radius, z where the water
//        ends past the open water (the flat bed's edge), w opacity (fading in at a source, out at a dead end or a lake)
//   uv1: x slope (drop per unit), y foam below a fall, z slope over the stretch around (rapids), w distance from a spring
// Deep teal down the middle, turquoise over the clear shallows, ending at a waterline a little way up the flat bed (the
// rest of the bed shows as wet sand), streaks carried along the flow, white water in rapids and down falls, foam along
// the waterline in the sea's surf style, a spring boiling up with rings spreading from it. Lit, foamed and frozen as
// the lake water is (EvoWaterStyle.hlsl).
Shader "Evolution/River"
{
    Properties
    {
        _Shallow ("Shallow colour (palette 41)", Color) = (0.055, 0.686, 0.608, 1)
        _Deep ("Deep colour (palette 39)", Color) = (0.043, 0.369, 0.396, 1)
        _Foam ("Foam colour (palette 8)", Color) = (0.86, 0.93, 0.92, 1)
        _Opacity ("Opacity", Range(0, 1)) = 0.8
        _ShallowOpacity ("Shallows opacity", Range(0, 1)) = 0.42
        _Shore ("Shallows reach past the open water", Range(0, 4)) = 1.1
        _Lace ("Bank foam (surf lines)", Range(0, 1)) = 1
        _Flow ("Flow speed", Range(0, 4)) = 1.2
        _SlowSpeed ("Slow water speed", Range(0, 5)) = 0.7
        _MedSpeed ("Rapids speed", Range(0, 10)) = 2.4
        _DropSpeed ("Falls speed", Range(0, 20)) = 7
        _Absorb ("How quickly the water closes over the bed (per unit)", Range(0.05, 4)) = 0.55
        _Bend ("Refraction", Range(0, 0.2)) = 0.04
        _Sink ("Extra surface drop (the mesh already sits RiverSink under the carved level)", Range(0, 1.5)) = 0
        _Ripple ("Ripples", Range(0, 1)) = 0.16
        _Rim ("Foam rim where it meets things", Range(0, 0.5)) = 0.1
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
            #include "EvoWaterStyle.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Shallow;
                half4 _Deep;
                half4 _Foam;
                half _Opacity, _ShallowOpacity, _Shore, _Lace;
                half _Flow, _SlowSpeed, _MedSpeed, _DropSpeed, _RapidSlope, _DropSlope;
                half _Absorb, _Bend, _Ripple, _Rim, _Sink;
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
                float3 up = EvoUp(p);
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
                // the shallows slope down onto the flat shelf (0.22 under the river's level, EvoWorld.CarveOne): held
                // level, the water's edge hung in the air over the sand like a glass wall
                // (the mesh itself sits EvoWorld.RiverSink under the carved level, easing up into lakes; _Sink adds to it)
                float rr0 = max(v.uv0.y, 0.3);
                h -= _Sink + 0.19 * smoothstep(0.0, _Shore + 0.3 * rr0 + 0.2, v.uv0.x);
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
                float3 pw = i.positionWS;
                float3 up = EvoUp(pw);
                float inWater = 1 - smoothstep(-0.15 * rr, 0, dU);    // the open channel (not the shallows)
                float wD = fwidth(dU);                              // dU across a pixel

                // the waterline: a little way out over the flat bed (further for a wider river), wandering so it doesn't
                // follow the mesh, and always short of where the bed rises into the bank. (The water used to run on over
                // the whole bed, half see-through over pale sand: a wide milky band down both sides of every river.)
                float shoreN = EvoNoise3(pw * 0.35) * 0.7 + EvoNoise3(pw * 1.1 + 17.3) * 0.3;
                float wl = min(_Shore + 0.3 * rr + (shoreN - 0.5) * 0.9, shelfW - 0.4);
                float dW = dU - wl;                                 // < 0 in the water
                float inside = Crisp(dW, 0, wD);

                float s = i.sx.x, xm = i.sx.y;                      // downstream, across (units)

                // slow: lazy streaks drifting downstream (pools and gentle runs)
                float2 fs = float2(xm * 1.1, (s - t * _SlowSpeed * _Flow) * 0.22);
                float slowN = EvoNoise2(fs) * 0.65 + EvoNoise2(fs * float2(2.3, 2.1) + 7.1) * 0.35;
                // rapids: tighter, quicker streaks with whitecaps breaking mid-channel
                float2 fm = float2(xm * 1.9, (s - t * _MedSpeed * _Flow) * 0.5);
                float medN = EvoNoise2(fm) * 0.6 + EvoNoise2(fm * float2(2.2, 2.6) + 3.3) * 0.4;
                float medFoam = Crisp(-medN, -0.68) * Crisp(dU, -0.3 * rr, wD) * 0.9;
                // falls: long threads of water pouring down, white with clear water between
                float2 fd = float2(xm * 3.4, (s - t * _DropSpeed * _Flow) * 0.1);
                float dropN = EvoNoise2(fd) * 0.6 + EvoNoise2(fd * float2(1.7, 1.3) + 11.7) * 0.4;
                float dropFoam = Crisp(-dropN, -0.56) * 0.95;
                // the pool below a fall: bubbly patches drifting off slowly
                float2 fp = float2(xm * 1.5, (s - t * _SlowSpeed * _Flow * 0.6) * 0.6);
                float poolFoam = Crisp(-(EvoNoise2(fp) * 0.7 + EvoNoise2(fp * 2.7 + 5.1) * 0.3), -(0.78 - 0.22 * foamV)) * Crisp(-foamV, -0.08) * (1 - k.z);
                float streak = slowN * k.x + medN * k.y + dropN * k.z;

                // smooth and rippling, nudged by the streaks so the light glints along the flow
                float3 n = EvoWaterRipple(pw, up, t, _Ripple);
                n = normalize(n + (streak - 0.5) * 0.25 * normalize(cross(up, ddx(pw) + 1e-5)));
                half rainRing = EvoRainRings(n, pw, up, t);                                     // drops landing
                float3 viewDir = normalize(_WorldSpaceCameraPos - pw);
                Light light = GetMainLight(TransformWorldToShadowCoord(pw));
                half shadow = EvoWaterShadow(light, pw);
                half fres = pow(1 - saturate(dot(n, viewDir)), 4);

                // coloured by depth as the lake is (turquoise by its shore, darker out over the deep): teal down the
                // channel, turquoise over the shallows; the shallows reflect less of the sky, so the bed shows through
                float deep = smoothstep(-0.1 * rr, -0.9 * rr, dU);
                half3 base = lerp(_Shallow.rgb, _Deep.rgb, 0.5 + 0.5 * saturate(1 - fres * 2));
                half3 water = lerp(lerp(_Shallow.rgb, base, 0.25), lerp(base, _Deep.rgb, 0.5), deep);
                // seen into, as the lake: the bed through the shallows, closing over into the lit water down the channel
                EvoUnder under = EvoWaterUnder(i.positionCS, pw, n, _Bend);
                half3 color = EvoWaterSeen(under, EvoWaterShade(water, pw, n, light, shadow, fres, lerp(0.3, 1.0, inWater)), _Shallow.rgb, _Absorb, fres, light, shadow, t, up)
                            + EvoWaterGlint(n, viewDir, light, shadow) * (0.5 + streak);
                color += rainRing * 0.3 * EvoFoamColor(_Foam.rgb, up, light, shadow);

                // bank foam in the sea's surf style (Evolution/Water): a solid band hugging the waterline that laps in and
                // out along the bank, and thin lines out from it, parallel to the bank, broken into dashes and thinning
                // toward the channel, edging in to the bank as the sea's roll in to the beach. The dashes are laid out
                // along the flow (downstream distance, continuous through junctions) and drift downstream with it.
                // (They used to sit at the open channel's edge, out in the middle of the visible water, in dashes cut from
                // a per-cube-face plane: seams across the planet, and sub-pixel dashes flickering in the distance.)
                float dIn = -dW;                                   // into the water from the waterline
                float wB = wD;
                float side = xm >= 0 ? 0 : 17.3;                   // each bank its own dashes
                float swash = sin(t * 0.85 + s * 0.3 + side) * 0.5 + 0.5;
                float band = Crisp(dIn, 0.1 + 0.14 * swash, wB) * Crisp(-dIn, 0.05, wB);
                float ph = dIn * 0.8 + t * 0.25;                   // lines move bankward
                float lineV = abs(frac(ph) - 0.5) / 0.5;           // distance from the line (a line every 1.25 units)
                float halfW = lerp(0.2, 0.07, saturate((dIn - 0.4) / 2.0));
                float dashN = EvoNoise2(float2((s - t * _SlowSpeed * _Flow * 0.5) * 0.3, side + floor(ph) * 3.7)) * 0.7
                            + EvoNoise3(pw * 0.6) * 0.3;
                float lines = CrispLine(lineV, halfW, wB * 1.6) * Crisp(-dashN, -0.42) * Crisp(-dIn, -0.35, wB) * Crisp(dIn, wl + 0.4 * rr, wB);
                float lace = max(band, lines) * _Lace * (0.75 + 0.25 * k.y);
                // a spring: the water boils up at its head (churning white), rings spread out over its pool and fade
                float bubbles = 0;
                if (spD < 5)
                {
                    float boilN = EvoNoise3(pw * 2.6 + up * t * 1.1) * 0.6 + EvoNoise3(pw * 5.3 - up * t * 1.7 + 3.7) * 0.4;
                    float boil = Crisp(-boilN, -0.5) * Crisp(spD, 0.9);
                    float wave = frac(spD * 0.9 - t * 0.55);                     // rings, ~1.1 apart, moving outward
                    float ring = CrispLine(abs(wave - 0.5), 0.05, fwidth(spD) * 0.9) * Crisp(spD, 3.5) * Crisp(-spD, -0.8);
                    bubbles = saturate(boil + ring * 0.45) * (1 - smoothstep(-0.2, 0.5, dU));   // on its pool's open water only
                }
                float foam = saturate(medFoam * k.y + dropFoam * k.z * inWater + poolFoam * inWater + lace + bubbles
                                      + EvoContactFoam(under, pw, t, _Rim) * 0.9);   // a rim round rocks and legs in the stream
                color = lerp(color, EvoFoamColor(_Foam.rgb, up, light, shadow), foam);

                // near solid down the channel (as the lake is), clear over the shallows, ending at the waterline
                // the colour already holds what is seen through it (EvoWaterSeen), so it covers, up to the waterline
                half alpha = inside * fade;

                if (_EvoPlanetR > 0)
                {
                    // frozen where it is cold enough (still water freezes first; fast water stays open a little longer)
                    float ice = smoothstep(0.13, 0.06, EvoTemperature(pw)) * (1 - saturate(slope * 2) * 0.6);
                    color = lerp(color, EvoIceColor(pw, up, viewDir, light, shadow), ice);
                    alpha = lerp(alpha, inside * fade, ice);
                }
                if (_EvoRiverDebug > 1.5)
                {
                    if (inside * fade < 0.02) discard;
                    return half4(dU < 0 ? half3(1, 0, 1) : half3(1, 1, 0), 1);
                }
                if (_EvoRiverDebug > 0.5)
                {
                    color = lerp(color, half3(1 - smoothstep(1.5, 6.0, spD), k.y, k.z), 0.85);
                    alpha = max(alpha, 0.9 * inside);
                }
                return half4(MixFog(EvoStylize(color), i.fogFactor), alpha);
            }
            ENDHLSL
        }
    }
}
