Shader "Unlit/MapVectorBase"
{
    Properties
    {
        _MainTex ("Cell Palette Texture", 2D) = "white" {}
        _WorldWidth ("World Width", Float) = 2048
        _WorldHeight ("World Height", Float) = 1024
        _ClipBounds ("Clip To World Rect", Float) = 1.0
    }

    // Native URP SubShader (SRP Batcher compatible)
    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Geometry"
            "RenderType" = "Opaque"
            "IgnoreProjector" = "True"
        }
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

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float _WorldWidth;
                float _WorldHeight;
                float _ClipBounds;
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
                float2 mapPos : TEXCOORD1;
            };

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                OUT.positionCS = TransformObjectToHClip(IN.positionOS.xyz);
                OUT.uv = IN.uv;
                OUT.mapPos = IN.positionOS.xy;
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

                return SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, IN.uv);
            }
            ENDHLSL
        }
    }

    // Fallback SubShader
    SubShader
    {
        Tags
        {
            "Queue"="Geometry"
            "RenderType"="Opaque"
            "IgnoreProjector"="True"
        }
        Cull Off
        Lighting Off
        ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float _WorldWidth;
            float _WorldHeight;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 mapPos : TEXCOORD1;
            };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.mapPos = v.vertex.xy;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                if (i.mapPos.x < 0.0 || i.mapPos.x > _WorldWidth ||
                    i.mapPos.y < 0.0 || i.mapPos.y > _WorldHeight)
                {
                    discard;
                }

                return tex2D(_MainTex, i.uv);
            }
            ENDCG
        }
    }
}
