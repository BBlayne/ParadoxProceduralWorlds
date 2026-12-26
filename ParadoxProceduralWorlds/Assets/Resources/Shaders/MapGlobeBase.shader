Shader "Unlit/MapGlobeBase"
{
    Properties
    {
        _MainTex ("Cell Palette Texture", 2D) = "white" {}
        _LightDir ("Light Direction", Vector) = (-0.35, 0.45, -0.82, 0)
        _RimColor ("Atmosphere Rim Color", Color) = (0.38, 0.68, 1.0, 1.0)
        _RimStrength ("Rim Strength", Range(0, 1)) = 0.28
    }

    // Native URP 3D Globe SubShader (ZWrite On, gentle atlas lighting + atmosphere rim)
    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
            "RenderType" = "Opaque"
            "IgnoreProjector" = "True"
        }
        Cull Back
        ZWrite On
        ZTest LEqual

        Pass
        {
            Name "UniversalForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _LightDir;
                half4 _RimColor;
                float _RimStrength;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 viewDirWS : TEXCOORD2;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                VertexPositionInputs posInputs = GetVertexPositionInputs(IN.positionOS.xyz);
                OUT.positionCS = posInputs.positionCS;
                OUT.uv = IN.uv;
                // Smooth spherical normal directly from object-space position on origin-centered globe
                OUT.normalWS = TransformObjectToWorldNormal(normalize(IN.positionOS.xyz));
                OUT.viewDirWS = GetWorldSpaceNormalizeViewDir(posInputs.positionWS);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                half4 albedo = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv);

                float3 n = normalize(IN.normalWS);
                float3 v = normalize(IN.viewDirWS);
                float3 l = normalize(_LightDir.xyz);

                // Soft studio atlas illumination (keeps dark side readable while adding crisp 3D sphericity)
                float ndl = saturate(dot(n, l));
                float ndv = saturate(dot(n, v));
                float shade = 0.72 + 0.28 * ndl;
                // Slight limb darkening + soft blue atmosphere Fresnel rim
                float fresnel = pow(1.0 - ndv, 3.0);

                half3 color = albedo.rgb * shade;
                color = lerp(color, _RimColor.rgb, fresnel * _RimStrength);
                return half4(color, 1.0);
            }
            ENDHLSL
        }
    }
}
