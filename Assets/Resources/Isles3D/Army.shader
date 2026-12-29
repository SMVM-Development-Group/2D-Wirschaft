Shader "Isles/Army" {
 Properties {
  _MainTex("Atlas",2D)="white"{}
  _TeamMask("Team",2D)="black"{}
 }
 SubShader {
  Tags { "RenderPipeline"="UniversalPipeline" "Queue"="AlphaTest+10" "RenderType"="TransparentCutout" }
  Pass {
   Cull Off
   ZWrite On
   Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
   HLSLPROGRAM
   #pragma vertex vert
   #pragma fragment frag
   #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
   TEXTURE2D(_MainTex);
   SAMPLER(sampler_MainTex);
   TEXTURE2D(_TeamMask);
   SAMPLER(sampler_TeamMask);
   struct V {float4 pos:SV_POSITION; float2 uv:TEXCOORD0; half3 team:TEXCOORD1; half4 tint:COLOR;};
   V vert(float3 anchor:POSITION,float2 uv:TEXCOORD0,float2 corner:TEXCOORD1,float4 team:TEXCOORD2,half4 tint:COLOR){
     V o;
     float3 pos=TransformWorldToView(TransformObjectToWorld(anchor));
     pos.xy+=corner;
     o.pos=mul(UNITY_MATRIX_P,float4(pos,1));
     o.uv=uv;
     o.team=team.rgb;
     o.tint=tint;
     return o;
   }
   half4 frag(V i):SV_Target{
     half4 c=SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,i.uv);
     clip(c.a*i.tint.a-.02);
     half mask=SAMPLE_TEXTURE2D(_TeamMask,sampler_TeamMask,i.uv).r;
     half shade=.48+dot(c.rgb,half3(.2126,.7152,.0722));
     c.rgb=lerp(c.rgb,saturate(i.team*shade),mask);
     return c*i.tint;
   }
   ENDHLSL
  }
 }
}
