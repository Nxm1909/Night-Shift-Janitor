Shader "NightShiftJanitor/GuidanceOutlineComposite"
{
 Properties { _Color("Outline color",Color)=(.25,1,.8,.9) _WidthPixels("Width in pixels",Float)=2 _GlowPixels("Soft glow radius",Float)=5 _FillAlpha("Fill inside the shape",Float)=0 }
 SubShader
 {
  Tags { "RenderPipeline"="UniversalPipeline" }
  Pass
  {
   ZWrite Off ZTest Always Cull Off Blend SrcAlpha OneMinusSrcAlpha
   HLSLPROGRAM
   #pragma vertex Vert
   #pragma fragment Frag
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
   float4 _Color; float _WidthPixels; float _GlowPixels; float _FillAlpha;
   float4 _GuidanceMaskTexelSize;
   float Mask(float2 uv) { return SAMPLE_TEXTURE2D_X(_BlitTexture,sampler_PointClamp,uv).r; }
   float Expand(float2 uv,float radius)
   {
    float result=0;
    [unroll] for(int i=0;i<8;i++)
    {
     float angle=i*0.785398163;
     // Use this mask's dimensions, never state left by another blit during a load/resize.
     result=max(result,Mask(saturate(uv+float2(cos(angle),sin(angle))*_GuidanceMaskTexelSize.xy*clamp(radius,0,8))));
    }
    return result;
   }
   half4 Frag(Varyings input):SV_Target
   {
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
    float2 uv=input.texcoord;
    float inside=Mask(uv);
    float outside=1-inside;
    float edge=Expand(uv,_WidthPixels)*outside;
    float glow=(Expand(uv,lerp(_WidthPixels,_GlowPixels,.33))*.15+
                Expand(uv,lerp(_WidthPixels,_GlowPixels,.66))*.10+
                Expand(uv,_GlowPixels)*.05)*outside;
    // _FillAlpha tints the shape itself (an item lost in the dark), 0 keeps the guidance look.
    return half4(_Color.rgb,max(max(edge,glow)*_Color.a,inside*_FillAlpha));
   }
   ENDHLSL
  }
 }
}
