Shader "Isles/Coast" {
Properties { _Sea("Water",Float)=0 }
SubShader { Tags {"RenderPipeline"="UniversalPipeline"}
Pass {
Cull Off
HLSLPROGRAM
#pragma vertex vert
#pragma fragment frag
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
struct V {float4 pos:SV_POSITION; float3 w:TEXCOORD0; float3 n:TEXCOORD1;};
float _Sea,_Night,_Detail;
float4 _Region;
sampler2D _Vision;
V vert(float3 pos:POSITION,float3 n:NORMAL){
 V o;o.w=TransformObjectToWorld(pos);o.pos=TransformWorldToHClip(o.w);o.n=TransformObjectToWorldNormal(n);return o;
}
float hash(float2 p){float3 q=frac(p.xyx*float3(.1031,.103,.0973));q+=dot(q,q.yzx+33.33);return frac((q.x+q.y)*q.z);}
float noise(float2 p){
 float2 a=floor(p),b=frac(p);b=b*b*(3-2*b);
 return lerp(lerp(hash(a),hash(a+float2(1,0)),b.x),lerp(hash(a+float2(0,1)),hash(a+1),b.x),b.y);
}
float4 frag(V i):SV_Target{
 float2 p=i.w.xz;
 float2 uv=(p-_Region.xy)/_Region.zw;
 float3 field=tex2D(_Vision,uv).rgb;
 float h=i.w.y;
 float grain=noise(p*3)*.65+noise(p*15)*.35;
 float patch=noise(p*.54);
 float3 grass=lerp(float3(.09,.35,.07),float3(.42,.68,.12),patch);
 float3 c=lerp(float3(.87,.64,.32),grass,smoothstep(.11,.35,h+.21*(grain-.5)));
 c=lerp(c,float3(.51,.43,.35),smoothstep(.26,.65,1-i.n.y+h*.15));
 c*=.64+.42*saturate(dot(i.n,normalize(float3(-.6,1,-.4))))+.08*grain;
 if(_Sea>.5){
 float t=_Time.y*.38;
 float2 q=p*float2(1.9,5.6)+2*patch;
 float w=noise(q+float2(t,t));
 if(_Detail>.5)w=.54*w+.46*noise(q*1.6+float2(-t,t*.7));
 float depth=saturate(field.g+.22*(patch-.5));
 c=lerp(float3(.012,.14,.29),float3(.018,.58,.57),depth);
 c+=.055*(w-.5)+.22*smoothstep(.79,.94,w);
 c+=.46*smoothstep(.35,.52,field.b+.24*(w-.5));
 }
 return float4(lerp(float3(.014,.032,.066),c*lerp(float3(1,1,1),float3(.2,.34,.58),_Night),field.r),1);
}
ENDHLSL
}
}
}
