Shader "NightShiftJanitor/GuidanceOutline"
{
 Properties { _Color("Glow", Color) = (0.25,1,0.8,1) _Width("Width",Float)=0.018 }
 SubShader
 {
  Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+10" }
  Pass
  {
   Cull Front ZWrite Off ZTest LEqual Blend SrcAlpha One
   HLSLPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   float4 _Color; float _Width;
   struct Attributes { float4 positionOS:POSITION; float3 normalOS:NORMAL; };
   struct Varyings { float4 positionCS:SV_POSITION; };
   Varyings vert(Attributes v) {
    Varyings o;
    float3 p=TransformObjectToWorld(v.positionOS.xyz);
    p+=TransformObjectToWorldNormal(v.normalOS)*_Width;
    o.positionCS=TransformWorldToHClip(p); return o;
   }
   half4 frag(Varyings i):SV_Target { return half4(_Color.rgb*2,_Color.a); }
   ENDHLSL
  }
 }
}
