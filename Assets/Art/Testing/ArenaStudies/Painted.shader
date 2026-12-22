Shader "Gauntlet/Painted Arcade"
{
    Properties
    {
        _MainTex ("Pickup atlas", 2D) = "white" {}

        [Toggle] _ZWrite ("Depth write", Float) = 1
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="Opaque" }
        Pass
        {
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite [_ZWrite]
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            CBUFFER_START(UnityPerMaterial)

                float _ZWrite;
            CBUFFER_END

            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 normal : TEXCOORD0;
                float3 world : TEXCOORD1;
                float2 uv : TEXCOORD2;
            };

            Varyings Vert(float3 position : POSITION, float3 normal : NORMAL, float2 uv : TEXCOORD0)
            {
                Varyings o;
                o.world = TransformObjectToWorld(position);
                o.position = TransformWorldToHClip(o.world);
                o.normal = TransformObjectToWorldNormal(normal);
                o.uv = uv;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half3 n = normalize(i.normal);
                half3 v = GetWorldSpaceNormalizeViewDir(i.world);
                half3 lightDir = normalize(half3(-0.55, 0.8, -0.65));
                half rim = 1 - saturate(dot(n, v));
                half3 base = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).rgb;
                half light = floor(saturate(dot(n, lightDir)) * 4.0) * 0.17 + 0.66;
                if (_ZWrite < 0.5)
                {
                    half edge = floor(rim * 5) * 0.2;
                    half glint = step(0.96, dot(n,normalize(half3(-0.48,0.65,-0.58))));
                    return half4(base * (0.42 + edge * 0.85) + half3(0.3,0.9,0.65) * (edge * edge + glint), saturate(0.2 + edge + glint * 0.7));
                }
                return half4(base * light, 1);
            }
            ENDHLSL
        }
    }
}

