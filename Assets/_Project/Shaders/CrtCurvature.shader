Shader "Hidden/NightShiftJanitor/CRT Curvature"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Always
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "CrtGeometry.hlsl"

            float4 _JanitorCrtCursor;

            float CursorEdge(float2 samplePoint, float2 start, float2 end)
            {
                float2 edgeVector = normalize(end - start);
                float2 direction = samplePoint - start;
                return edgeVector.x * direction.y - edgeVector.y * direction.x;
            }

            float CursorDistance(float2 samplePoint)
            {
                const float2 tip = float2(0, 0);
                const float2 right = float2(27, 10);
                const float2 bottom = float2(9, 28);
                return min(CursorEdge(samplePoint, tip, right),
                           min(CursorEdge(samplePoint, right, bottom), CursorEdge(samplePoint, bottom, tip)));
            }

            half3 DrawCursor(half3 color, float2 pixel, float edge)
            {
                float2 cursor = _JanitorCrtCursor.xy;
                float2 samplePoint = pixel - cursor * _ScreenParams.xy;
                samplePoint.y = -samplePoint.y;
                if (any(abs(samplePoint) > 64.0)) return color;

                float softness = 0.65 + 5.1 * edge;
                float fringe = 7.5 * edge;
                const float outline = 2.0;
                float body = CursorDistance(samplePoint);
                float redDistance = CursorDistance(samplePoint - float2(fringe, 0));
                float greenDistance = CursorDistance(samplePoint + float2(fringe, 0));
                // White fill is inset by the outline width; the full shape is drawn black underneath.
                half red = smoothstep(-softness, softness, redDistance - outline);
                half green = smoothstep(-softness, softness, greenDistance - outline);
                half blue = smoothstep(-softness, softness, body - outline);
                half3 ink = half3(red, green, blue);
                half coverage = smoothstep(-softness, softness, max(body, max(redDistance, greenDistance)));
                half glow = smoothstep(-14.0, 0.0, body) * edge * .29;
                half bleed = smoothstep(-12.0, 0.0, CursorDistance(samplePoint + float2(11.0 * edge, 0))) * edge * .18;
                return color * (1.0 - coverage) + ink + half3(1, 1, 1) * glow + half3(.16, .8, .24) * bleed;
            }

            half4 Fragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = JanitorCrtUv(input.texcoord);
                float2 fromCenter = input.texcoord * 2.0 - 1.0;
                float strength = saturate(_JanitorCrtCurvature / .110);
                float edge = smoothstep(.35, 1.2, length(fromCenter)) * strength;
                float2 pixelSize = rcp(_ScreenParams.xy);
                float2 fringe = fromCenter * pixelSize * (1.8 * edge);
                float2 blur = pixelSize * (1.25 * edge);
                half3 center = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb;
                half red = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + fringe).r;
                half blue = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - fringe).b;
                half3 shifted = half3(red, center.g, blue);
                half3 softened = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv + blur).rgb
                               + SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv - blur).rgb;
                half3 color = lerp(shifted, softened * .5, .14 * edge);
                if (_JanitorCrtCursor.z > 0.5)
                {
                    // Smear only near the bowed corners: distance from the pointer to its nearest corner,
                    // in screen-height units, so mid-edge positions on wide screens stay sharp.
                    float2 cursorFromCenter = abs(_JanitorCrtCursor.xy * 2.0 - 1.0);
                    float2 toCorner = (1.0 - saturate(cursorFromCenter)) * float2(.5 * _ScreenParams.x / _ScreenParams.y, .5);
                    float cornerFalloff = 1.0 - smoothstep(.03, .30, length(toCorner));
                    float cursorEdge = cornerFalloff * cornerFalloff * sqrt(strength);
                    color = DrawCursor(color, input.positionCS.xy, cursorEdge);
                }
                return half4(color, 1);
            }
            ENDHLSL
        }
    }
}
