Shader "Custom/IslandShader"
{
    Properties
    {
        _MainTex ("Ground", 2D) = "white" {}
        _Coast ("Signed shore distance", 2D) = "white" {}
        _Biome ("Biome", Float) = 0
        _Variation ("Variation", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _MainTex, _Coast;
            float _Biome, _Variation;

            struct v2f
            {
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
                float2 world : TEXCOORD1;
            };

            v2f vert(appdata_base v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                o.uv = v.texcoord.xy;
                o.world = mul(unity_ObjectToWorld, v.vertex).xy;
                return o;
            }

            #include "IslandSurface.cginc"

            half4 frag(v2f i) : SV_Target
            {
                return IslandSurface(i.world, i.uv, _Coast, _MainTex, _Biome, _Variation);
            }
            ENDCG
        }
    }
}
