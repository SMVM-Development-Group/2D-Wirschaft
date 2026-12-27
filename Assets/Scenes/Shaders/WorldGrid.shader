Shader "Custom/WorldGrid"
{
    Properties
    {
        _GridColor ("Grid Color", Color) = (0.5, 0.5, 0.5, 1)
        _BackgroundColor ("Background Color", Color) = (0.1, 0.1, 0.1, 1)
        _GridSpacing ("Grid Spacing", Float) = 1.0
        _LineThickness ("Line Thickness", Float) = 0.05
        _Fade ("Fade", Range(0, 1)) = 1.0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        LOD 100

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float2 worldPos : TEXCOORD0;
                float4 vertex : SV_POSITION;
            };

            fixed4 _GridColor;
            fixed4 _BackgroundColor;
            float _GridSpacing;
            float _LineThickness;

            float _Fade;

            v2f vert (appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                // Get world position for grid calculation
                float4 worldPos = mul(unity_ObjectToWorld, v.vertex);
                o.worldPos = worldPos.xy;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                // Shift by 0.5 to make integer coordinates the centers of cells, 
                // and the lines the boundaries.
                float2 pos = i.worldPos / _GridSpacing;
                float2 grid = abs(frac(pos) - 0.5) / fwidth(pos);
                float lineVal = min(grid.x, grid.y);
                
                // Slightly thicker lines for better visibility
                float alpha = (1.0 - smoothstep(0.0, _LineThickness * 30.0, lineVal)) * _Fade;
                
                float t = _Time.y;
                float2 p = i.worldPos;
                float swell = sin(dot(p,float2(.47,.75)) + t*.52)
                            + sin(dot(p,float2(-.26,1.31)) - t*.43);
                float ripple = sin(p.y*8 + swell*2 + t*1.3)
                             + sin(p.y*11.4 + p.x*2.7 - t*1.7)
                             + sin(p.x*3.4 - p.y*4.3 + swell + t);
                float nearView = 1-smoothstep(.07,.22,fwidth(p.y));
                float shine = smoothstep(2.23,2.95,ripple)*nearView;
                half3 sea = lerp(half3(.033,.18,.32), _BackgroundColor.rgb * half3(.28,.65,.76),
                    .48 + .16*swell);
                sea += nearView*ripple*.009 + shine*half3(.42,.52,.49);
                return fixed4(lerp(sea, _GridColor.rgb, alpha*.19*nearView),1);
            }
            ENDCG
        }
    }
}
