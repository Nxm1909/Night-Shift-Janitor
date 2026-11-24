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

            float Hash(float2 cell)
            {
                float3 p = frac(float3(cell.xyx) * float3(.1031, .11369, .13787));
                p += dot(p, p.yzx + 19.19);
                return frac((p.x + p.y) * p.z);
            }

            float Noise(float2 uv)
            {
                float2 cell = floor(uv);
                float2 local = frac(uv);
                local = local * local * (3.0 - 2.0 * local);
                return lerp(lerp(Hash(cell), Hash(cell + float2(1, 0)), local.x),
                            lerp(Hash(cell + float2(0, 1)), Hash(cell + 1.0), local.x), local.y);
            }

            float CloudCover(float3 direction)
            {
                // A distant horizontal cloud layer stretches naturally toward the horizon.
                float2 uv = direction.xz * float2(3.5, 5.5) / (0.22 + max(direction.y, 0.0));
                float banks = Noise(uv) * .58 + Noise(uv * 2.13 + 4) * .27
                            + Noise(uv * 4.41 - 7) * .11 + Noise(uv * 9.03) * .04;
                return smoothstep(.48, .72, banks) * smoothstep(.015, .12, direction.y);
            }

            float StarField(float2 uv)
            {
                float2 grid = uv * float2(780.0, 390.0);
                float2 cell = floor(grid);
                float seed = Hash(cell);
                float2 center = .23 + .54 * float2(Hash(cell + 31.0), Hash(cell - 17.0));
                float distanceToStar = length(frac(grid) - center);
                float aa = clamp(length(fwidth(grid)) * .4, .025, .26);
                return step(.979, seed) * (1.0 - smoothstep(.03, .07 + aa, distanceToStar))
                       * lerp(.48, 1.15, Hash(cell + 19.0));
            }

            half4 frag (v2f i) : SV_Target
            {
                float3 direction = normalize(i.worldDir);
                float elevation = max(direction.y, 0.0);
                float t = pow(smoothstep(-.025, .60, direction.y), _Exponent);
                half3 sky = lerp(_HorizonColor.rgb, _TopColor.rgb, t);
                float night = saturate(_NightBlend);
                float2 uv = float2(0.5 - atan2(direction.z, direction.x) / UNITY_TWO_PI,
                                   1.0 - acos(clamp(direction.y, -1.0, 1.0)) / UNITY_PI);
                half3 panorama = tex2D(_NightPanorama, uv).rgb * _NightExposure;
                panorama /= 1.0 + 3.0 * max(panorama.r, max(panorama.g, panorama.b));
                sky += panorama * (.32 * night * smoothstep(-.08, .02, direction.y));

                const float3 sunDir = float3(-.257, .180, .949);
                const float3 moonDir = float3(.353, .283, .892);
                float sunDistance = length(direction - sunDir);
                float moonDistance = length(direction - moonDir);
                float sun = 1.0 - smoothstep(.023, .027, sunDistance);
                float moon = 1.0 - smoothstep(.016, .019, moonDistance);
                float stars = StarField(uv) * smoothstep(.05, .23, elevation);
                half3 daylight = half3(1.0, .58, .29) * (.20 * exp(-9.0 * sunDistance) + 1.9 * sun);
                half3 moonlight = half3(.59, .75, 1.0) * (.15 * exp(-18.0 * moonDistance) + 1.4 * moon + stars);
                sky += lerp(daylight, moonlight, night);

                float clouds = CloudCover(direction);
                half3 eveningCloud = lerp(half3(.77, .50, .38), half3(.58, .65, .75), t);
                half3 nightCloud = lerp(half3(.042, .063, .103), half3(.085, .113, .174), t);
                return half4(lerp(sky, lerp(eveningCloud, nightCloud, night), clouds * .86), 1);
            }
            ENDCG
        }
    }
    Fallback Off
}
