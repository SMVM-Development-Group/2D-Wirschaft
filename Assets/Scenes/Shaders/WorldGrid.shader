Shader "Custom/WorldGrid"
{
    Properties
    {
        [HideInInspector] _IslesNoise ("Mobile Noise", 2D) = "gray" {}
        _GridColor ("Grid Color", Color) = (0.85, 0.97, 1.0, 1)
        _BackgroundColor ("Background Color", Color) = (0.05, 0.52, 0.65, 1)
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
                float4 vertex : SV_POSITION;
            };

            fixed4 _GridColor;
            fixed4 _BackgroundColor;
            float _GridSpacing;
            float _LineThickness;
            float _Fade;
            half4 _DayLightTint;

            #if defined(ISLES_MOBILE_2D)
            sampler2D _IslesNoise;
            float vnoise(float2 p) { return tex2D(_IslesNoise, p / 32.0).g; }
            float fbm3(float2 p) { return tex2D(_IslesNoise, p / 32.0).r * 0.945; }
            float fbm4(float2 p) { return tex2D(_IslesNoise, p / 32.0).r * 0.9375; }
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

            float fbm3(float2 p)
            {
                float v = 0.0;
                float a = 0.54;
                float2x2 rot = float2x2(0.80, 0.60, -0.60, 0.80);
                v += a * vnoise(p); p = mul(rot, p) * 2.02 + float2(13.7, 5.9); a *= 0.50;
                v += a * vnoise(p); p = mul(rot, p) * 2.04 + float2(7.3, 19.1); a *= 0.50;
                v += a * vnoise(p);
                return v;
            }

            float fbm4(float2 p)
            {
                float v = 0.0;
                float a = 0.50;
                float2x2 rot = float2x2(0.80, 0.60, -0.60, 0.80);
                v += a * vnoise(p); p = mul(rot, p) * 2.03 + float2(11.1, 4.7); a *= 0.50;
                v += a * vnoise(p); p = mul(rot, p) * 2.01 + float2(3.9, 17.3); a *= 0.50;
                v += a * vnoise(p); p = mul(rot, p) * 2.05 + float2(21.4, 8.2); a *= 0.50;
                v += a * vnoise(p);
                return v;
            }

            #endif

            v2f vert (appdata v)
            {
                v2f o;
                o.vertex = UnityObjectToClipPos(v.vertex);
                float4 worldPos = mul(unity_ObjectToWorld, v.vertex);
                o.worldPos = worldPos.xy;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float t = _Time.y;
                float2 p = i.worldPos;
                float pxSize = max(0.001, fwidth(p.y));
                float nearView = 1.0 - smoothstep(0.05, 0.25, pxSize);
                float midView  = 1.0 - smoothstep(0.22, 0.80, pxSize);

                // Rotate into sweeping painterly diagonal ocean-current space (~14 deg)
                float2x2 flowRot = float2x2(0.970, -0.242, 0.242, 0.970);
                float2 fp = mul(flowRot, p);

                // Elongated painterly current strokes (long flowing turquoise/cobalt bands!)
                float2 flowUV = float2(fp.x * 0.026, fp.y * 0.056);
                float2 drift  = float2(t * 0.022, t * 0.010);

                // Painterly domain warp gives soft expressive brushstroke swirls
                float wx = fbm3(flowUV * 1.15 - drift * 0.55);
                float wy = fbm3(flowUV * 1.15 + float2(19.4, 8.7) + drift * 0.45);
                float2 warped = flowUV + drift + (float2(wx, wy) - 0.5) * 1.35;

                // Broad ocean depth & lagoon turquoise patches
                float currentFlow = fbm4(warped);
                float aquaPocket  = fbm3(float2(fp.x * 0.018, fp.y * 0.028) - drift * 0.35 + (wx - 0.5) * 0.85);
                float brushDetail = fbm3(warped * 2.6 - float2(t * 0.05, -t * 0.03));

                // Painterly color palette: vibrant sunlit Caribbean cobalt -> tropical turquoise -> bright aqua
                half3 deepCobalt = half3(0.018, 0.285, 0.465);
                half3 richMarine = half3(0.024, 0.425, 0.605);
                half3 tropicalTeal = half3(0.045, 0.610, 0.695);
                half3 brightAqua = half3(0.145, 0.785, 0.765);

                half3 sea = lerp(deepCobalt, richMarine, smoothstep(0.22, 0.62, currentFlow));
                sea = lerp(sea, tropicalTeal, smoothstep(0.45, 0.82, currentFlow * 0.65 + brushDetail * 0.35));
                sea = lerp(sea, brightAqua, smoothstep(0.56, 0.88, aquaPocket * 0.72 + brushDetail * 0.28) * 0.72);

                // Expressive sweeping white painterly wave-foam crests!
                float2 crestUV = float2(fp.x * 0.034, fp.y * 0.095) + float2(t * 0.038, -t * 0.018);
                float2 crestWarp = float2(
                    fbm3(crestUV * 1.4 + float2(4.2, 11.8)),
                    fbm3(crestUV * 1.4 + float2(27.1, 3.5))
                ) - 0.5;
                float crestNoise = fbm4(crestUV + crestWarp * 1.15);
                // Narrow organic foam ribbons with painterly feathered edges
                float ridge = 1.0 - abs(crestNoise * 2.0 - 1.0);
                float foamBreakup = fbm3(crestUV * 3.8 + crestWarp * 2.0 + float2(t * 0.06, 0.0));
                float foamMask = smoothstep(0.76, 0.94, ridge * (0.68 + 0.45 * foamBreakup));
                // Keep foam crests spaced naturally into distinct sweeping wave streaks
                float streakGate = smoothstep(0.46, 0.72, fbm3(float2(fp.x * 0.015, fp.y * 0.042) + drift * 0.6));
                float waveFoam = foamMask * streakGate;

                // Soft turquoise glow halo right behind each white foam crest
                float foamHalo = smoothstep(0.58, 0.86, ridge * (0.72 + 0.35 * foamBreakup)) * streakGate;
                sea = lerp(sea, half3(0.32, 0.82, 0.84), foamHalo * 0.36);

                // Crisp bright sunlit sea-foam whitecaps
                half3 foamCol = half3(0.93, 0.985, 0.995);
                sea = lerp(sea, foamCol, saturate(waveFoam * 0.92));

                // Fine close-up shimmering water ripples when zoomed in
                float2 ripUV = fp * float2(0.75, 1.35) + float2(t * 0.35, -t * 0.22) + (brushDetail - 0.5) * 1.2;
                float ripA = vnoise(ripUV);
                float ripB = vnoise(ripUV * 1.37 + float2(-t * 0.42, t * 0.31));
                float glint = smoothstep(0.72, 0.94, (ripA + ripB) * 0.5) * nearView;
                sea += glint * half3(0.18, 0.28, 0.30);
                sea += (brushDetail - 0.5) * 0.06 * midView;

                // Gentle, bright Day/Night atmospheric tint (never dark/creepy!)
                half3 dayTint = (_DayLightTint.r + _DayLightTint.g + _DayLightTint.b) > 0.01
                    ? lerp(half3(1, 1, 1), _DayLightTint.rgb, 0.38)
                    : half3(1, 1, 1);
                sea *= dayTint;

                // Subtle placement grid only when zoomed in very close
                float2 pos = p / max(0.01, _GridSpacing);
                float2 grid = abs(frac(pos) - 0.5) / max(0.0001, fwidth(pos));
                float lineVal = min(grid.x, grid.y);
                float gridAlpha = (1.0 - smoothstep(0.0, _LineThickness * 22.0, lineVal)) * _Fade * nearView * 0.14;

                sea = lerp(sea, _GridColor.rgb * dayTint, gridAlpha);
                return fixed4(sea, 1.0);
            }
            ENDCG
        }
    }
}
