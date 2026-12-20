// Hard-light energy shield surface used by both the frontal Kinetic Shield and the Halo-style body shield.
// Draws: a fresnel rim, a drifting hex lattice with per-cell shimmer, impact ripples (4 slots), an unfurl mask
// (centre-out), a recharge sweep (bottom-up) and a per-cell dissolve for the break animation.
Shader "Rig/Energy Shield"
{
    Properties
    {
        _Color ("Shield colour", Color) = (0.25, 0.85, 1, 1)
        _HotColor ("Impact colour", Color) = (0.85, 1, 1, 1)
        _Fade ("Overall fade", Float) = 1
        _Base ("Base fill", Float) = 0.05
        _Rim ("Rim strength", Float) = 1
        _RimPower ("Rim power", Float) = 2.5
        _HexScale ("Hex cells (around, up)", Vector) = (18, 14, 0, 0)
        _HexAlpha ("Hex lattice strength", Float) = 0.4
        _Deploy ("Unfurl 0..1.1", Float) = 2
        _Break ("Break dissolve 0..1", Float) = 0
        _Sweep ("Recharge sweep 0..1 (>=1 off)", Float) = 2
        _Flicker ("Flicker", Float) = 0
        _Flash ("Global flash", Float) = 0
        _Hit0 ("Hit 0 (object pos, age)", Vector) = (0, 0, 0, -1)
        _Hit1 ("Hit 1", Vector) = (0, 0, 0, -1)
        _Hit2 ("Hit 2", Vector) = (0, 0, 0, -1)
        _Hit3 ("Hit 3", Vector) = (0, 0, 0, -1)
        _HitPower ("Hit strengths", Vector) = (1, 1, 1, 1)
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent+5" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            Name "Shield"
            Blend SrcAlpha One
            ZWrite Off
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _Color;
                half4 _HotColor;
                float _Fade, _Base, _Rim, _RimPower, _HexAlpha, _Deploy, _Break, _Sweep, _Flicker, _Flash;
                float4 _HexScale;
                float4 _Hit0, _Hit1, _Hit2, _Hit3, _HitPower;
            CBUFFER_END

            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionOS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 viewWS : TEXCOORD2;
                float2 uv : TEXCOORD3;
            };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 posWS = TransformObjectToWorld(v.positionOS);
                o.positionCS = TransformWorldToHClip(posWS);
                o.positionOS = v.positionOS;
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.viewWS = GetCameraPositionWS() - posWS;
                o.uv = v.uv;
                return o;
            }

            float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

            // Hex cell: xy = offset from the cell centre, zw = cell id.
            float4 HexCoords(float2 p)
            {
                const float2 s = float2(1, 1.7320508);
                float4 hC = floor(float4(p, p - float2(0.5, 1)) / s.xyxy) + 0.5;
                float4 h = float4(p - hC.xy * s, p - (hC.zw + 0.5) * s);
                return dot(h.xy, h.xy) < dot(h.zw, h.zw) ? float4(h.xy, hC.xy) : float4(h.zw, hC.zw + 0.5);
            }
            float HexEdge(float2 p)
            {
                p = abs(p);
                return 0.5 - max(dot(p, float2(0.5, 0.8660254)), p.x);   // 0 on the cell border, 0.5 in the middle
            }

            // Adds one impact: returns x = ring, y = core glow, z = lit-cell wash.
            float3 Ripple(float4 hit, float3 pos)
            {
                if (hit.w < 0) return 0;
                float d = distance(pos, hit.xyz);
                float life = 0.95;
                float fade = saturate(1 - hit.w / life);
                float r = hit.w * 3.4;
                float ring = exp(-pow((d - r) / 0.17, 2)) * fade;
                float core = exp(-d * d / (0.035 + hit.w * 0.12)) * fade * fade;
                float wash = smoothstep(r + 0.25, r - 0.15, d) * fade * fade;
                return float3(ring, core, wash);
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float3 N = normalize(i.normalWS);
                float3 V = normalize(i.viewWS);
                float fres = pow(1 - saturate(abs(dot(N, V))), _RimPower);

                // Unfurl from the centre line out, with a bright leading edge.
                float du = abs(i.uv.x - 0.5) * 2;
                float unfurlEdge = 0;
                if (_Deploy < 1.5)
                {
                    if (du > _Deploy) discard;
                    unfurlEdge = smoothstep(0.14, 0.0, _Deploy - du) * step(_Deploy, 1.0);
                }
                // Recharge sweep climbs from the feet to the head.
                float sweepEdge = 0;
                if (_Sweep < 1.0)
                {
                    if (i.uv.y > _Sweep) discard;
                    sweepEdge = smoothstep(0.09, 0.0, _Sweep - i.uv.y);
                }

                float4 hc = HexCoords(i.uv * _HexScale.xy);
                float cellRand = Hash(hc.zw);
                float edge = HexEdge(hc.xy);
                float hexLine = 1 - smoothstep(0.0, 0.075, edge);

                // Break: each cell drops out on its own clock (low to high), leaving a glowing front.
                float k = cellRand * 0.75 + (1 - i.uv.y) * 0.25;
                float breakGlow = 0;
                if (_Break > 0)
                {
                    if (k < _Break) discard;
                    breakGlow = smoothstep(_Break + 0.16, _Break, k);
                }

                float shimmer = 0.5 + 0.5 * sin(_Time.y * 1.7 + cellRand * 40.0);
                float cell = lerp(0.0, 0.16, shimmer * shimmer) * step(0.35, cellRand);
                float scan = 0.5 + 0.5 * sin(i.uv.y * _HexScale.y * 6.2831853 * 0.5 - _Time.y * 2.4);

                float3 rip = Ripple(_Hit0, i.positionOS) * _HitPower.x
                           + Ripple(_Hit1, i.positionOS) * _HitPower.y
                           + Ripple(_Hit2, i.positionOS) * _HitPower.z
                           + Ripple(_Hit3, i.positionOS) * _HitPower.w;

                float body = _Base
                           + fres * _Rim
                           + hexLine * _HexAlpha * (0.45 + 0.55 * scan)
                           + cell * _HexAlpha
                           + rip.z * (0.12 + 0.45 * hexLine + 0.2 * cellRand)
                           + (unfurlEdge + sweepEdge) * 1.2
                           + breakGlow * 1.6
                           + _Flash * (0.35 + 0.65 * fres + 0.5 * hexLine);
                float hot = rip.x * 1.0 + rip.y * 0.9 + rip.z * hexLine * 0.7 + (unfurlEdge + sweepEdge) * 0.7 + breakGlow + _Flash * 0.6;

                if (_Flicker > 0)
                {
                    float t = floor(_Time.y * 22);
                    body *= lerp(1, step(0.45, Hash(float2(t, 3.1))), _Flicker);
                }

                half3 col = _Color.rgb * body + _HotColor.rgb * hot;
                float a = saturate((body + hot) * _Fade);
                return half4(col, a);
            }
            ENDHLSL
        }
    }
}
