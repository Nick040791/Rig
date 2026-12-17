Shader "TestArena/URP HQ Explosion Flipbook"
{
    Properties
    {
        _Explosion_Tex("Explosion Flipbook (8x8)", 2D) = "white" {}
        _BaseColor("Tint Color", Color) = (1, 1, 1, 1)
        _EmissionBoost("HDR Emission Boost", Range(0.5, 4.5)) = 2.0
        _SoftParticlesFade("Soft Particle Fade Distance", Range(0.05, 3.0)) = 0.55
        _FlipbookCols("Columns", Float) = 8
        _FlipbookRows("Rows", Float) = 8
        _StartFrameOffset("Start Frame Offset (0..0.25)", Range(0.0, 0.25)) = 0.08
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "RenderType" = "Transparent"
            "Queue" = "Transparent+20"
            "IgnoreProjector" = "True"
        }

        Cull Off
        ZWrite Off
        ZTest LEqual
        Blend SrcAlpha OneMinusSrcAlpha

        Pass
        {
            Name "UniversalForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE2D(_Explosion_Tex);
            SAMPLER(sampler_Explosion_Tex);

            CBUFFER_START(UnityPerMaterial)
                float4 _Explosion_Tex_ST;
                half4 _BaseColor;
                float _EmissionBoost;
                float _SoftParticlesFade;
                float _FlipbookCols;
                float _FlipbookRows;
                float _StartFrameOffset;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float3 uvAndAge : TEXCOORD0; // xy = UV, z = Particle AgePercent (0..1)
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float2 uvA : TEXCOORD0;
                float2 uvB : TEXCOORD1;
                float frameBlend : TEXCOORD2;
                float4 screenPos : TEXCOORD3;
                float fogFactor : TEXCOORD4;
            };

            float2 ComputeFlipbookUV(float2 baseUV, float frameIdx, float cols, float rows)
            {
                float col = fmod(frameIdx, cols);
                float row = floor(frameIdx / cols);
                row = (rows - 1.0) - row; // Top-to-bottom tile order matching HQ Explosions sheets
                return (baseUV + float2(col, row)) / float2(cols, rows);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = posInputs.positionCS;
                OUT.color = IN.color * _BaseColor;
                OUT.screenPos = ComputeScreenPos(posInputs.positionCS);
                OUT.fogFactor = ComputeFogFactor(posInputs.positionCS.z);

                float cols = max(1.0, _FlipbookCols);
                float rows = max(1.0, _FlipbookRows);
                float totalFrames = cols * rows;
                float ageNorm = lerp(saturate(_StartFrameOffset), 0.999, saturate(IN.uvAndAge.z));
                float rawFrame = ageNorm * (totalFrames - 1.0);
                float frameA = floor(rawFrame);
                float frameB = min(frameA + 1.0, totalFrames - 1.0);
                OUT.frameBlend = frac(rawFrame);

                float2 uv = IN.uvAndAge.xy;
                OUT.uvA = ComputeFlipbookUV(uv, frameA, cols, rows);
                OUT.uvB = ComputeFlipbookUV(uv, frameB, cols, rows);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 sampleA = SAMPLE_TEXTURE2D(_Explosion_Tex, sampler_Explosion_Tex, IN.uvA);
                half4 sampleB = SAMPLE_TEXTURE2D(_Explosion_Tex, sampler_Explosion_Tex, IN.uvB);
                half4 tex = lerp(sampleA, sampleB, (half)IN.frameBlend);

                // Boost fiery orange-gold core into HDR for ACES Bloom while preserving dense dark smoke
                half warmth = saturate((tex.r - tex.b * 0.65h) * 1.4h);
                half luma = dot(tex.rgb, half3(0.299h, 0.587h, 0.114h));
                half fireMask = smoothstep(0.18h, 0.65h, luma * 0.75h + warmth * 0.45h);
                half3 rgb = tex.rgb * IN.color.rgb * lerp(1.0h, (half)_EmissionBoost, fireMask);

                // Soft particle depth fade against arena floor & cinderblock cover
                float2 screenUV = IN.screenPos.xy / max(IN.screenPos.w, 0.0001);
                float rawDepth = SampleSceneDepth(screenUV);
                float sceneEyeZ = LinearEyeDepth(rawDepth, _ZBufferParams);
                float partEyeZ = LinearEyeDepth(IN.positionCS.z, _ZBufferParams);
                half softFade = saturate((sceneEyeZ - partEyeZ) / max(_SoftParticlesFade, 0.01));

                half alpha = saturate(tex.a * IN.color.a * softFade);
                rgb = MixFog(rgb, IN.fogFactor);
                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
}
