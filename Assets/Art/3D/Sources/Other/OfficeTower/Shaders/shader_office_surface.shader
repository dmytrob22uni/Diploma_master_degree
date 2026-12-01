Shader "OfficeTower/Surface"
{
    Properties
    {
        [Enum(Floor,0,Wall,1,Metal,2)] _SurfaceType ("Surface Type", Float) = 0

        [Header(Floor)]
        _FloorColorA ("Floor Colour A", Color) = (0.62, 0.58, 0.52, 1)
        _FloorColorB ("Floor Colour B", Color) = (0.47, 0.44, 0.39, 1)
        _GroutColor ("Grout Colour", Color) = (0.31, 0.30, 0.28, 1)
        _TileSize ("Tile Size (m)", Float) = 1.2
        _GroutWidth ("Grout Width (m)", Float) = 0.012
        [Range(0, 1)] _FloorSmoothness ("Floor Smoothness", Float) = 0.45

        [Header(Wall)]
        _WallColorA ("Wall Colour A", Color) = (0.78, 0.76, 0.72, 1)
        _WallColorB ("Wall Colour B", Color) = (0.69, 0.67, 0.63, 1)
        _WallSeamColor ("Wall Seam Colour", Color) = (0.52, 0.50, 0.47, 1)
        _PanelSize ("Panel Size (m)", Float) = 1.2
        _PanelWidth ("Panel Seam Width (m)", Float) = 0.008
        [Range(0, 1)] _WallSmoothness ("Wall Smoothness", Float) = 0.15

        [Header(Metal)]
        _MetalColorA ("Metal Colour A", Color) = (0.22, 0.23, 0.24, 1)
        _MetalColorB ("Metal Colour B", Color) = (0.10, 0.11, 0.12, 1)
        [Range(0, 1)] _MetalSmoothness ("Metal Smoothness", Float) = 0.55
        _MetalEnvColor ("Metal Reflection Colour", Color) = (0.55, 0.65, 0.75, 1)
        [Range(0, 1)] _MetalEnvStrength ("Metal Reflection Strength", Float) = 0.22

        [Header(Shared)]
        _NoiseScale ("Noise Scale", Float) = 1.0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "UniversalMaterialType" = "Lit"
            "Queue" = "Geometry"
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex OfficeVertex
            #pragma fragment OfficeFragment

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _SurfaceType;
                half4 _FloorColorA;
                half4 _FloorColorB;
                half4 _GroutColor;
                float _TileSize;
                float _GroutWidth;
                float _FloorSmoothness;
                half4 _WallColorA;
                half4 _WallColorB;
                half4 _WallSeamColor;
                float _PanelSize;
                float _PanelWidth;
                float _WallSmoothness;
                half4 _MetalColorA;
                half4 _MetalColorB;
                float _MetalSmoothness;
                half4 _MetalEnvColor;
                float _MetalEnvStrength;
                float _NoiseScale;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                float2 screenUV : TEXCOORD3;
                half fogCoord : TEXCOORD4;
                UNITY_VERTEX_INPUT_INSTANCE_ID
                UNITY_VERTEX_OUTPUT_STEREO
            };

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float Fbm(float2 p)
            {
                float value = 0.0;
                float amplitude = 0.5;
                [unroll]
                for (int i = 0; i < 4; i++)
                {
                    value += amplitude * ValueNoise(p);
                    p *= 2.03;
                    amplitude *= 0.5;
                }
                return value;
            }

            float TileLine(float2 uv, float size, float width)
            {
                float2 f = uv / max(size, 0.001);
                float2 d = min(frac(f), 1.0 - frac(f)) * max(size, 0.001);
                float edge = min(d.x, d.y);
                float aa = max(fwidth(edge), 0.0005);
                return 1.0 - smoothstep(width * 0.5, width * 0.5 + aa * 1.5, edge);
            }

            Varyings OfficeVertex(Attributes input)
            {
                Varyings output = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_TRANSFER_INSTANCE_ID(input, output);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);

                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                VertexNormalInputs norm = GetVertexNormalInputs(input.normalOS);

                output.positionCS = pos.positionCS;
                output.positionWS = pos.positionWS;
                output.normalWS = norm.normalWS;
                output.uv = input.uv;
                output.screenUV = GetNormalizedScreenSpaceUV(pos.positionCS);
                output.fogCoord = ComputeFogFactor(pos.positionCS.z);
                return output;
            }

            half4 OfficeFragment(Varyings input) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);

                float3 normalWS = normalize(input.normalWS);
                float3 viewDirWS = SafeNormalize(GetWorldSpaceViewDir(input.positionWS));

                half3 albedo = half3(0.5, 0.5, 0.5);
                half metallic = 0.0;
                half smoothness = 0.5;
                half3 emission = half3(0.0, 0.0, 0.0);

                float noise = Fbm(input.uv * _NoiseScale);

                if (_SurfaceType < 0.5)
                {
                    // Polished concrete with a 1.2 m tile grid.
                    albedo = lerp(_FloorColorA.rgb, _FloorColorB.rgb, noise);
                    float speck = smoothstep(0.86, 0.96, Hash21(floor(input.uv * 150.0)));
                    albedo = lerp(albedo, albedo * 0.72, speck * 0.45);
                    float joint = TileLine(input.uv, _TileSize, _GroutWidth);
                    albedo = lerp(albedo, _GroutColor.rgb, joint);
                    metallic = 0.0;
                    smoothness = _FloorSmoothness * (0.82 + 0.32 * noise);
                }
                else if (_SurfaceType < 1.5)
                {
                    // Warm micro-cement wall panels with fine seams.
                    float n2 = Fbm(input.uv * _NoiseScale * 0.65);
                    albedo = lerp(_WallColorA.rgb, _WallColorB.rgb, n2);
                    float seam = TileLine(input.uv, _PanelSize, _PanelWidth);
                    albedo = lerp(albedo, _WallSeamColor.rgb, seam * 0.34);
                    albedo *= lerp(0.93, 1.0, saturate(input.uv.y / 2.2));
                    metallic = 0.0;
                    smoothness = _WallSmoothness * (0.85 + 0.3 * n2);
                }
                else
                {
                    // Graphite steel with fine brushed streaks and a faint
                    // Fresnel reflection so it reads without a baked probe.
                    float brush = Fbm(float2(input.uv.x * 1.3, input.uv.y * 34.0) * _NoiseScale);
                    albedo = lerp(_MetalColorA.rgb, _MetalColorB.rgb, brush);
                    metallic = 0.45;
                    smoothness = _MetalSmoothness * (0.82 + 0.35 * brush);
                    half fresnel = pow(1.0h - saturate(dot(normalWS, viewDirWS)), 4.0h);
                    emission = _MetalEnvColor.rgb * fresnel * _MetalEnvStrength;
                }

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.positionCS = input.positionCS;
                inputData.normalWS = normalWS;
                inputData.viewDirectionWS = viewDirWS;
                inputData.shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                inputData.fogCoord = input.fogCoord;
                inputData.vertexLighting = half3(0.0, 0.0, 0.0);
                inputData.bakedGI = SampleSH(normalWS);
                inputData.normalizedScreenSpaceUV = input.screenUV;
                inputData.shadowMask = half4(1.0, 1.0, 1.0, 1.0);

                SurfaceData surfaceData = (SurfaceData)0;
                surfaceData.albedo = albedo;
                surfaceData.metallic = metallic;
                surfaceData.smoothness = smoothness;
                surfaceData.normalTS = half3(0.0, 0.0, 1.0);
                surfaceData.emission = emission;
                surfaceData.occlusion = 1.0;
                surfaceData.alpha = 1.0;

                half4 color = UniversalFragmentPBR(inputData, surfaceData);
                color.rgb = MixFog(color.rgb, inputData.fogCoord);
                return color;
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask 0
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            ZWrite On
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthNormalsPass.hlsl"
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
