Shader "Hidden/NightShiftJanitor/StressVision"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

        float _StressVisionBlurStrength;
        float _StressVisionBlurRadiusPixels;
        float _StressVisionDistortionStrength;
        float _StressVisionDistortionAmplitude;
        float _StressVisionDistortionTime;
        float _StressVisionDistortionSpeed;

        half4 SampleStressVision(float2 uv)
        {
            return SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, _BlitMipLevel);
        }
        ENDHLSL

        Pass
        {
            Name "StressVision"
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float2 uv = input.texcoord;
                float time = _StressVisionDistortionTime * _StressVisionDistortionSpeed;
                float waveX = sin(uv.y * 17.0 + time) + 0.45 * sin(uv.y * 31.0 - time * 1.37 + uv.x * 2.0);
                float waveY = sin(uv.x * 13.0 - time * 0.83) + 0.35 * sin(uv.x * 23.0 + time * 1.19 + uv.y);
                float2 warp = float2(waveX, waveY) * (0.5 * _StressVisionDistortionStrength * _StressVisionDistortionAmplitude);
                uv = saturate(uv + warp);

                half4 center = SampleStressVision(uv);
                float radiusPixels = _StressVisionBlurRadiusPixels * (_BlitTexture_TexelSize.w / 1080.0);
                float2 radius = _BlitTexture_TexelSize.xy * radiusPixels;
                half4 axis = SampleStressVision(uv + float2(radius.x, 0.0))
                    + SampleStressVision(uv - float2(radius.x, 0.0))
                    + SampleStressVision(uv + float2(0.0, radius.y))
                    + SampleStressVision(uv - float2(0.0, radius.y));
                half4 corners = SampleStressVision(uv + radius)
                    + SampleStressVision(uv + float2(-radius.x, radius.y))
                    + SampleStressVision(uv + float2(radius.x, -radius.y))
                    + SampleStressVision(uv - radius);
                half4 blurred = (center * 4.0h + axis * 2.0h + corners) / 16.0h;
                return lerp(center, blurred, saturate(_StressVisionBlurStrength));
            }
            ENDHLSL
        }
    }
}
