Shader "NightShiftJanitor/GuidanceSilhouetteMask"
{
 SubShader
 {
  Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+10" }
  Pass
  {
   Tags { "LightMode"="NSJGuidanceMask" }
   Cull Off ZWrite Off ZTest Always Blend Off
   HLSLPROGRAM
   #pragma vertex Vert
   #pragma fragment Frag
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   struct Attributes { float4 positionOS:POSITION; UNITY_VERTEX_INPUT_INSTANCE_ID };
   struct Varyings { float4 positionCS:SV_POSITION; UNITY_VERTEX_OUTPUT_STEREO };
   Varyings Vert(Attributes input)
   {
    Varyings output;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
    output.positionCS=TransformObjectToHClip(input.positionOS.xyz); return output;
   }
   half4 Frag(Varyings input):SV_Target { return 1; }
   ENDHLSL
  }
 }
}
