Shader "Isles/Markers" {
Properties {
 _Depth("Write depth",Float)=1
 _Ring("Ground ring",Float)=0
}
SubShader {
 Tags { "RenderPipeline"="UniversalPipeline" }
 Pass {
  Cull Off
  ZWrite [_Depth]
  Blend SrcAlpha OneMinusSrcAlpha
  HLSLPROGRAM
  #pragma vertex vert
  #pragma fragment frag
  #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
  CBUFFER_START(UnityPerMaterial)
   float _Ring;
  CBUFFER_END
  struct V {float4 pos:SV_POSITION; float2 uv:TEXCOORD0; half4 col:COLOR;};
  V vert(float3 p:POSITION,float2 uv:TEXCOORD0,half4 col:COLOR){
    V o;
    o.pos=TransformObjectToHClip(p);
    o.uv=uv;o.col=col;
    return o;
  }
  half4 frag(V i):SV_Target{
    if(_Ring>.5){
      float r=length(i.uv);
      float halfPixel=clamp(.5*fwidth(r),.001,.3);
      i.col.a*=saturate((.14-abs(r-.86))/(2*halfPixel)+.5);
    }
    return i.col;
  }
  ENDHLSL
 }
}
}
