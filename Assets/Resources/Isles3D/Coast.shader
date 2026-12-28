Shader "Isles/Coast" {
Properties { _Sea("Water",Float)=0 }
SubShader { Tags {"RenderPipeline"="UniversalPipeline"}
Pass {
Cull Off
HLSLPROGRAM
#pragma vertex vert
#pragma fragment frag
#pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
#pragma multi_compile_fragment _ _SHADOWS_SOFT
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
struct V {float4 pos:SV_POSITION; float3 w:TEXCOORD0; float3 n:TEXCOORD1; float4 tint:COLOR;};
float4 _Lanterns[12];
int _LampCount;
float _Sea,_Night,_Detail,_Speed;
float4 _Region;
sampler2D _Vision;
V vert(float3 pos:POSITION,float3 n:NORMAL,float4 tint:COLOR){
 V o;o.w=TransformObjectToWorld(pos);o.tint=tint;
 if(_Sea>2.5)o.tint.xy=pos.xz;
 else if(_Sea>1.5)o.w.x+=.028*tint.a*sin(o.w.x*2+o.w.z*3+_Time.y*2.6);
 o.pos=TransformWorldToHClip(o.w);o.n=TransformObjectToWorldNormal(n);return o;
}
float hash(float2 p){float3 q=frac(p.xyx*float3(.1031,.103,.0973));q+=dot(q,q.yzx+33.33);return frac((q.x+q.y)*q.z);}
float noise(float2 p){
 float2 a=floor(p),b=frac(p);b=b*b*(3-2*b);
 return lerp(lerp(hash(a),hash(a+float2(1,0)),b.x),lerp(hash(a+float2(0,1)),hash(a+1),b.x),b.y);
}
float4 frag(V i):SV_Target{
 float2 p=i.w.xz;
 float2 uv=(p-_Region.xy)/_Region.zw;
 float4 field=tex2D(_Vision,uv);
 float t=_Time.y*.33;
 float large=noise(p*.21);
 float mid=noise(p*1.17);
 float footprint=max(length(ddx(p)),length(ddy(p)));
 float fine=lerp(noise(float2(p.x+p.y*.55,p.y-p.x*.55)*5.5),.5,smoothstep(.08,.27,footprint));
 float grain=lerp(noise(float2(p.x-p.y*.68,p.y+p.x*.68)*27),.5,smoothstep(.016,.085,footprint));
 float variation=.42*large+.29*mid+.19*fine+.10*grain;
 float3 fog=lerp(float3(.014,.036,.082),float3(.036,.073,.135),noise(.074*p+.18*large));
 float visible=field.r;
 // Blur the tile mask across cell corners and break up the tideline in world units.
 float2 d=.54/_Region.zw;
 float bank=.4*field.b+.15*(tex2D(_Vision,uv+d).b+tex2D(_Vision,uv-d).b+
        tex2D(_Vision,uv+float2(d.x,-d.y)).b+tex2D(_Vision,uv+float2(-d.x,d.y)).b);
 float interior=smoothstep(.89,.995,bank);
 bank+=(1-interior)*(.145*(mid-.5)+.063*(fine-.5));
 float3 c;
 if(_Sea>1.5&&_Sea<2.5){
    clip(min(field.r-.2,.18-field.a));
    c=i.tint.rgb;
 }else if(bank<.47||_Sea>2.5){
    float2 q=p*float2(1.05,4.6)+large*3;
    float waves=noise(q+float2(t,t*.56));
    if(_Detail>.5) waves=.57*waves+.43*noise(q*1.61+float2(-t,t*.7));
    float shoal=saturate(.89*field.g+.18*bank+.4*(large-.5)+.08*(mid-.5));
    c=lerp(float3(.008,.066,.175),float3(.008,.29,.45),smoothstep(.0,.54,shoal));
    c=lerp(c,float3(.026,.64,.65),smoothstep(.38,.93,shoal));
    c=lerp(c,float3(.37,.84,.72),smoothstep(.09,.47,bank));
    c*=.93+.18*waves;
    c+=.14*smoothstep(.76,.97,waves)*smoothstep(.2,.62,mid);
    float crest=bank+.036*sin(5*t+large*20)+.056*(waves-.5);
    float foam=smoothstep(.38,.46,crest)+.58*(1-smoothstep(.007,.036,abs(crest-.22)))*smoothstep(.24,.63,fine);
    c=lerp(c,float3(.86,1,.97),saturate(foam));
 if(_Sea>2.5){
    // Same water shading as the sea below. Only draw the narrow strip around the hull.
    clip(min(.45-bank,field.r-.55));
    float aft=i.tint.y+.5;
    float side=abs(i.tint.x);
    float ripple=noise(float2(side*21,aft*32-t*5)+mid);
    float edge=side-.405*aft-.032*(ripple-.5);
    float bow=1-smoothstep(.008,.045,abs(edge));
    float churn=(1-smoothstep(.01,.115,side))*smoothstep(.42,.56,aft);
    float spray=saturate(bow+.8*churn)*smoothstep(0,.12,aft)*(1-smoothstep(.35,1,aft));
    clip(spray-.01);
    c=lerp(c,float3(.83,1,.98),saturate(_Speed*spray*(.24+1.1*ripple)));
    }
 }else{
    float3 sand=lerp(float3(.62,.35,.15),float3(1,.83,.49),smoothstep(.45,.83,bank));
    sand*=.8+.24*mid+.18*grain;
    float lush=smoothstep(.21,.79,variation);
    float3 grass=lerp(float3(.038,.19,.076),float3(.36,.60,.115),lush);
    grass*=.79+.21*fine+.19*grain;
    float meadow=smoothstep(.73,.982,bank+(1-interior)*(.29*(variation-.5)+.12*(fine-.5)+.17*(i.w.y-.28)));
    c=lerp(sand,grass,meadow);
    float cliff=smoothstep(.21,.57,1-i.n.y+i.w.y*.12+.14*(mid-.5));
    c=lerp(c,lerp(float3(.18,.13,.12),float3(.51,.42,.31),fine),cliff);
    float yard=smoothstep(.26,.88,field.a+.24*(fine-.5));
    c=lerp(c,float3(.49,.295,.13)*(.66+grain*.47+mid*.23),yard);
    c*=1-.39*field.a;
    c*=.58+.52*saturate(dot(i.n,normalize(float3(-.6,1,-.4))));
 }
 float4 shadowCoord=TransformWorldToShadowCoord(i.w);
 float shade=MainLightRealtimeShadow(shadowCoord);
 c*=lerp(float3(.45,.56,.67),float3(1,1,1),shade);
 c*=lerp(float3(1,1,1),float3(.17,.28,.54),_Night);
 if(_Night>.03){
    for(int k=0;k<_LampCount;k++){
        float2 dist=p-_Lanterns[k].xz;
        float pool=saturate(1-dot(dist,dist)*.43);
        c+=float3(.59,.22,.036)*pool*pool*_Night*(.96+.04*sin(t*13+k));
    }
 }
 return float4(lerp(fog*(1-.48*_Night),c,visible),1);
}
ENDHLSL
}
}
}
