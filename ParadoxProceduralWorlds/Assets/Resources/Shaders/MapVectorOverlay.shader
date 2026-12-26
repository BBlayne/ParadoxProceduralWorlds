Shader "Unlit/MapVectorOverlay"
{
    Properties
    {
        _WorldWidth ("World Width", Float) = 2048
        _WorldHeight ("World Height", Float) = 1024
        _MapUnitsPerPixel ("Map Units Per Pixel", Float) = 1.0
        _ClipBounds ("Clip To World Rect", Float) = 1.0
    }

    // Native URP SubShader (SRP Batcher compatible)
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

        Pass
        {
            Name "UniversalForward"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _WorldWidth;
                float _WorldHeight;
                float _MapUnitsPerPixel;
                float _ClipBounds;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;   // xy = pixel-space extrusion offset when uv.x > 0.5
                float2 uv : TEXCOORD0;      // x = 0 (map-space fill), 1 (constant screen-px stroke/marker)
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 mapPos : TEXCOORD0;
                half4 color : COLOR;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 localPos = IN.positionOS.xyz;

                if (IN.uv.x > 0.5)
                {
                    // Expand strokes/arrows/markers in screen-pixel units so thickness stays crisp at any zoom
                    localPos.xy += IN.normalOS.xy * _MapUnitsPerPixel;
                }

                OUT.positionCS = TransformObjectToHClip(localPos);
                OUT.mapPos = localPos.xy;
                OUT.color = IN.color;
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                if (_ClipBounds > 0.5 &&
                    (IN.mapPos.x < 0.0 || IN.mapPos.x > _WorldWidth ||
                     IN.mapPos.y < 0.0 || IN.mapPos.y > _WorldHeight))
                {
                    discard;
                }

                return IN.color;
            }
            ENDHLSL
        }
    }

    // Fallback SubShader
    SubShader
    {
        Tags
        {
            "Queue"="Transparent"
            "RenderType"="Transparent"
            "IgnoreProjector"="True"
        }
        Blend SrcAlpha OneMinusSrcAlpha
        Cull Off
        Lighting Off
        ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "UnityCG.cginc"

            float _WorldWidth;
            float _WorldHeight;
            float _MapUnitsPerPixel;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 mapPos : TEXCOORD0;
                fixed4 color : COLOR;
            };

            v2f vert (appdata v)
            {
                v2f o;
                float4 localPos = v.vertex;

                if (v.uv.x > 0.5)
                {
                    localPos.xy += v.normal.xy * _MapUnitsPerPixel;
                }

                o.pos = UnityObjectToClipPos(localPos);
                o.mapPos = localPos.xy;
                o.color = v.color;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                if (i.mapPos.x < 0.0 || i.mapPos.x > _WorldWidth ||
                    i.mapPos.y < 0.0 || i.mapPos.y > _WorldHeight)
                {
                    discard;
                }

                return i.color;
            }
            ENDCG
        }
    }
}
