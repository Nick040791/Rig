// Additive particle material for the shield-break shards and sparks. Vertex colour carries tint and fade.
//   _Mode 0: hex shard mesh, bright rim and dim core from the mesh UV (centre vertex at 0.5, 0.5).
//   _Mode 1: billboard sprite, soft radial falloff from the main texture alpha.
//   _Mode 2: ribbon streak (trails): bright hot core down the middle, soft edges. uv.y runs across the ribbon.
Shader "Rig/Energy Shard"
{
    Properties
    {
        _MainTex ("Soft sprite", 2D) = "white" {}
        _Mode ("Mode (0 shard, 1 sprite)", Float) = 0
        _DstBlend ("Dst blend (1 additive, 10 alpha)", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+6" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Blend SrcAlpha [_DstBlend]
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                float _Mode;
            CBUFFER_END

            struct Attributes { float3 positionOS : POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float4 color : COLOR; float2 uv : TEXCOORD0; };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS);
                o.color = v.color;
                o.uv = v.uv;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float fill;
                if (_Mode < 0.5)
                {
                    float r = saturate(distance(i.uv, float2(0.5, 0.5)) * 2);
                    fill = 0.22 + 0.78 * smoothstep(0.55, 0.95, r);
                }
                else if (_Mode < 1.5)
                {
                    fill = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).a;
                }
                else
                {
                    float across = 1.0 - abs(i.uv.y - 0.5) * 2.0;
                    fill = pow(saturate(across), 1.4);
                    return half4(i.color.rgb * (0.5 + 1.1 * fill * fill), i.color.a * fill);
                }
                return half4(i.color.rgb * (0.6 + fill), i.color.a * fill);
            }
            ENDHLSL
        }
    }
}
