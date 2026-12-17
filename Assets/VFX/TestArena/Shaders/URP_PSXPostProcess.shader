Shader "TestArena/URP PSX PostProcess"
{
    Properties
    {
        _Intensity("Effect Intensity", Range(0, 1)) = 0.88
        _ColorResolution("Color Depth Per Channel", Vector) = (32, 32, 32, 0)
        _DitherResolution("Dither Depth Per Channel", Vector) = (20, 20, 20, 0)
        _DitheringScale("Dithering Pattern Scale", Range(0.25, 2.0)) = 1.0
        _Pixelation("Pixelation Strength", Range(0, 1)) = 0.55
        _ScanlineStrength("Subtle Interlace Scanlines", Range(0, 0.35)) = 0.11
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" }
        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            Name "PSXPostProcessPass"

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float _Intensity;
            float4 _ColorResolution;
            float4 _DitherResolution;
            float _DitheringScale;
            float _Pixelation;
            float _ScanlineStrength;

            // Exact PS1 4x4 ordered Bayer dithering matrix from PSXShaderKit (PSX-PostProcess.shader)
            float GetPS1DitherOffset(int2 pixelPos)
            {
                static const int ps1Matrix[16] =
                {
                    -4,  0, -3,  1,
                     2, -2,  3, -1,
                    -3,  1, -4,  0,
                     3, -1,  2, -2
                };
                int x = pixelPos.x & 3;
                int y = pixelPos.y & 3;
                return (float)ps1Matrix[x + y * 4] * 0.125;
            }

            float3 ApplyPSXDither(float3 col, int2 pixelPos)
            {
                float ditherOffset = GetPS1DitherOffset(pixelPos);
                float3 colorStep = 1.0 / max(_ColorResolution.rgb, 1.0);
                float3 ditherStep = 1.0 / max(_DitherResolution.rgb, 1.0);

                // Quantize & apply PS1 4x4 Bayer dithering in perceptual sRGB space so linear URP lighting stays rich
                float3 srgb = saturate(LinearToSRGB(max(col, 0.0)));
                float3 quant = floor(srgb / colorStep + 0.5) * colorStep;
                float3 dithered = floor(quant / ditherStep + ditherOffset + 0.5) * ditherStep;
                return SRGBToLinear(saturate(dithered));
            }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;

                if (_Intensity <= 0.001)
                    return SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, uv);

                // Resolution-independent virtual PSX pixel grid (looks identical at 900p, 1080p, 1440p, and 4K!)
                // _Pixelation 0 -> 720p virtual dither grid (no pixelation), 0.55 -> 456p Tactical PSX, 1.0 -> 240p Classic PS1
                float aspect = _ScreenParams.x / max(_ScreenParams.y, 1.0);
                float targetH = lerp(720.0, 240.0, saturate(_Pixelation));
                float2 virtualGrid = float2(max(1.0, floor(targetH * aspect)), max(1.0, floor(targetH)));

                float2 sampleUV = uv;
                if (_Pixelation > 0.001)
                {
                    sampleUV = (floor(uv * virtualGrid) + 0.5) / virtualGrid;
                }

                half4 src = SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, sampleUV);

                // Lock the 4x4 PS1 Bayer dither matrix & CRT scanlines to the virtual PSX pixel grid
                // so dithering & scanlines remain crisp and clearly visible at QHD/4K!
                float2 ditherCoord = floor(uv * virtualGrid * max(_DitheringScale, 0.25));
                int2 pixelPos = int2(ditherCoord);
                float3 psxCol = ApplyPSXDither(src.rgb, pixelPos);

                if (_ScanlineStrength > 0.001)
                {
                    float scanRow = fmod(floor(uv.y * virtualGrid.y), 2.0);
                    psxCol *= lerp(1.0, 1.0 - _ScanlineStrength, scanRow);
                }

                // When pixelation is active, also blend native vs pixelated-dithered smoothly with _Intensity
                half4 nativeSrc = (_Intensity < 0.999 && _Pixelation > 0.001)
                    ? SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv)
                    : src;
                float3 finalCol = lerp(nativeSrc.rgb, psxCol, saturate(_Intensity));
                return half4(finalCol, src.a);
            }
            ENDHLSL
        }
    }
}
