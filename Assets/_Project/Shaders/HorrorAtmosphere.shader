Shader "Hidden/NightShiftJanitor/HorrorAtmosphere"
{
    Properties
    {
        _FogColor ("Fog Color", Color) = (0.07, 0.1, 0.14, 1)
        _FogDensity ("Fog Density", Float) = 0.02
        _FogStart ("Clear Near Distance", Float) = 4
        _FogMaxOpacity ("Maximum Fog Opacity", Range(0, 1)) = 0.75
        _StyleStrength ("Style Strength", Range(0, 1)) = 1
        _VirtualHeight ("Virtual Resolution Height (0 = Native)", Float) = 360
        _Softness ("Near Softness", Range(0, 1)) = 0
        _FarBlurStart ("Far Blur Start (m)", Float) = 6
        _FarBlurEnd ("Far Blur Full Distance (m)", Float) = 28
        _FarBlurRadius ("Far Blur Radius (virtual pixels)", Float) = 3
        _FarBlurStrength ("Far Blur Strength", Range(0, 1)) = 1
        _ShadowBands ("Dark Tone Bands", Float) = 8
        _ShadowThreshold ("Dark Tone Range (linear)", Float) = 0.35
        _ShadowStylization ("Dark Tone Stylization", Range(0, 1)) = 0.45
        _Grain ("Grain", Range(0, 0.1)) = 0.0015
        _Dither ("Dither", Range(0, 0.02)) = 0.0005
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _FogColor;
            float _FogDensity, _FogStart, _FogMaxOpacity;
            float _StyleStrength, _VirtualHeight, _Softness, _Grain, _Dither;
            float _FarBlurStart, _FarBlurEnd, _FarBlurRadius, _FarBlurStrength;
            float _ShadowBands, _ShadowThreshold, _ShadowStylization;
        CBUFFER_END
        // These are existing gameplay globals, not material properties.
        float _SleepyBlurStrength, _StressVisionBlurStrength;

        half4 SampleSource(float2 uv)
        {
            return SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv, _BlitMipLevel);
        }

        half4 FogFragment(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            half4 source = SampleSource(input.texcoord);
            float depth = SampleSceneDepth(input.texcoord);
            #if UNITY_REVERSED_Z
                if (depth <= 0.00001) return source; // Preserve the sky.
            #else
                if (depth >= 0.99999) return source;
                depth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, depth);
            #endif
            float3 world = ComputeWorldSpacePosition(input.texcoord, depth, UNITY_MATRIX_I_VP);
            float distanceToSurface = max(0.0, distance(world, GetCameraPositionWS()) - _FogStart);
            float opticalDepth = distanceToSurface * max(0.0, _FogDensity);
            float fog = min(1.0 - exp(-opticalDepth * opticalDepth), saturate(_FogMaxOpacity));
            return half4(lerp(source.rgb, _FogColor.rgb, fog), source.a);
        }

        float Noise(float2 pixel, float frame)
        {
            return frac(sin(dot(pixel, float2(12.9898, 78.233)) + frame * 37.719) * 43758.5453);
        }

        bool IsSkyDepth(float depth)
        {
            #if UNITY_REVERSED_Z
                return depth <= 0.00001;
            #else
                return depth >= 0.99999;
            #endif
        }

        float EyeDepth(float2 uv)
        {
            float raw = SampleSceneDepth(uv);
            if (IsSkyDepth(raw)) return _ProjectionParams.z;
            if (unity_OrthoParams.w > 0.5)
            {
                #if UNITY_REVERSED_Z
                    raw = 1.0 - raw;
                #endif
                return lerp(_ProjectionParams.y, _ProjectionParams.z, raw);
            }
            return LinearEyeDepth(raw, _ZBufferParams);
        }

        half3 DepthAwareTap(float2 uv, float centerDepth, half3 center)
        {
            // Reject samples on another surface to limit halos across foreground silhouettes.
            float sampleDepth = EyeDepth(uv);
            float tolerance = max(0.75, centerDepth * 0.04);
            float weight = 1.0 - smoothstep(tolerance, tolerance * 2.0, abs(sampleDepth - centerDepth));
            half3 sampleColor = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_PointClamp, uv, _BlitMipLevel).rgb;
            return lerp(center, sampleColor, weight);
        }

        half4 StyleFragment(Varyings input) : SV_Target
        {
            UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
            half4 original = SampleSource(input.texcoord);
            if (_StyleStrength <= 0.0) return original;
            float2 sourceSize = max(_BlitTexture_TexelSize.zw, 1.0);
            float height = _VirtualHeight > 0.0 ? min(_VirtualHeight, sourceSize.y) : sourceSize.y;
            float2 grid = float2(height * sourceSize.x / sourceSize.y, height);
            float2 uv = (floor(input.texcoord * grid) + 0.5) / grid;
            float2 texel = 1.0 / grid;
            half4 center = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_PointClamp, uv, _BlitMipLevel);
            float depth = EyeDepth(uv);
            float farAmount = IsSkyDepth(SampleSceneDepth(uv)) ? 0.0
                : smoothstep(_FarBlurStart, max(_FarBlurStart + 0.01, _FarBlurEnd), depth);
            float gameplayBlur = saturate(max(_SleepyBlurStrength, _StressVisionBlurStrength));
            float softness = saturate(max(_Softness, farAmount * _FarBlurStrength)) * (1.0 - gameplayBlur);
            half3 color = center.rgb;
            if (softness > 0.001)
            {
                float2 radius = texel * max(1.0, farAmount * _FarBlurRadius);
                half3 neighbors = DepthAwareTap(uv + float2(radius.x, 0), depth, center.rgb)
                    + DepthAwareTap(uv - float2(radius.x, 0), depth, center.rgb)
                    + DepthAwareTap(uv + float2(0, radius.y), depth, center.rgb)
                    + DepthAwareTap(uv - float2(0, radius.y), depth, center.rgb)
                    + DepthAwareTap(uv + radius, depth, center.rgb)
                    + DepthAwareTap(uv - radius, depth, center.rgb)
                    + DepthAwareTap(uv + float2(radius.x, -radius.y), depth, center.rgb)
                    + DepthAwareTap(uv + float2(-radius.x, radius.y), depth, center.rgb);
                color = lerp(center.rgb, (center.rgb * 4.0 + neighbors) / 12.0, softness);
            }
            // Tonal shaping, not a replacement for per-material toon lighting. Preserve hue and HDR highlights.
            float luminance = dot(color, float3(0.2126, 0.7152, 0.0722));
            float limit = max(0.001, _ShadowThreshold);
            float bands = max(2.0, _ShadowBands);
            float quantized = floor(saturate(luminance / limit) * bands + 0.5) * limit / bands;
            float darkMask = 1.0 - smoothstep(limit * 0.7, limit, luminance);
            color *= lerp(1.0, quantized / max(0.0001, luminance), saturate(_ShadowStylization) * darkMask);
            float2 pixel = floor(input.texcoord * sourceSize);
            float grain = (Noise(pixel, floor(_Time.y * 12.0)) - 0.5) * _Grain;
            // Ordered 2x2 dither, centered around zero; no HDR clipping.
            float2 parity = fmod(pixel, 2.0);
            float dither = (parity.x * 2.0 + parity.y - 1.5) * _Dither;
            color = max(0.0, color + grain + dither);
            return half4(lerp(original.rgb, color, saturate(_StyleStrength)), original.a);
        }
        ENDHLSL

        Pass
        {
            Name "DistanceFog"
            ZWrite Off ZTest Always Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment FogFragment
            ENDHLSL
        }
        Pass
        {
            Name "LowResolutionHorror"
            ZWrite Off ZTest Always Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment StyleFragment
            ENDHLSL
        }
    }
}
