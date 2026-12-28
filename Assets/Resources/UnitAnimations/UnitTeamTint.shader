Shader "Isles of Wealth/Unit Team Tint"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        _TeamMask ("Team Mask", 2D) = "black" {}
        _TeamColor ("Team Color", Color) = (1,1,1,1)
        [PerRendererData] _ArmorTint ("Armor Tint", Color) = (0,0,0,0)
        [PerRendererData] _RimGlow ("Rim Glow", Color) = (0,0,0,0)
    }

    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Cull Off
        ZWrite Off
        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #pragma multi_compile_instancing
            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/Core2D.hlsl"

            struct Attributes
            {
                COMMON_2D_INPUTS
                half4 color : COLOR;
            };

            struct Varyings
            {
                COMMON_2D_OUTPUTS
                half4 color : COLOR;
            };

            #include "Packages/com.unity.render-pipelines.universal/Shaders/2D/Include/2DCommon.hlsl"
            TEXTURE2D(_TeamMask);
            SAMPLER(sampler_TeamMask);
            float4 _MainTex_TexelSize;
            half4 _ArmorTint;
            half4 _RimGlow;
            CBUFFER_START(UnityPerMaterial)
                half4 _TeamColor;
            CBUFFER_END

            Varyings Vertex(Attributes input)
            {
                SetUpSpriteInstanceProperties();
                input.positionOS = UnityFlipSprite(input.positionOS, unity_SpriteProps.xy);
                Varyings output = CommonUnlitVertex(input);
                output.color = input.color * unity_SpriteColor;
                return output;
            }

            half4 Fragment(Varyings input) : SV_Target
            {
                half4 sprite = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
                half mask = SAMPLE_TEXTURE2D(_TeamMask, sampler_TeamMask, input.uv).r;
                half luma = dot(sprite.rgb, half3(0.2126, 0.7152, 0.0722));
                half shade = 0.48 + luma;
                sprite.rgb = lerp(sprite.rgb, saturate(_TeamColor.rgb * shade), mask);

                // Upgraded Soldier 2D War-Armor Hardening (preserves crisp ink outlines & team mask!)
                if (_ArmorTint.a > 0.001h && sprite.a > 0.1h)
                {
                    half nonInk = smoothstep(0.14h, 0.34h, luma);
                    half armorWeight = _ArmorTint.a * nonInk * (1.0h - mask * 0.55h);
                    half3 forged = saturate(sprite.rgb * lerp(half3(1,1,1), _ArmorTint.rgb * 1.45h + 0.10h, armorWeight));
                    // High-contrast battle-hardened sheen
                    forged = lerp(forged, pow(max(forged, 0.001h), 1.18h) * 1.12h, armorWeight * 0.65h);
                    sprite.rgb = forged;
                }

                // Upgraded Soldier 2D Elemental Silhouette Rim Glow (Stufe I -> II -> III!)
                if (_RimGlow.a > 0.001h)
                {
                    float2 stepUV = _MainTex_TexelSize.xy * 2.2;
                    half aL = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv + float2(-stepUV.x, 0)).a;
                    half aR = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv + float2( stepUV.x, 0)).a;
                    half aU = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv + float2(0,  stepUV.y)).a;
                    half aD = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv + float2(0, -stepUV.y)).a;
                    half neighborMax = max(max(aL, aR), max(aU, aD));
                    half neighborMin = min(min(aL, aR), min(aU, aD));

                    // Outer elemental halo + inner glowing armor edge
                    half outerEdge = saturate(neighborMax - sprite.a);
                    half innerEdge = sprite.a * saturate(1.0h - neighborMin);
                    half rim = saturate(outerEdge * 1.35h + innerEdge * 0.55h) * _RimGlow.a;
                    sprite.rgb = lerp(sprite.rgb, _RimGlow.rgb * 1.35h, rim);
                    sprite.a = max(sprite.a, outerEdge * _RimGlow.a * 0.88h);
                }

                return sprite * input.color;
            }
            ENDHLSL
        }
    }
}
