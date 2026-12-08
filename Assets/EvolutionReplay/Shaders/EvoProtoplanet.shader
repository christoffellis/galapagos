// The loader's forming planet (EvoProtoplanet.cs), drawn into a texture by a command buffer.
// Pass 0, the surface: vertex colour is the cooled crust (rgb, linear) and how molten it still is (a = heat);
// where it's hot, churning lava glows through, breaking up along cracks as the crust grows over it. uv.x = sea (glint).
// Pass 1, the halo: a camera-facing quad behind the planet, the glow of its air round the limb.
Shader "Hidden/Evolution/Protoplanet"
{
    Properties
    {
        _Atmos ("Air", Color) = (1, 0.5, 0.2, 0.8)
        _Sun ("Sun direction", Vector) = (-0.6, 0.45, 0.64, 0)
        _CamPos ("Camera", Vector) = (0, 0, 4, 0)
        _T ("Time", Float) = 0
        _Lava ("Lava glow", Float) = 1
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        float4 _Atmos, _Sun, _CamPos;
        float _T, _Lava;

        float3 Lin(float3 c) { return pow(c, 2.2); }
        float H31(float3 p) { p = frac(p * 0.3183099 + 0.1); p *= 17.0; return frac(p.x * p.y * p.z * (p.x + p.y + p.z)); }
        float VN(float3 x)
        {
            float3 i = floor(x), f = frac(x); f = f * f * (3.0 - 2.0 * f);
            return lerp(lerp(lerp(H31(i), H31(i + float3(1, 0, 0)), f.x), lerp(H31(i + float3(0, 1, 0)), H31(i + float3(1, 1, 0)), f.x), f.y),
                        lerp(lerp(H31(i + float3(0, 0, 1)), H31(i + float3(1, 0, 1)), f.x), lerp(H31(i + float3(0, 1, 1)), H31(i + float3(1, 1, 1)), f.x), f.y), f.z);
        }
        float Fbm(float3 p)
        {
            float v = 0, a = 0.5;
            [unroll] for (int k = 0; k < 4; k++) { v += a * VN(p); p = p * 2.03 + 17.1; a *= 0.5; }
            return v / 0.9375;
        }
        ENDHLSL

        Pass
        {
            Name "Surface"
            ZWrite On ZTest LEqual Cull Off Blend Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 op : TEXCOORD0; float3 wn : TEXCOORD1; float3 wp : TEXCOORD2; half4 color : COLOR; float2 uv : TEXCOORD3; };
            Varyings vert(Attributes i)
            {
                Varyings o;
                o.wp = TransformObjectToWorld(i.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.wp);
                o.op = i.positionOS.xyz;
                o.wn = TransformObjectToWorldNormal(i.normalOS);
                o.color = i.color; o.uv = i.uv;
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                float heat = i.color.a;
                float3 p = normalize(i.op);
                // magma: a slow churn with a finer flow riding on it, the brightest where both run hot
                float m1 = Fbm(p * 3.5 + float3(_T * 0.045, -_T * 0.03, _T * 0.035));
                float m2 = Fbm(p * 10.0 + float3(0, -_T * 0.11, _T * 0.05) + m1 * 1.6);
                float lv = saturate(m1 * 0.65 + m2 * 0.6 - 0.12);
                float3 lava = lerp(Lin(float3(0.22, 0.03, 0.03)), Lin(float3(0.92, 0.27, 0.06)), smoothstep(0.22, 0.62, lv));
                lava = lerp(lava, Lin(float3(1.0, 0.8, 0.32)), smoothstep(0.6, 0.86, lv));
                // rafts of slag drifting on the melt
                float slag = smoothstep(0.56, 0.72, Fbm(p * 6.0 + float3(_T * 0.02, 0, -_T * 0.015)));
                lava = lerp(lava, Lin(float3(0.12, 0.06, 0.07)), slag * 0.75);
                lava *= 1.6;

                // the crust: grows over the melt as heat falls, the cracks (ridged noise near 0) last to close
                float crack = abs(Fbm(p * 9.0 + 3.1) * 2.0 - 1.0);
                float grain = VN(p * 40.0);
                float v = 0.12 + 0.76 * saturate(crack * 1.6 + grain * 0.15);
                float cover = smoothstep(heat - 0.1, heat + 0.1, v);

                // light
                float3 n = normalize(i.wn);
                float3 L = normalize(_Sun.xyz);
                float3 V = normalize(_CamPos.xyz - i.wp);
                float ndl = dot(n, L);
                float lit = saturate(ndl * 0.85 + 0.2);
                // the crust: plates of cooled rock, crazed with cracks, charred dark along the seams
                float craze = lerp(smoothstep(0.0, 0.25, crack), 1.0, i.uv.x);        // (not under the sea)
                float3 albedo = i.color.rgb * (0.8 + 0.3 * grain * (1.0 - i.uv.x)) * lerp(0.62, 1.05, craze) * lerp(1.0, 0.35, i.uv.y);
                float3 surf = albedo * (0.06 + 1.05 * lit);
                float3 hv = normalize(V + L);
                surf += i.uv.x * pow(saturate(dot(n, hv)), 400.0) * 0.1 * saturate(ndl * 4.0);
                // the crust still warm: a dull red in its cracks while the world is young
                float ember = (1.0 - smoothstep(0.0, 0.12, crack)) * saturate(heat * 3.0) * _Lava;
                surf += lava * ember * 0.5;

                float3 col = lerp(lava, surf, cover);
                // the air at the limb, brighter toward the sun
                float rim = pow(1.0 - saturate(dot(n, V)), 3.0);
                col = lerp(col, _Atmos.rgb, rim * _Atmos.a * saturate(ndl + 0.6));
                return half4(col, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Halo"
            ZWrite Off ZTest Always Cull Off Blend Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 q : TEXCOORD0; };
            Varyings vert(Attributes i)
            {
                Varyings o;
                o.positionCS = TransformWorldToHClip(i.positionOS.xyz);
                o.q = i.positionOS.xy;
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                float r = length(i.q);
                const float limb = 1.033;                     // the planet's edge in this plane (seen from 4 radii)
                float g = r < limb ? 1.0 : exp(-(r - limb) * 11.0);
                float sun = saturate(dot(i.q / max(r, 1e-4), normalize(_Sun.xy)) * 0.6 + 0.55);
                float a = saturate(g * _Atmos.a * sun);
                return half4(_Atmos.rgb, a);
            }
            ENDHLSL
        }

        Pass
        {
            // Pass 2, the rivers: ribbons on the ground (EvoProtoplanet.RiverMesh), drawn over it so the coarse ground
            // never swallows them; the water runs down them from the springs as _RiverT goes 0..1 (uv.x: how far down).
            Name "River"
            ZWrite Off ZTest Always Cull Off Blend Off
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 wn : TEXCOORD0; float3 wp : TEXCOORD1; half4 color : COLOR; float2 uv : TEXCOORD2; };
            float _RiverT;
            Varyings vert(Attributes i)
            {
                Varyings o;
                o.wp = TransformObjectToWorld(i.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.wp);
                o.wn = TransformObjectToWorldNormal(i.normalOS);
                o.color = i.color; o.uv = i.uv;
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                clip(_RiverT - i.uv.x);
                float3 n = normalize(i.wn);
                float3 V = normalize(_CamPos.xyz - i.wp);
                float facing = dot(n, V);
                clip(facing - 0.08);                            // the far side (no depth test here)
                float3 L = normalize(_Sun.xyz);
                float ndl = dot(n, L);
                float lit = saturate(ndl * 0.85 + 0.2);
                float3 col = i.color.rgb * (0.12 + 1.1 * lit);
                // the front of the water, bright where it's just arrived
                col += Lin(float3(0.75, 0.95, 1.0)) * smoothstep(_RiverT - 0.05, _RiverT, i.uv.x) * 0.6 * lit;
                float rim = pow(1.0 - saturate(facing), 3.0);
                col = lerp(col, _Atmos.rgb, rim * _Atmos.a * saturate(ndl + 0.6));
                return half4(col, 1);
            }
            ENDHLSL
        }
    }
}
