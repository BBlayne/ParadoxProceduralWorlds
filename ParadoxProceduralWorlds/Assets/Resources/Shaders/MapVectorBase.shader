Shader "Unlit/MapVectorBase"
{
    Properties
    {
        _MainTex ("Cell Palette Texture", 2D) = "white" {}
        _WorldWidth ("World Width", Float) = 2048
        _WorldHeight ("World Height", Float) = 1024
    }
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
