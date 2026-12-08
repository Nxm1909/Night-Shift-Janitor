Shader "Hidden/NightShiftJanitor/DarknessFog"
{
    // Indoor darkness: unlit distance sinks into near-black in a few dithered bands (PSX-style layered fog).
    // It never changes the lighting: surfaces a lamp or the flashlight lights stay visible at any distance.
    Properties
    {
        _FogColor ("Darkness Color", Color) = (0.004, 0.005, 0.008, 1)
        _FogStart ("Clear Near Distance", Float) = 2.5
        _FogEnd ("Full Darkness Distance", Float) = 22
        _FogCurve ("Falloff Curve", Float) = 1.3
        _FogStrength ("Strength", Range(0, 1)) = 1
        _FogBands ("Bands", Float) = 4
        _DitherHeight ("Dither Grid Height", Float) = 360
        _LitLow ("Lit Protection From (luminance)", Float) = 0.12
        _LitHigh ("Lit Protection Full (luminance)", Float) = 0.45
        _LitKeep ("Lit Protection", Range(0, 1)) = 0.85
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "DarknessFog"
            ZWrite Off ZTest Always Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            #define MAX_FOG_ZONES 24
            CBUFFER_START(UnityPerMaterial)
                float4 _FogColor;
                float _FogStart, _FogEnd, _FogCurve, _FogStrength, _FogBands, _DitherHeight;
                float _LitLow, _LitHigh, _LitKeep;
                float4 _InteriorMin, _InteriorMax, _DarkDistances;
                float4 _OutdoorFog;   // x: on, y: clear distance, z: full distance, w: strength
                float _CameraDarkness, _BreakerCut;
                int _ZoneCount;
                float4 _ZoneCenters[MAX_FOG_ZONES];
                float4 _ZoneExtents[MAX_FOG_ZONES];
            CBUFFER_END

            // 4x4 Bayer matrix, values in [0, 1).
            static const float BayerMatrix[16] = { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 };
            float Bayer(float2 pixel)
            {
                uint2 p = (uint2)pixel & 3u;
                return (BayerMatrix[p.y * 4u + p.x] + 0.5) / 16.0;
            }

            half4 Fragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                half4 source = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, input.texcoord, _BlitMipLevel);
                float depth = SampleSceneDepth(input.texcoord);
                // A depth outside 0..1 (or NaN) is not a surface: leave the pixel alone. Some mobile drivers hand this
                // pass a corrupted depth copy, and fogging those pixels drew dark specks even over the sky.
                if (!(depth >= 0.0 && depth <= 1.0)) return source;
                #if UNITY_REVERSED_Z
                    if (depth <= 0.00001) return source;   // sky through a window keeps its own look
                #else
                    if (depth >= 0.99999) return source;
                    depth = lerp(UNITY_NEAR_CLIP_VALUE, 1.0, depth);
                #endif
                float3 world = ComputeWorldSpacePosition(input.texcoord, depth, UNITY_MATRIX_I_VP);
                bool outdoors = any(world < _InteriorMin.xyz) || any(world > _InteriorMax.xyz);
                if (outdoors && _OutdoorFog.x <= 0.0) return source;
                // Lamp zones: each one fades out over a wide soft edge (no box outlines), and where a lit zone and
                // a dark one overlap the lit one wins (a dark restroom's box must not darken the lit hallway).
                float coverage = 0.0;
                float darkZones = 0.0;
                float litZones = 0.0;
                for (int i = 0; i < (outdoors ? 0 : _ZoneCount); ++i)
                {
                    float3 offset = abs(world - _ZoneCenters[i].xyz) - _ZoneExtents[i].xyz;
                    float edge = max(max(offset.x, offset.z), offset.y * 0.35);
                    float weight = 1.0 - smoothstep(-1.4, 1.6, edge);
                    coverage = max(coverage, weight);
                    darkZones = max(darkZones, weight * _ZoneCenters[i].w);
                    // A lit zone's light spills well past its edge and fades out over ~5 m, so looking from a lit
                    // area into a dark one shows a gradual falloff instead of a frame at the zone border.
                    float spill = 1.0 - smoothstep(-1.4, 5.0, edge);
                    litZones = max(litZones, spill * spill * (3.0 - 2.0 * spill) * (1.0 - _ZoneCenters[i].w));
                }
                float darkCoverage = darkZones * (1.0 - litZones);
                float darkness = outdoors ? 0.0 : max(_BreakerCut, saturate(_CameraDarkness * (1.0 - coverage) + darkCoverage));
                // The campus at night: its own (longer) distances; lamp pools stay visible through the lit check.
                float start = outdoors ? _OutdoorFog.y : lerp(_FogStart, _DarkDistances.x, darkness);
                float end = outdoors ? _OutdoorFog.z : lerp(_FogEnd, _DarkDistances.y, darkness);
                float strength = outdoors ? _OutdoorFog.w : _FogStrength;
                float distanceToSurface = distance(world, GetCameraPositionWS());
                float fog = saturate((distanceToSurface - start) / max(0.01, end - start));
                fog = pow(fog, max(0.1, _FogCurve));

                // Layered: snap to a few bands, with an ordered dither on the low-resolution grid between them.
                float bands = max(1.0, _FogBands);
                float2 sourceSize = max(_BlitTexture_TexelSize.zw, 1.0);
                float height = _DitherHeight > 0.0 ? min(_DitherHeight, sourceSize.y) : sourceSize.y;
                float2 grid = float2(height * sourceSize.x / sourceSize.y, height);
                float2 cell = floor(input.texcoord * grid);
                // 0 bands = a smooth gradient (only a faint dither against 8-bit banding); 1..8 = the stepped PSX look.
                fog = _FogBands > 0.5 ? saturate(floor(fog * bands + Bayer(cell)) / bands)
                                      : saturate(fog + (Bayer(cell) - 0.5) / 48.0);

                // Light reaching a surface keeps it out of the darkness (the far lamp, the flashlight's spot).
                float luminance = dot(source.rgb, float3(0.2126, 0.7152, 0.0722));
                // In a dark zone only a real light (the flashlight's spot, a lamp that is on) keeps a surface visible:
                // the indoor ambient follows the player's own room, so a dark corridor seen from a lit room would
                // otherwise read as "lit" and stay clear.
                float litLow = lerp(_LitLow, max(_LitLow, 0.32), darkCoverage);
                float litHigh = lerp(_LitHigh, max(_LitHigh, 0.7), darkCoverage);
                float lit = smoothstep(litLow, max(litLow + 0.001, litHigh), luminance) * saturate(_LitKeep);
                fog *= lerp(saturate(strength), 1.0, darkness) * (1.0 - lit);
                fog = saturate(fog);
                if (!(fog >= 0.0)) return source;   // NaN guard (never darken a pixel by accident)
                return half4(lerp(source.rgb, _FogColor.rgb, fog), source.a);
            }
            ENDHLSL
        }
    }
}
