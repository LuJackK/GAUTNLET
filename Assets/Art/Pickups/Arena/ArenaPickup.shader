Shader "Gauntlet/Arena Pickup"
{
    Properties
    {
        _MainTex ("Pickup atlas", 2D) = "white" {}
        [Toggle] _Glass ("Glass shell", Float) = 0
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
                float _Glass;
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
                if (_Glass > 0.5)
                {
                    half3 r = reflect(-v, n);
                    half glint = smoothstep(0.969, 0.991, dot(r, normalize(half3(-0.72, 0.72, -0.10))));
                    half band = smoothstep(0.95, 0.99, dot(r, normalize(half3(0.85, 0.4, 0.25))));
                    half edge = smoothstep(0.52, 0.89, rim);
                    half3 tint = base * (0.48 + rim) + edge * half3(0.35, 1, 0.72);
                    return half4(tint + glint * 0.78 + band * 0.6, saturate(0.13 + rim * 0.9 + glint + band * 0.5));
                }
                // Fixed studio fill keeps the silhouettes readable in unlit corners.
                half diffuse = saturate(dot(n, lightDir));
                half shine = pow(saturate(dot(n, normalize(lightDir + v))), 24);
                return half4(base * (0.63 + diffuse * 0.78 + shine * 0.6 + rim * rim * 0.5), 1);
            }
            ENDHLSL
        }
    }
}

