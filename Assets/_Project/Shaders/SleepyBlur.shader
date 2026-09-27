Shader "Hidden/NightShiftJanitor/SleepyBlur"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

        float _SleepyBlurStrength;
        float _SleepyBlurMaxRadiusPixels;

        half4 SampleBlur(float2 uv, float2 offset)
        {
            return SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv + offset, _BlitMipLevel);
        }
        ENDHLSL

        Pass
        {
            Name "SleepyBlur"
            ZWrite Off
            ZTest Always
            Cull Off

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float radiusPixels = _SleepyBlurMaxRadiusPixels
                    * (_BlitTexture_TexelSize.w / 1080.0) * saturate(_SleepyBlurStrength);
                float2 radius = _BlitTexture_TexelSize.xy * radiusPixels;
                half4 center = SampleBlur(input.texcoord, float2(0.0, 0.0));
                half4 axis = SampleBlur(input.texcoord, float2(radius.x, 0.0))
                    + SampleBlur(input.texcoord, float2(-radius.x, 0.0))
                    + SampleBlur(input.texcoord, float2(0.0, radius.y))
                    + SampleBlur(input.texcoord, float2(0.0, -radius.y));
                half4 corners = SampleBlur(input.texcoord, float2(radius.x, radius.y))
                    + SampleBlur(input.texcoord, float2(-radius.x, radius.y))
                    + SampleBlur(input.texcoord, float2(radius.x, -radius.y))
                    + SampleBlur(input.texcoord, float2(-radius.x, -radius.y));

                half4 blurred = (center * 4.0h + axis * 2.0h + corners) / 16.0h;
                return lerp(center, blurred, saturate(_SleepyBlurStrength));
            }
            ENDHLSL
        }
    }
}
