Shader "OfficeTower/BackdropGradient"
{
    Properties
    {
        _BottomColor ("Bottom / Sea", Color) = (0.08, 0.19, 0.24, 1)
        _HorizonColor ("Horizon Haze", Color) = (0.72, 0.78, 0.78, 1)
        _TopColor ("Sky", Color) = (0.48, 0.64, 0.78, 1)
        _BottomY ("Bottom Y", Float) = -180
        _HorizonY ("Horizon Y", Float) = 0
        _TopY ("Top Y", Float) = 330
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
        }

        Pass
        {
            Name "Backdrop"
            Tags { "LightMode" = "SRPDefaultUnlit" }

            Cull Off
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex BackdropVertex
            #pragma fragment BackdropFragment
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BottomColor;
                half4 _HorizonColor;
                half4 _TopColor;
                float _BottomY;
                float _HorizonY;
                float _TopY;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float worldY : TEXCOORD0;
                half fogCoord : TEXCOORD1;
            };

            Varyings BackdropVertex(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(positionWS);
                output.worldY = positionWS.y;
                output.fogCoord = ComputeFogFactor(output.positionCS.z);
                return output;
            }

            half4 BackdropFragment(Varyings input) : SV_Target
            {
                float belowHorizon = saturate((input.worldY - _BottomY) / max(_HorizonY - _BottomY, 0.01));
                float aboveHorizon = saturate((input.worldY - _HorizonY) / max(_TopY - _HorizonY, 0.01));
                half3 color = lerp(_BottomColor.rgb, _HorizonColor.rgb, belowHorizon);
                color = lerp(color, _TopColor.rgb, aboveHorizon);
                color = MixFog(color, input.fogCoord);
                return half4(color, 1.0);
            }
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
