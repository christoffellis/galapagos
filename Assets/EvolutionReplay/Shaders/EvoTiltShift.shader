// Tilt-shift: a sharp horizontal band (around what the camera looks at) with blur growing above and below,
// plus a touch of extra saturation, for the "miniature diorama" look. Used by EvoTiltShift.cs.
Shader "Hidden/Evolution/TiltShift"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

        float _Focus;       // screen y (0 bottom .. 1 top) of the sharp band's centre
        float _Band;        // half-height of the sharp band
        float _Falloff;     // how far beyond the band the blur takes to reach full strength
        float _MaxBlur;     // full blur radius, as a fraction of screen height
        float _Saturation;
        TEXTURE2D_X(_EvoTiltBlur);   // the half-resolution blur (EvoTiltShift: pass 1 writes it, pass 2 reads it)

        float TiltRadius(float2 uv)
        {
            float d = abs(uv.y - _Focus);
            float amt = saturate((d - _Band) / max(_Falloff, 1e-4));
            amt *= amt;
            return amt * _MaxBlur;
        }

        // golden-angle spiral disc; brighter samples weigh a little more (soft bokeh highlights)
        half3 TiltBlur(float2 uv, float radius)
        {
            half3 col = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, 0).rgb;
            if (radius <= 0.0004) return col;
            float2 aspect = float2(_ScreenParams.y / _ScreenParams.x, 1.0);
            half3 acc = col; float wsum = 1.0;
            [unroll] for (int k = 1; k < 40; k++)
            {
                float rr = sqrt(k / 39.0) * radius;
                float a = k * 2.39996;
                float2 o = float2(cos(a), sin(a)) * rr * aspect;
                half3 c = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv + o, 0).rgb;
                float w = 1.0 + saturate(dot(c, half3(0.33, 0.33, 0.33)) - 0.6) * 2.0;
                acc += c * w; wsum += w;
            }
            return acc / wsum;
        }

        half3 TiltSaturate(half3 col)
        {
            half l = dot(col, half3(0.2126, 0.7152, 0.0722));
            return max(0, lerp(l.xxx, col, _Saturation));
        }
        ENDHLSL

        // 0: the whole effect at full resolution (the original; kept as the fallback)
        Pass
        {
            Name "TiltShift"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                return half4(TiltSaturate(TiltBlur(uv, TiltRadius(uv))), 1);
            }
            ENDHLSL
        }

        // 1: the blur alone, on a half-resolution copy (a quarter of the pixels; the radius is in screen units, so it
        // is the same blur)
        Pass
        {
            Name "TiltBlurHalf"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                return half4(TiltBlur(uv, TiltRadius(uv)), 1);
            }
            ENDHLSL
        }

        // 2: full resolution: sharp inside the band, the half-res blur outside, blended over the first few pixels of
        // radius (where the half-res copy is softer than the blur it stands for)
        Pass
        {
            Name "TiltComposite"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                half3 col = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, 0).rgb;
                float rpx = TiltRadius(uv) * _ScreenParams.y;
                if (rpx > 0.43)
                {
                    half3 b = SAMPLE_TEXTURE2D_X_LOD(_EvoTiltBlur, sampler_LinearClamp, uv, 0).rgb;
                    col = lerp(col, b, saturate((rpx - 0.43) / 2.5));
                }
                return half4(TiltSaturate(col), 1);
            }
            ENDHLSL
        }
    }
}
