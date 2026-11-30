// Tilt-shift: a sharp horizontal band (around what the camera looks at) with blur growing above and below,
// plus a touch of extra saturation, for the "miniature diorama" look. Used by EvoTiltShift.cs.
Shader "Hidden/Evolution/TiltShift"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        Pass
        {
            Name "TiltShift"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float _Focus;       // screen y (0 bottom .. 1 top) of the sharp band's centre
            float _Band;        // half-height of the sharp band
            float _Falloff;     // how far beyond the band the blur takes to reach full strength
            float _MaxBlur;     // full blur radius, as a fraction of screen height
            float _Saturation;

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                float d = abs(uv.y - _Focus);
                float amt = saturate((d - _Band) / max(_Falloff, 1e-4));
                amt *= amt;
                float radius = amt * _MaxBlur;
                half3 col = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, 0).rgb;
                if (radius > 0.0004)
                {
                    float2 aspect = float2(_ScreenParams.y / _ScreenParams.x, 1.0);
                    half3 acc = col; float wsum = 1.0;
                    // golden-angle spiral disc; brighter samples weigh a little more (soft bokeh highlights)
                    [unroll] for (int k = 1; k < 40; k++)
                    {
                        float rr = sqrt(k / 39.0) * radius;
                        float a = k * 2.39996;
                        float2 o = float2(cos(a), sin(a)) * rr * aspect;
                        half3 c = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv + o, 0).rgb;
                        float w = 1.0 + saturate(dot(c, half3(0.33, 0.33, 0.33)) - 0.6) * 2.0;
                        acc += c * w; wsum += w;
                    }
                    col = acc / wsum;
                }
                half l = dot(col, half3(0.2126, 0.7152, 0.0722));
                col = max(0, lerp(l.xxx, col, _Saturation));
                return half4(col, 1);
            }
            ENDHLSL
        }
    }
}
