Shader "NightShiftJanitor/Water Stain Sprite"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _Color ("Tint", Color) = (1, 1, 1, 1)
        _RemoveNeutralBackground ("Remove scanned neutral background", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
        Cull Off
        ZWrite Off

        Pass
        {
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma vertex StainVertex
            #pragma fragment StainFragment
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _LIGHT_LAYERS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Attributes
            {
                COMMON_2D_INPUTS
                half4 color : COLOR;
            };

            struct Varyings
            {
                COMMON_2D_OUTPUTS
                half4 color : COLOR;
                float3 worldPosition : TEXCOORD4;
                half3 worldNormal : TEXCOORD5;
            };

            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/2DCommon.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                float _RemoveNeutralBackground;
            CBUFFER_END

            Varyings StainVertex(Attributes input)
            {
                SetUpSpriteInstanceProperties();
                input.positionOS = UnityFlipSprite(input.positionOS, unity_SpriteProps.xy);
                Varyings output = CommonUnlitVertex(input);
                output.color = input.color * _Color * unity_SpriteColor;
                output.worldPosition = TransformObjectToWorld(input.positionOS);
                output.worldNormal = TransformObjectToWorldNormal(float3(0,0,-1));
                return output;
            }

            half4 StainFragment(Varyings input) : SV_Target
            {
                half4 artwork = CommonUnlitFragment(input, half4(1, 1, 1, 1));
                // The scan and checkerboard backdrops are neutral, while their stains are colored.
                half darkest = min(artwork.r, min(artwork.g, artwork.b));
                half lightest = max(artwork.r, max(artwork.g, artwork.b));
                if (_RemoveNeutralBackground > 0.5)
                    artwork.a *= smoothstep(0.018h, 0.09h, lightest - darkest);
                artwork *= input.color;
                clip(artwork.a - 0.003h);
                InputData lighting = (InputData)0;
                lighting.positionWS = input.worldPosition;
                lighting.positionCS = input.positionCS;
                lighting.normalWS = normalize(input.worldNormal);
                lighting.viewDirectionWS = GetWorldSpaceNormalizeViewDir(input.worldPosition);
                lighting.shadowCoord = TransformWorldToShadowCoord(input.worldPosition);
                lighting.bakedGI = SampleSH(lighting.normalWS);
                lighting.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(input.positionCS);
                lighting.shadowMask = half4(1,1,1,1);
                SurfaceData surface = (SurfaceData)0;
                surface.albedo = artwork.rgb;
                surface.alpha = artwork.a;
                surface.occlusion = 1;
                surface.normalTS = half3(0,0,1);
                // Matte artwork retains its source color; no emission or white specular hotspot.
                return UniversalFragmentPBR(lighting, surface);
            }
            ENDHLSL
        }
    }
}
