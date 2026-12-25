Shader "Unlit/MapVectorOverlay"
{
    Properties
    {
        _WorldWidth ("World Width", Float) = 2048
        _WorldHeight ("World Height", Float) = 1024
        _MapUnitsPerPixel ("Map Units Per Pixel", Float) = 1.0
    }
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
                float3 normal : NORMAL;     // xy = pixel-space extrusion offset when uv.x > 0
                float2 uv : TEXCOORD0;      // x = 0 (map-space fill), 1 (constant screen-px stroke), 2 (screen-px marker/arrow)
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
                    // Expand strokes/arrows/markers in screen-pixel units so line thickness stays crisp at any zoom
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
