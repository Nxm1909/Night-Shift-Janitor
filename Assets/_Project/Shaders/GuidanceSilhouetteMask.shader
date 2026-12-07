Shader "NightShiftJanitor/GuidanceSilhouetteMask"
{
 Properties
 {
  [HideInInspector] _GuidanceFrontSlice("Front slice", Vector) = (0,0,0,0)
  [HideInInspector] _GuidanceFlatAxis("Flat axis", Vector) = (0,0,0,0)
  [HideInInspector] _GuidanceBoundsCenter("Mesh bounds center", Vector) = (0,0,0,0)
  [HideInInspector] _GuidanceFrontOnly("View-facing surface only", Float) = 0
 }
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
   CBUFFER_START(UnityPerMaterial)
   float4 _GuidanceFrontSlice;
   float4 _GuidanceFlatAxis;
   float4 _GuidanceBoundsCenter;
   float _GuidanceFrontOnly;
   CBUFFER_END
   struct Attributes { float4 positionOS:POSITION; float3 normalOS:NORMAL; UNITY_VERTEX_INPUT_INSTANCE_ID };
   struct Varyings
   {
    float4 positionCS:SV_POSITION;
    float3 positionWS:TEXCOORD0;
    float3 normalOS:TEXCOORD1;
    float3 frontOS:TEXCOORD2;
    UNITY_VERTEX_OUTPUT_STEREO
   };
   Varyings Vert(Attributes input)
   {
    Varyings output;
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
    output.positionWS=TransformObjectToWorld(input.positionOS.xyz);
    output.positionCS=TransformWorldToHClip(output.positionWS);
    output.normalOS=input.normalOS;
    float3 viewOS=TransformWorldToObject(GetCameraPositionWS())-_GuidanceBoundsCenter.xyz;
    float3 axis=_GuidanceFlatAxis.xyz;
    if (dot(axis, axis) < 0.5)
    {
     float3 alignment=abs(viewOS);
     axis=alignment.x>=max(alignment.y,alignment.z) ? float3(1,0,0) :
         alignment.y>=alignment.z ? float3(0,1,0) : float3(0,0,1);
    }
    output.frontOS=axis*(dot(axis,viewOS)<0 ? -1 : 1);
    return output;
   }
   half4 Frag(Varyings input):SV_Target
   {
    if (_GuidanceFrontOnly < 0.5) return 1;
    if (dot(_GuidanceFrontSlice.xyz, _GuidanceFrontSlice.xyz) > 0.5)
    {
     clip(dot(input.positionWS, _GuidanceFrontSlice.xyz) - _GuidanceFrontSlice.w);
     clip(dot(TransformObjectToWorldNormal(input.normalOS), _GuidanceFrontSlice.xyz) - 0.65);
    }
    else
     clip(dot(normalize(input.normalOS), input.frontOS) - 0.65);
    return 1;
   }
   ENDHLSL
  }
 }
}
