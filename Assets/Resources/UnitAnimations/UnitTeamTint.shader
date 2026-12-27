Shader "Isles of Wealth/Unit Team Tint"
{
    Properties
    {
        [PerRendererData] _MainTex ("Sprite Texture", 2D) = "white" {}
        [PerRendererData] _TeamMask ("Team Mask", 2D) = "black" {}
        [PerRendererData] _TeamColor ("Team Color", Color) = (1,1,1,1)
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
                half shade = 0.48 + dot(sprite.rgb, half3(0.2126, 0.7152, 0.0722));
                sprite.rgb = lerp(sprite.rgb, saturate(_TeamColor.rgb * shade), mask);
                return sprite * input.color;
            }
            ENDHLSL
        }
    }
}
