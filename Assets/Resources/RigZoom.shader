Shader "Rig/Traversal Zoom"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent-20" "RenderType"="Transparent" }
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
            #include "Assets/Vefects/Zoom Blur VFX URP/VFX/Shaders/HLSL/Vefects_Radial_Zoom_Blur_URP.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Strength;
            CBUFFER_END

            float4 Vert(float3 vertex : POSITION) : SV_POSITION
            {
                return float4(vertex.xy * 2 - 1, 0, 1);
            }

            half4 Frag(float4 positionCS : SV_POSITION) : SV_Target
            {
                if (_CameraOpaqueTexture_TexelSize.z <= 1.0) discard;
                float2 uv = GetNormalizedScreenSpaceUV(positionCS);
                float2 offset = uv - 0.5;
                float edge = smoothstep(0.20, 0.56, length(offset));
                if (edge <= 0) discard;
                float3 center = TransformObjectToWorld(float3(0,0,0));
                half4 blur = Vefects_Radial_Zoom_Blur_URP(uv, center, _Strength * edge, abs(_Strength) < 0.02 ? 3 : 8);
                blur.a *= 0.78 * edge;
                return blur;
            }
            ENDHLSL
        }
    }
}
