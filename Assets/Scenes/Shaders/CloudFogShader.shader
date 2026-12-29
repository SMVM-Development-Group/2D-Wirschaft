Shader "Custom/CloudFogShader"
{
    Properties
    {
        [HideInInspector] _IslesNoise ("Mobile Noise", 2D) = "gray" {}
        _MainTex ("Cloud Texture (Unused Legacy)", 2D) = "white" {}
        _DetailTex ("Detail Texture (Unused Legacy)", 2D) = "white" {}
        _MaskTex ("Current Visibility Mask", 2D) = "white" {}
        _ExploredTex ("Explored Mask", 2D) = "black" {}
        _CloudColor ("Cloud Color", Color) = (0.94, 0.97, 0.99, 1)
        _ShroudColor ("Shroud Color", Color) = (0.28, 0.52, 0.66, 0.16)
        _Speed ("Speed", Float) = 0.035
        _Scale ("Scale", Float) = 15.0
        _MapSize ("Playable Map Size", Float) = 805.0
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
            #pragma multi_compile_local_fragment _ ISLES_MOBILE_2D
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float2 worldPos : TEXCOORD0;
                float2 uv : TEXCOORD1;
                float4 vertex : SV_POSITION;
            };

            sampler2D _MaskTex;
            sampler2D _ExploredTex;
            float4 _ExploredTex_TexelSize;

            // Bilinear taps approximate a five-texel Gaussian on each axis.
            float blurredExploration(float2 uv)
            {
                float2 d = _ExploredTex_TexelSize.xy * 1.333333;
                float2 x = float2(d.x, 0);
                float2 y = float2(0, d.y);
                float center = tex2D(_ExploredTex, uv).r;
                float sides = tex2D(_ExploredTex, uv + x).r + tex2D(_ExploredTex, uv - x).r
                            + tex2D(_ExploredTex, uv + y).r + tex2D(_ExploredTex, uv - y).r;
                float corners = tex2D(_ExploredTex, uv + x + y).r + tex2D(_ExploredTex, uv - x - y).r
                              + tex2D(_ExploredTex, uv + x - y).r + tex2D(_ExploredTex, uv - x + y).r;
                return (center * 4.0 + sides * 2.0 + corners) / 16.0;
            }
            fixed4 _CloudColor;
            fixed4 _ShroudColor;
            float _Speed;
            float _Scale;
            float _MapSize;
            half4 _DayLightTint;

            #if defined(ISLES_MOBILE_2D)
            sampler2D _IslesNoise;
            float vnoise(float2 p) { return tex2D(_IslesNoise, p / 32.0).g; }
            float fbmCloud(float2 p) { return tex2D(_IslesNoise, p / 32.0).r * 0.975; }
            #else
            float hash21(float2 p)
            {
                float3 q = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
                q += dot(q, q.yzx + 33.33);
                return frac((q.x + q.y) * q.z);
            }

            float vnoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                float2 u = f * f * (3.0 - 2.0 * f);
                float a = hash21(i);
                float b = hash21(i + float2(1.0, 0.0));
                float c = hash21(i + float2(0.0, 1.0));
                float d = hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
            }

            float fbmCloud(float2 p)
            {
                float v = 0.0;
                float a = 0.52;
                float2x2 rot = float2x2(0.80, 0.60, -0.60, 0.80);
                v += a * vnoise(p); p = mul(rot, p) * 2.02 + float2(17.3, 9.1); a *= 0.50;
                v += a * vnoise(p); p = mul(rot, p) * 2.04 + float2(5.7, 23.4); a *= 0.50;
                v += a * vnoise(p); p = mul(rot, p) * 2.01 + float2(13.1, 4.8); a *= 0.50;
                v += a * vnoise(p);
                return v;
            }

            #endif

            v2f vert (appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                float4 wp = mul(unity_ObjectToWorld, v.vertex);
                o.worldPos = wp.xy;
                o.uv = v.uv;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                // World-space mask lookup lets ONE seamless cloud sheet extend far past map borders
                float mapSpan = max(100.0, _MapSize);
                float2 mapUV = (i.worldPos / mapSpan) + 0.5;
                float inBounds = step(0.0, mapUV.x) * step(mapUV.x, 1.0) *
                                 step(0.0, mapUV.y) * step(mapUV.y, 1.0);

                float visible  = tex2D(_MaskTex, saturate(mapUV)).r * inBounds;
                float explored = blurredExploration(saturate(mapUV)) * inBounds;

                // Slowly drifting cloud layers
                float t = _Time.y * clamp(_Speed, 0.005, 0.045);
                float2 wind = float2(t * 0.36, t * 0.14);
                float2 wp = i.worldPos * 0.020;

                float warpX = fbmCloud(wp * 0.62 - wind * 0.40);
                float warpY = fbmCloud(wp * 0.62 + float2(31.7, 19.2) - wind * 0.30);
                float2 q = wp + wind + (float2(warpX, warpY) - 0.5) * 0.95;

                float body = fbmCloud(q);
                float puffs = vnoise(q * 2.6 - wind * 1.2);
                float sunSample = fbmCloud(q + float2(-0.20, 0.25));

                float density = smoothstep(0.24, 0.80, body * 0.78 + puffs * 0.22);
                float relief  = clamp((body - sunSample) * 1.45, -0.14, 0.22);

                // Blue-violet shadows and pale silver crests
                half3 dayTint = (_DayLightTint.r + _DayLightTint.g + _DayLightTint.b) > 0.01
                    ? lerp(half3(1, 1, 1), _DayLightTint.rgb, 0.42)
                    : half3(1, 1, 1);

                half3 mistBase   = half3(0.32, 0.39, 0.57) * dayTint;
                half3 cloudShade = half3(0.53, 0.64, 0.78) * dayTint;
                half3 cloudTop   = half3(0.82, 0.86, 0.95) * dayTint;

                half3 cloudRGB = lerp(mistBase, cloudShade, smoothstep(0.08, 0.54, density));
                cloudRGB = lerp(cloudRGB, cloudTop, smoothstep(0.46, 0.92, density));
                cloudRGB += relief * half3(0.15, 0.21, 0.22) * dayTint;

                fixed4 unexploredCol = fixed4(cloudRGB, 1.0);

                // Let nearby terrain show through the outer fringe, fading to opaque fog.
                float rim = explored * (1.0 - explored);
                float fringe = explored + (body - 0.5) * rim * 0.5;
                float edgeSoft = lerp(fringe, smoothstep(0.0, 0.94, fringe), 0.65);

                // Darken explored land and water outside current vision.
                fixed4 shroudCol = fixed4(half3(0.025, 0.045, 0.08) * dayTint, 0.32);

                fixed4 baseCloud = lerp(unexploredCol, shroudCol, saturate(edgeSoft));
                fixed4 finalCol  = lerp(baseCloud, fixed4(0, 0, 0, 0), saturate(visible));
                return finalCol;
            }
            ENDCG
        }
    }
}
