// The main menu planet's clouds (EvoReplayDirector.MenuStorm), over the still planet picture: generic weather, not the
// world's own (any clouds will do). Drawn with Graphics.DrawTexture over a quad spanning -_Extent..+_Extent planet radii
// (y up). Cheap on purpose: two reads of one small tileable noise texture (r, g: two scales) for the cloud and two for
// its shadow, laid on the planet's own longitude and latitude (_E1, _N, _E2: its frame, _N the axis), drifting round
// that axis by _Swirl (the tropics quicker than the poles), cut by _Cover. At rest _Cover is the world's usual
// cloudiness; when the seed changes it grows to 1, the globe clouded over while the picture swaps, then falls back.
Shader "Hidden/Evolution/MenuStorm"
{
    Properties
    {
        _MainTex ("Unused", 2D) = "white" {}
        _Noise ("Tileable noise", 2D) = "gray" {}
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off ZTest Always Cull Off

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_Noise); SAMPLER(sampler_Noise);
            float4 _Sun, _Night, _Air, _E1, _N, _E2;
            float4 _Shift;
            float _Cover, _Swirl, _T, _Alpha, _Extent, _Linear;

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                return o;
            }

            // cloud noise at q (planet frame, y the axis)
            float CloudN(float3 q)
            {
                float lat = asin(clamp(q.y, -1, 1));
                float lon = atan2(q.z, q.x) / (2 * PI);                      // -0.5..0.5, one turn
                lon += _Swirl * (0.6 + 0.4 * cos(lat));                     // wound round the axis, the tropics ahead
                // whole tiles round the turn (no seam); flattened along the latitudes so it streams like weather
                float2 p1 = float2(lon * 3, lat / PI * 3.2) + _Shift.xy + float2(_T * 0.004, 0);
                float2 p2 = float2(lon * 7, lat / PI * 6.5) + _Shift.zw - float2(_T * 0.006, 0);
                // explicit level: atan2's wrap would pick a blurry mip on the seam
                return SAMPLE_TEXTURE2D_LOD(_Noise, sampler_Noise, p1, 0).r * 0.65 + SAMPLE_TEXTURE2D_LOD(_Noise, sampler_Noise, p2, 0).g * 0.35;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 xy = (i.uv * 2 - 1) * _Extent;
                float d = length(xy);
                float disc = saturate((1.01 - d) / max(fwidth(d), 1e-5) + 0.5);
                if (disc <= 0 || _Cover <= 0.001) discard;
                float dz = sqrt(max(0, 1 - d * d));

                // on the planet's own frame: y its axis
                float3 N0 = normalize(float3(xy, dz));
                float3 q = float3(dot(N0, _E1.xyz), dot(N0, _N.xyz), dot(N0, _E2.xyz));
                float n = CloudN(q);
                // the cut: at _Cover 1 every pixel is cloud; the edge stays soft and billowy as it moves
                float cut = 1 - _Cover * 1.25;
                float cl = smoothstep(cut, cut + 0.1, n);
                // a soft shadow: the cloud a little toward the sun, on the day side
                float3 L = _Sun.xyz;
                float3 Lq = float3(dot(L, _E1.xyz), dot(L, _N.xyz), dot(L, _E2.xyz));
                float sh = smoothstep(cut, cut + 0.1, CloudN(normalize(q + Lq * 0.03)));

                // lit by the picture's sun: soft wrap, thicker cloud a touch brighter, the night side dim and blue
                float3 N3 = N0;
                float ndl = dot(N3, _Sun.xyz);
                float lit = saturate(ndl * 0.9 + 0.1);
                float3 col = (0.2 + 0.9 * lit) * (0.86 + 0.2 * n);
                col = lerp(col, _Night.rgb + 0.12, saturate(-ndl * 2.5) * 0.6);
                col = lerp(col, _Air.rgb, pow(1 - dz, 2.5) * 0.6 * saturate(ndl + 0.35));
                float shadow = sh * 0.3 * saturate(ndl * 2 + 0.2) * (1 - cl);
                float A = cl + shadow;
                col = col * cl / max(A, 1e-4);                               // the shadow part is black
                if (_Linear > 0.5) col = pow(max(col, 0), 2.2);
                return half4(col, A * disc * _Alpha);
            }
            ENDHLSL
        }
    }
}
