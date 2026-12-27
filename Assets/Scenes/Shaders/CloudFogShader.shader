Shader "Custom/CloudFogShader"
{
    Properties
    {
        _MainTex ("Cloud Texture (Fog1)", 2D) = "white" {}
        _DetailTex ("Detail Texture (Fog2)", 2D) = "white" {}
        _MaskTex ("Current Visibility Mask", 2D) = "white" {}
        _ExploredTex ("Explored Mask", 2D) = "black" {}
        _CloudColor ("Cloud Color", Color) = (0.9, 0.9, 0.9, 1)
        _ShroudColor ("Shroud Color", Color) = (0.2, 0.2, 0.2, 0.5)
        _Speed ("Speed", Float) = 0.05
        _Scale ("Scale", Float) = 15.0
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent+100" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "UnityCG.cginc"

            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; };
            struct v2f { float2 uv : TEXCOORD0; float4 vertex : SV_POSITION; };

            sampler2D _MainTex;
            sampler2D _DetailTex;
            sampler2D _MaskTex;
            sampler2D _ExploredTex;
            fixed4 _CloudColor;
            fixed4 _ShroudColor;
            float _Speed;
            float _Scale;

            v2f vert (appdata v) {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                // Sample exploration / visibility masks (naturally smooth due to bilinear filtering)
                float visible = tex2D(_MaskTex, i.uv).r;
                float explored = tex2D(_ExploredTex, i.uv).r;
                
                float2 uv = i.uv * float2(1,1.41) * max(4,_Scale);
                float t = _Time.y * min(.018,_Speed);
                float2 wind = float2(t,t*.36);
                float2 warp = tex2D(_DetailTex,uv*.69-wind*.31).rg - .5;
                float2 q = uv + wind + warp*.26;
                float body = tex2D(_MainTex,q).r;
                float wisps = tex2D(_DetailTex,q*2.8 - wind*1.6).r;
                float backlight = tex2D(_MainTex,q + float2(-.018,.024)).r;
                // The source cloud textures have a narrow midtone range.
                #ifdef UNITY_COLORSPACE_GAMMA
                float density = smoothstep(.49,.73,body*.66+wisps*.34);
                #else
                float density = smoothstep(.20,.49,body*.66+wisps*.34);
                #endif
                float relief = clamp((body-backlight)*1.25,-.2,.22);
                half3 shadowColor = _CloudColor.rgb * half3(.62,.72,.84);
                half3 sunlit = _CloudColor.rgb * half3(1.43,1.38,1.29);
                fixed4 unexploredCol = fixed4(lerp(shadowColor,sunlit,density)+relief*.38,1);

                // Explored-but-invisible shroud: einmal aufgedeckte Gebiete bleiben
                // dauerhaft aufgedeckt — KEINE animierten Wolken mehr darueber (die
                // rollende Wolkendecke sah aus wie frisch zurueckkommender Nebel).
                // Nur ein leichter, statischer Dunstschleier, damit das Terrain klar
                // erkennbar ist und sich sichtbar von unexplored unterscheidet.
                float shroudAlpha = 0.22f;
                fixed4 shroudCol = fixed4(0.53, 0.65, 0.75, shroudAlpha);
                
                // Smooth interpolation between unexplored clouds and explored shroud
                fixed4 baseCloud = lerp(unexploredCol, shroudCol, saturate(explored));
                
                // Smoothly fade out fog to transparent inside the visible sight range
                fixed4 finalCol = lerp(baseCloud, fixed4(0, 0, 0, 0), saturate(visible));
                
                return finalCol;
            }
            ENDCG
        }
    }
}
