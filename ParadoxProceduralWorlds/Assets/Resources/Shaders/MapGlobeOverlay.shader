Shader "Unlit/MapGlobeOverlay"
{
    Properties
    {
        _GlobeUnitsPerPixel ("Globe Units Per Pixel", Float) = 0.02
        _GlobeRadius ("Globe Layer Radius", Float) = 12.03
        _Zoom01 ("Camera Zoom 0..1", Float) = 0.0
    }

    // Native URP 3D Globe Overlay SubShader (tangent-plane constant-pixel extrusion hugging the sphere)
    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }
        Blend SrcAlpha OneMinusSrcAlpha
        Cull Off
        ZWrite Off
        ZTest LEqual

        Pass
        {
            Name "UniversalForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _GlobeUnitsPerPixel;
                float _GlobeRadius;
                float _Zoom01;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL; // 3D tangent-space pixel offset when uv.x > 0.5
                float2 uv : TEXCOORD0;    // x = 0 (sphere-surface fill), 1 (constant screen-px stroke/marker)
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 localPos = IN.positionOS.xyz;

                if (IN.uv.x > 0.5)
                {
                    localPos += IN.normalOS * _GlobeUnitsPerPixel;
                    // Keep extruded vertex hugging cleanly outside the globe surface
                    float len = max(1e-5, length(localPos));
                    localPos = (localPos / len) * max(len, _GlobeRadius);
                }

                OUT.positionCS = TransformObjectToHClip(localPos);
                half zoomFade = IN.uv.y <= 0.001 ? 1.0 : saturate((_Zoom01 - IN.uv.y) / 0.16);
                OUT.color = half4(IN.color.rgb, IN.color.a * zoomFade);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                if (IN.color.a < 0.015) discard;
                return IN.color;
            }
            ENDHLSL
        }
    }
}
