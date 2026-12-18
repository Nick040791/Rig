Shader "Rig/Body Motion Trail"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-10" "RenderType"="Transparent" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _Travel; // world-space displacement over the exposure, opacity
                float4 _DashHead; // head position and dash-only blur strength
                float3 _DashFeet;
            CBUFFER_END

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 center : TEXCOORD0;
                float3 travel : TEXCOORD1;
                float2 slope : TEXCOORD2;
                float3 feet : TEXCOORD3;
                float3 axis : TEXCOORD4;
            };

            Varyings Vert(float3 vertex : POSITION)
            {
                Varyings output;
                float3 center = TransformWorldToView(TransformObjectToWorld(float3(0,0,0)));
                float3 travel = mul((float3x3)UNITY_MATRIX_V, _Travel.xyz);
                float3 tail = center - travel;
                // Only shade the projected area swept by the body.
                float2 extent = float2(1.05, 1.25);
                float d = max(0.5, -center.z);
                float endDepth = max(0.5, -tail.z);
                float2 lo = min((center.xy - extent) / d, (tail.xy - extent) / endDepth);
                float2 hi = max((center.xy + extent) / d, (tail.xy + extent) / endDepth);
                output.slope = lerp(lo, hi, vertex.xy);
                output.positionCS = mul(UNITY_MATRIX_P, float4(output.slope, -1, 1));
                output.center = center;
                output.travel = travel;
                output.feet = TransformWorldToView(_DashFeet);
                output.axis = TransformWorldToView(_DashHead.xyz) - output.feet;
                return output;
            }

            // A short exposure on the moving body, separate from the much longer
            // trail behind it. Reject taps across depth edges to keep the sky
            // and foreground cover out of the silhouette.
            half4 DashExposure(float2 uv, float2 motion, float2 radialFallback, float z, float mask)
            {
                float2 pixels = motion * _ScaledScreenParams.xy;
                float pxLen = length(pixels);
                float2 fallbackPx = radialFallback * _ScaledScreenParams.xy;
                float2 dirPx = pxLen > 2.0 ? (pixels / pxLen) : normalize(fallbackPx + float2(0.0, 1e-4));
                float pxSpan = lerp(0.0085 * _ScaledScreenParams.y, max(pxLen * 0.22, 0.0075 * _ScaledScreenParams.y), saturate(pxLen / 18.0));
                float radius = min(pxSpan, 0.0125 * _ScaledScreenParams.y);
                float2 stepUV = (dirPx * (radius / 3.0)) / _ScaledScreenParams.xy;
                half4 sum = 0;
                [unroll]
                for (int i = -3; i <= 3; ++i)
                {
                    float2 sampleUV = uv + stepUV * i;
                    float depth = LinearEyeDepth(SampleSceneDepth(sampleUV), _ZBufferParams);
                    half weight = (1.0 - abs(i) * 0.16) * (1.0 - smoothstep(0.10, 0.35, abs(depth - z)));
                    sum += half4(SampleSceneColor(sampleUV), 1) * weight;
                }
                return half4(sum.rgb / max(sum.a, 0.001), saturate(mask * _DashHead.w));
            }

            half4 Frag(Varyings input) : SV_Target
            {
                // Accumulate the moving silhouette from the camera color and depth copies.
                // Reproject it back along travel, including the change in apparent size
                // when the character is moving directly away from the follow camera.
                float depth = -input.center.z;
                if (depth < 1.6 || _CameraOpaqueTexture_TexelSize.z <= 1.0) discard;
                float2 uv = GetNormalizedScreenSpaceUV(input.positionCS);
                float visibleDepth = LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams);
                if (_DashHead.w <= 0 && visibleDepth < depth + 0.12) discard;
                float2 delta = input.travel.xy + input.slope * input.travel.z;
                float2 proj = float2(UNITY_MATRIX_P._m00, UNITY_MATRIX_P._m11 * _ProjectionParams.x);
                float2 uvStep = 0.5 * proj * delta / depth;
                if (_DashHead.w > 0 && abs(visibleDepth - depth) < 1.35)
                {
                    float3 surface = float3(input.slope, -1) * visibleDepth - input.feet;
                    float along = saturate(dot(surface, input.axis) / max(0.001, dot(input.axis, input.axis)));
                    float distanceToBody = length(surface - along * input.axis);
                    if (distanceToBody < 0.62)
                    {
                        float2 radialFallback = 0.5 * proj * (input.slope - input.center.xy / depth + input.axis.xy * 0.15 / depth);
                        return DashExposure(uv, uvStep, radialFallback, visibleDepth, 1.0 - smoothstep(0.38, 0.62, distanceToBody));
                    }
                }
                if (visibleDepth < depth + 0.12) discard;
                float2 start = input.slope * depth - input.center.xy;
                float jitter = InterleavedGradientNoise(input.positionCS.xy, 0);
                half4 sum = 0;
                const int taps = 8;
                [unroll]
                for (int i = 0; i < taps; i++)
                {
                    float t = (i + jitter) / taps;
                    float2 sampleUV = uv + uvStep * t;
                    float2 offset = (start + t * delta) / float2(0.85, 1.07);
                    float z = LinearEyeDepth(SampleSceneDepth(sampleUV), _ZBufferParams);
                    float weight = (1 - t) * saturate((1 - dot(offset, offset)) * 3);
                    weight *= 1 - smoothstep(0.3, 0.65, abs(z - depth));
                    weight *= saturate((visibleDepth - depth - t * input.travel.z) * 4);
                    sum += half4(SampleSceneColor(sampleUV), 1) * weight;
                }
                return half4(sum.rgb / max(sum.a, 0.001), saturate(sum.a * (2.0 / taps) * _Travel.w));
            }
            ENDHLSL
        }
    }
}
