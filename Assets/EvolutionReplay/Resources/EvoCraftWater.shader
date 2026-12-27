// The craft table's water bowl (EvoCraftTable), in the creature stage's water look (EvoWaterStyle.hlsl, STYLE.md §10):
// you see into it. The bowl's wood shows through the shallow edge, tinted turquoise as it sinks and crossed by moving
// caustic lines, and fades into the lit deep teal toward the middle, where the bowl is deepest; noise ripples drifting
// two ways tilt the surface, so the sun's glint, the torch's warm one and the sky (the hut's bounce light, at a slant)
// move on it; a crisp, wobbling foam rim hugs the wood; and rings spread from where a twig dips in (_Rip: up to 4,
// local xz, start time, strength). The world's colours: shallow palette 41, deep palette 39, foam palette 8. Object
// space: the disc is radius 1 in xz at y 0. In Resources so builds always carry it (EvoCraftTable loads it by name).
Shader "Evolution/CraftWater"
{
    Properties
    {
        _Shallow ("Shallow colour (palette 41)", Color) = (0.055, 0.686, 0.608, 1)
        _Deep ("Deep colour (palette 39)", Color) = (0.043, 0.369, 0.396, 1)
        _Foam ("Foam colour (palette 8)", Color) = (0.86, 0.93, 0.92, 1)
        _Bed ("The bowl's wood under the water", Color) = (0.42, 0.27, 0.16, 1)
        _Absorb ("How fast the water closes over the wood", Float) = 5
        _Glint ("Torch glint (world pos)", Vector) = (0, 0, 0, 0)
        _GlintCol ("Torch glint colour", Color) = (1, 0.6, 0.25, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Shallow, _Deep, _Foam, _Bed, _GlintCol;
                float4 _Glint;
                float _Absorb;
            CBUFFER_END
            float4 _Rip[4];
            float _RipNow;
            half4 _EvoSkyAmbient;

            struct A { float4 positionOS : POSITION; };
            struct V { float4 positionCS : SV_POSITION; float3 posOS : TEXCOORD0; float3 posWS : TEXCOORD1; };

            V vert(A v)
            {
                V o;
                o.posOS = v.positionOS.xyz;
                o.posWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.posWS);
                return o;
            }

            float Hash(float2 p)
            {
                float3 p3 = frac(p.xyx * 0.1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }
            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x), lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
            }
            // 1 where v < edge, with a one-pixel soft edge (the world water's crisp cartoon shapes)
            float Crisp(float v, float edge) { float w = max(fwidth(v), 1e-4); return saturate((edge - v) / w + 0.5); }

            // the ripples' height (two layers of noise drifting different ways, as EvoRippleH), in disc units
            float RippleH(float2 p, float t)
            {
                return Noise(p * 3.2 + float2(t * 0.55, t * 0.2)) * 0.6 + Noise(p * 7.5 - float2(t * 0.3, t * 0.7) + 7.0) * 0.4;
            }

            // the surface's slope (dh/dx, dh/dz) in disc units; crest: how high the rings stand here (for their light edge)
            float2 Slope(float2 p, out float crest)
            {
                float t = _RipNow;
                const float e = 0.04;
                float h0 = RippleH(p, t);
                float2 g = float2(RippleH(p + float2(e, 0), t) - h0, RippleH(p + float2(0, e), t) - h0) / e * 0.05;
                crest = 0;
                [unroll] for (int i = 0; i < 4; i++)
                {
                    float age = t - _Rip[i].z;
                    if (age < 0 || age > 3.0 || _Rip[i].w <= 0) continue;
                    float2 d = p - _Rip[i].xy;
                    float r = length(d) + 1e-4;
                    float x = r - age * 0.75;                      // the front: disc radii a second
                    float env = exp(-x * x * 28.0) * exp(-age * 1.1) * _Rip[i].w;
                    g += d / r * (cos(x * 34.0) * env * 2.2);      // a few tight crests round the front
                    crest += sin(x * 34.0) * env;
                }
                return g;
            }

            // light rippling across the bowl's wood under the water (EvoCaustic: thin lines where drifting noise crosses its middle)
            float Caustic(float2 p, float t)
            {
                float a = 1 - abs(Noise(p * 5.5 + float2(t * 0.4, t * 0.25)) * 2 - 1);
                float b = 1 - abs(Noise(p * 7.0 - float2(t * 0.3, -t * 0.35) + 5.0) * 2 - 1);
                return pow(saturate(a), 9) + pow(saturate(b), 9);
            }

            half4 frag(V i) : SV_Target
            {
                float2 p = i.posOS.xz;
                float r = length(p);
                float t = _RipNow;
                float crest;
                float2 s = Slope(p, crest);
                float3 up = normalize(TransformObjectToWorldDir(float3(0, 1, 0), false));
                float3 n = normalize(TransformObjectToWorldDir(normalize(float3(-s.x, 1.0, -s.y)), false));
                float3 v = normalize(_WorldSpaceCameraPos - i.posWS);
                Light L = GetMainLight(TransformWorldToShadowCoord(i.posWS));
                half sh = L.shadowAttenuation;
                float fres = 0.04 + 0.96 * pow(1.0 - saturate(dot(n, v)), 5.0);

                // the water's own colour, lit as the world's is (EvoWaterShade): the sun, the hut's bounce light, the sky at a slant
                half3 body = lerp(_Shallow.rgb, _Deep.rgb, 0.65);
                half direct = saturate(dot(n, L.direction)) * 0.6 * lerp(0.45, 1.0, sh);
                half3 lit = body * (L.color * direct + _EvoSkyAmbient.rgb) + _EvoSkyAmbient.rgb * fres * 1.2;

                // seen into (EvoWaterSeen): the bowl's dish, shallow at the rim and deepest in the middle (in disc units), seen
                // a little bent by the ripples; the wood tinted toward the shallow colour as it sinks, caustics where the sun reaches
                float depth = 0.05 + 0.55 * (1 - r * r);
                float2 bp = p + s * depth * 0.35;
                half3 bed = _Bed.rgb * (L.color * (0.35 + 0.45 * sh) * saturate(dot(up, L.direction) + 0.3) + _EvoSkyAmbient.rgb);
                bed *= 0.75 + 0.25 * Noise(bp * 9.0);                                    // the wood's grain and stain
                half3 tint = lerp(half3(1, 1, 1), _Shallow.rgb * 1.35, saturate(depth * 2.2) * 0.8);
                half a = (1 - exp(-depth * _Absorb)) * 0.85;
                float caus = Caustic(bp, t) * (1 - a) * sh * saturate(dot(up, L.direction) * 2);
                bed = bed * tint + L.color * _Shallow.rgb * caus * 0.7;
                half3 col = lerp(bed, lit, saturate(max(a, fres * 0.55)));

                // glints: the sun (the world water's tightness) and the torch's warm one
                float3 hS = normalize(L.direction + v);
                col += L.color * pow(saturate(dot(n, hS)), 110.0) * 1.3 * sh;
                float3 toG = normalize(_Glint.xyz - i.posWS);
                float3 hG = normalize(toG + v);
                col += _GlintCol.rgb * pow(saturate(dot(n, hG)), 90.0) * 1.6 * _Glint.w;
                col += _Foam.rgb * saturate(crest) * 0.08;                               // ring crests catch the light

                // the foam rim where the water meets the wood: a crisp band, wobbling (EvoContactFoam), lit as the land is
                float wob = Noise(p * 6.0 + float2(t * 0.5, t * 0.35)) * 0.6 + Noise(p * 14.0 - float2(0, t * 0.8)) * 0.4;
                float edge = 1 - r;
                half3 foamCol = _Foam.rgb * (L.color * (0.5 + 0.5 * saturate(dot(up, L.direction))) * lerp(0.45, 1.0, sh) + _EvoSkyAmbient.rgb * 1.25);
                col = lerp(col, foamCol * 0.8, Crisp(edge, 0.022 * (0.5 + 1.0 * wob)) * 0.85);
                return half4(col, 1);
            }
            ENDHLSL
        }
    }
}
