// The tide pool's surface seen from below (the pond game's swimmer looks up at it). Water's ceiling as a diver sees it:
// Snell's window, a bright disc overhead where the sky comes through (within ~49 degrees of straight up), and past its
// rim the surface a mirror (total internal reflection) that shows the water itself, a silvery teal sheet. Ripples
// wobble the window's rim and glint in the sunlight; far off it fades into the underwater haze (fog), so the surface
// reads as a ceiling that runs off into the murk. Drawn on the same mesh as Evolution/Water, front faces culled
// (Evolution/Water culls the back), with its waves, so the two sides meet.
Shader "Hidden/Evolution/PondSurfaceUnder"
{
    Properties
    {
        _Sky ("Window (sky through the surface)", Color) = (0.78, 0.93, 0.92, 1)
        _Mirror ("Mirror (the water reflected)", Color) = (0.16, 0.52, 0.52, 1)
        _WaveHeight ("Wave height", Range(0, 0.5)) = 0.03
        _Ripple ("Ripples", Range(0, 1)) = 0.35
        _Alpha ("Opacity", Range(0, 1)) = 0.92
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
            Cull Front

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            #include "EvoGlowLights.hlsl"
            #include "EvoCurve.hlsl"
            #include "EvoClimate.hlsl"
            #include "EvoStyle.hlsl"
            #include "EvoShore.hlsl"
            #include "EvoWaterStyle.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Sky, _Mirror;
                half _WaveHeight, _Ripple, _Alpha;
            CBUFFER_END

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float fogFactor : TEXCOORD2;
            };

            // Evolution/Water's waves (keep in step)
            float wave(float2 p, float t)
            {
                return sin(p.x * 0.35 + t * 1.1) * 0.6 + sin(p.y * 0.27 - t * 0.8) * 0.5 + sin((p.x + p.y) * 0.9 + t * 2.1) * 0.25;
            }

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 p = TransformObjectToWorld(v.positionOS.xyz);
                float t = _Time.y;
                float h = wave(p.xz, t) * _WaveHeight;
                float hx = wave(p.xz + float2(0.5, 0), t) * _WaveHeight - h;
                float hz = wave(p.xz + float2(0, 0.5), t) * _WaveHeight - h;
                p.y += h;
                o.normalWS = normalize(float3(-hx * 2, 1, -hz * 2));
                o.positionWS = p;
                o.positionCS = TransformWorldToHClip(p);
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 pw = i.positionWS;
                float3 n = EvoWaterRipple(pw, normalize(i.normalWS), _Time.y, _Ripple);
                float3 v = normalize(pw - _WorldSpaceCameraPos);          // looking up at the surface
                // the angle from straight up, bent by the ripples: inside Snell's window (cos > 0.66) the sky shows
                float c = dot(v, n);
                float win = smoothstep(0.60, 0.72, c);
                Light light = GetMainLight();
                half sun = saturate(light.color.r * 0.3 + light.color.g * 0.59 + light.color.b * 0.11);
                half3 ambient = SampleSH(half3(0, 1, 0));
                // the window: the bright sky, brightest straight up; a thin bright ring at its rim (where the far sky is
                // squeezed into the edge)
                half3 sky = _Sky.rgb * (0.35 + 0.9 * sun + 0.4 * ambient) * (0.8 + 0.35 * smoothstep(0.7, 1.0, c));
                half rim = exp(-pow((c - 0.66) / 0.025, 2)) * 0.5;
                // the mirror: the water reflected, with the ripples catching the light as they tilt
                float tilt = saturate(length(n.xz) * 6);
                half3 mirror = _Mirror.rgb * (0.4 + 0.6 * sun + 0.5 * ambient) * (0.85 + 0.5 * tilt);
                // the sun's own glint, refracted down through the window
                float3 ldir = light.direction;
                float3 refr = refract(-ldir, float3(0, -1, 0), 1.0 / 1.33);    // the sunbeam as it goes into the water
                half glint = pow(saturate(dot(v, normalize(-refr + (n - float3(0, 1, 0)) * 0.8))), 220) * 3 * sun;
                half3 col = lerp(mirror, sky, win) + rim * sky + glint * light.color;
                col = MixFog(col, i.fogFactor);
                return half4(col, _Alpha);
            }
            ENDHLSL
        }
    }
}
