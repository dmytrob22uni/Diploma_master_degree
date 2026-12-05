Shader "Coursework/PlateCoating"
{
    Properties
    {
        _MainTex ("Mask", 2D) = "black" {}
        _Color ("Coating Color", Color) = (1, 1, 1, 0.4)
        _SheenColor ("Sheen Color", Color) = (1, 1, 1, 0.5)
        _Smoothness ("Sheen Strength", Range(0, 1)) = 0.8
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
        }

        Pass
        {
            Name "PlateCoating"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex Vert
            #pragma fragment Frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _Color;
                half4 _SheenColor;
                half _Smoothness;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
            };

            Varyings Vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs positions =
                    GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = positions.positionCS;
                output.positionWS = positions.positionWS;
                output.normalWS = TransformObjectToWorldNormal(
                    input.normalOS);
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                return output;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                half mask = SAMPLE_TEXTURE2D(
                    _MainTex,
                    sampler_MainTex,
                    input.uv).a;

                if (mask <= 0.001h)
                {
                    discard;
                }

                half3 normal = normalize(input.normalWS);
                half3 viewDirection = normalize(
                    _WorldSpaceCameraPos - input.positionWS);
                half fresnel = pow(
                    saturate(1.0h - saturate(dot(normal, viewDirection))),
                    2.0h);
                half sheen = saturate(0.16h + fresnel * _Smoothness);

                half3 color = lerp(_Color.rgb, _SheenColor.rgb, sheen);
                half alpha = lerp(_Color.a, _SheenColor.a, sheen);
                return half4(color, mask * alpha);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
