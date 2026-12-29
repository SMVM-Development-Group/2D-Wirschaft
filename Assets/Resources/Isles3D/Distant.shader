Shader "Isles/Distant" {
Properties { _MainTex("Atlas",2D)="white"{} }
SubShader {
 Tags { "RenderPipeline"="UniversalPipeline" "Queue"="AlphaTest" "RenderType"="TransparentCutout" }
 Pass {
  Cull Off
  HLSLPROGRAM
  #pragma vertex vert
  #pragma fragment frag
  #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
  TEXTURE2D(_MainTex);
  SAMPLER(sampler_MainTex);
  CBUFFER_START(UnityPerMaterial)
   float _Night;
  CBUFFER_END
  struct V {float4 pos:SV_POSITION; float2 uv:TEXCOORD0;};
  V vert(float3 anchor:POSITION,float2 uv:TEXCOORD0,float2 corner:TEXCOORD1){
    V o;
    float3 pos=TransformWorldToView(TransformObjectToWorld(anchor));
    pos.xy+=corner;
    o.pos=mul(UNITY_MATRIX_P,float4(pos,1));
    o.uv=uv;
    return o;
  }
  half4 frag(V i):SV_Target{
    half4 c=SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,i.uv);
    clip(c.a-.45);
    return half4(c.rgb*lerp(half3(1,1,1),half3(.17,.28,.54),_Night),1);
  }
  ENDHLSL
 }
}
}
