// Skybox gradient don gian: lerp giua mau dinh troi va mau duong chan troi
// theo huong nhin (world direction Y). Dung cho Built-in Render Pipeline.
Shader "TimeShift/SkyGradient"
{
    Properties
    {
        _TopColor ("Top Color", Color) = (0.29, 0.56, 0.85, 1)
        _HorizonColor ("Horizon Color", Color) = (0.74, 0.89, 0.97, 1)
        _Exponent ("Blend Exponent", Range(0.1, 5)) = 1.0
    }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off
        ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            fixed4 _TopColor;
            fixed4 _HorizonColor;
            float _Exponent;

            struct appdata
            {
                float4 vertex : POSITION;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldDir : TEXCOORD0;
            };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.worldDir = mul((float3x3)unity_ObjectToWorld, v.vertex.xyz);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float t = saturate(normalize(i.worldDir).y * 0.5 + 0.5);
                t = pow(t, _Exponent);
                return lerp(_HorizonColor, _TopColor, t);
            }
            ENDCG
        }
    }
    Fallback Off
}
