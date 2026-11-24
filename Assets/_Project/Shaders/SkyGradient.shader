// Skybox gradient don gian: lerp giua mau dinh troi va mau duong chan troi
// theo huong nhin (world direction Y). Dung cho Built-in Render Pipeline.
Shader "TimeShift/SkyGradient"
{
    Properties
    {
        _TopColor ("Top Color", Color) = (0.29, 0.56, 0.85, 1)
        _HorizonColor ("Horizon Color", Color) = (0.74, 0.89, 0.97, 1)
        _Exponent ("Blend Exponent", Range(0.1, 5)) = 1.0
        [NoScaleOffset] _NightPanorama ("Night Panorama", 2D) = "black" {}
        _NightExposure ("Night Exposure", Range(0, 1)) = 0.09
        _NightBlend ("Night Panorama Blend", Range(0, 1)) = 0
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
            sampler2D _NightPanorama;
            half _NightExposure;
            half _NightBlend;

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

            half4 frag (v2f i) : SV_Target
            {
                float3 direction = normalize(i.worldDir);
                float t = pow(saturate(direction.y * 0.5 + 0.5), _Exponent);
                half3 gradient = lerp(_HorizonColor.rgb, _TopColor.rgb, t);
                if (_NightBlend <= 0) return half4(gradient, 1);

                float2 uv = float2(0.5 - atan2(direction.z, direction.x) / UNITY_TWO_PI,
                                   1.0 - acos(clamp(direction.y, -1.0, 1.0)) / UNITY_PI);
                half3 night = tex2D(_NightPanorama, uv).rgb * _NightExposure;
                night /= 1.0 + 3.0 * max(night.r, max(night.g, night.b));
                half skyWeight = smoothstep(-0.08, 0.02, direction.y);
                return half4(lerp(gradient, night, _NightBlend * skyWeight), 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
