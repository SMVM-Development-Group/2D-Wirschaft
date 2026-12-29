Shader "Isles/Coast" {
Properties { _Sea("Water",Float)=0 }
SubShader { Tags {"RenderPipeline"="UniversalPipeline"}
Pass {
Cull Off
HLSLPROGRAM
#pragma vertex vert
#pragma fragment frag
#if defined(SHADER_API_D3D11) && !defined(SHADER_API_XBOXONE)
#pragma multi_compile_local_fragment _ ISLES_DXR
#pragma require inlineraytracing : ISLES_DXR
#endif
#pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
#pragma multi_compile_fragment _ _SHADOWS_SOFT
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
struct V {float4 pos:SV_POSITION; float3 w:TEXCOORD0; float3 n:TEXCOORD1; float4 tint:COLOR;};
float4 _Lanterns[12];
int _LampCount;
float _Sea,_Night,_Detail,_Speed,_Lite;
float4 _Region;
sampler2D _Vision,_Fields,_Sight;
V vert(float3 pos:POSITION,float3 n:NORMAL,float4 tint:COLOR){
 V o;o.w=TransformObjectToWorld(pos);o.tint=tint;
 if(_Sea>2.5)o.tint.xy=pos.xz;
 else if(_Sea>1.5){
    float gust=sin(dot(o.w.xz,float2(1.7,.76))-_Time.y*2.15);
    float bend=gust+.34*sin(o.w.z*4.3+o.w.x*3.1-_Time.y*3.4);
    o.w.xz+=float2(.061,.026)*tint.a*bend;
    o.tint.rgb*=1+.105*gust*tint.a;
 }
 o.pos=TransformWorldToHClip(o.w);o.n=TransformObjectToWorldNormal(n);return o;
}
float hash(float2 p){float3 q=frac(p.xyx*float3(.1031,.103,.0973));q+=dot(q,q.yzx+33.33);return frac((q.x+q.y)*q.z);}
float noise(float2 p){
 float2 a=floor(p),b=frac(p);b=b*b*(3-2*b);
 return lerp(lerp(hash(a),hash(a+float2(1,0)),b.x),lerp(hash(a+float2(0,1)),hash(a+1),b.x),b.y);
}
#if defined(ISLES_DXR)
RaytracingAccelerationStructure _IslesScene;
float traceCoast(float3 origin,float3 dir,float distanceLimit,out float3 tint){
    RayDesc ray;
    ray.Origin=origin; ray.Direction=normalize(dir); ray.TMin=.015; ray.TMax=distanceLimit;
    RayQuery<RAY_FLAG_FORCE_OPAQUE> query;
    query.TraceRayInline(_IslesScene,RAY_FLAG_NONE,255,ray);
    while(query.Proceed()){}
    tint=0;
    if(query.CommittedStatus()!=COMMITTED_TRIANGLE_HIT)return 0;
    uint id=query.CommittedInstanceID();
    tint=float3(id&255u,(id>>8)&255u,(id>>16)&255u)/255.;
    return 1-saturate(query.CommittedRayT()/distanceLimit);
}
#endif
float4 frag(V i):SV_Target{
 float2 p=i.w.xz;
 float2 uv=(p-_Region.xy)/_Region.zw;
 float4 field=tex2D(_Vision,uv);
 field.r=tex2D(_Sight,uv).r;
 float footprint=max(length(ddx(p)),length(ddy(p)));
 if(field.r==0&&_Sea<1.5){
    float3 mist=lerp(float3(.014,.036,.082),float3(.036,.073,.135),noise(.074*p+.18*noise(p*.21)));
    return float4(mist*(1-.48*_Night),1);
 }
 if(_Sea>1.5&&_Sea<2.5){
    clip(min(field.r-.2,.24-field.a));
    float light=MainLightRealtimeShadow(TransformWorldToShadowCoord(i.w));
    float3 leaf=i.tint.rgb*lerp(float3(.45,.56,.67),float3(1,1,1),light);
    leaf=lerp(float3(.024,.055,.1),leaf,field.r);
    return float4(leaf*lerp(float3(1,1,1),float3(.17,.28,.54),_Night),1);
 }
 float t=_Time.y*.33;
 float large=noise(p*.21);
 float3 fog=lerp(float3(.014,.036,.082),float3(.036,.073,.135),noise(.074*p+.18*large));
 // Beyond the shallow-water fringe, Low uses two moving wave layers.
 // Disturbed water, shoals, the surf and the ship wake retain their shoreline path.
 if(_Lite>.5&&_Sea>.5&&_Sea<1.5&&field.g==0&&field.b==0){
    float2 q=float2(p.x+.32*p.y,p.y-.32*p.x);
    float swell=noise(q*float2(.36,.92)+float2(-.52*t,t));
    float roll=noise(q*float2(.89,3.8)+float2(t,.95*t)+1.85*swell);
    float shoal=saturate(.4*(large-.5));
    float3 deep=lerp(float3(.005,.047,.155),float3(.006,.245,.436),smoothstep(.0,.54,shoal));
    deep*=.77+.38*(.7*roll+.3*swell)+.14*(swell-.5);
    deep+=float3(.18,.31,.39)*smoothstep(.85,.98,roll)*(1-.78*_Night)*(1-.55*smoothstep(.04,.18,footprint));
    deep*=lerp(float3(1,1,1),float3(.17,.28,.54),_Night);
    return float4(lerp(fog*(1-.48*_Night),deep,field.r),1);
 }
 float mid=noise(p*1.17);
 float fine=lerp(noise(float2(p.x+p.y*.55,p.y-p.x*.55)*5.5),.5,smoothstep(.08,.27,footprint));
 float visible=field.r;
 // Blur the tile mask across cell corners and break up the tideline in world units.
 float2 d=.54/_Region.zw;
 float bank=.4*field.b+.15*(tex2D(_Vision,uv+d).b+tex2D(_Vision,uv-d).b+
        tex2D(_Vision,uv+float2(d.x,-d.y)).b+tex2D(_Vision,uv+float2(-d.x,d.y)).b);
 float interior=smoothstep(.89,.995,bank);
 bank+=(1-interior)*(.145*(mid-.5)+.063*(fine-.5));
 float3 c;
 if(bank<.47||_Sea>2.5){
    float2 q=float2(p.x+.32*p.y,p.y-.32*p.x);
    float swell=noise(q*float2(.36,.92)+float2(-.52*t,t));
    float roll=noise(q*float2(.89,3.8)+float2(t,.95*t)+1.85*swell);
    float chop=noise(float2(q.x*1.68+q.y,q.y*6.8)+float2(-t,1.35*t)+roll);
    float waves=.52*roll+.32*chop+.16*swell;
    float shoal=saturate(.89*field.g+.18*bank+.4*(large-.5)+.08*(mid-.5));
    c=lerp(float3(.005,.047,.155),float3(.006,.245,.436),smoothstep(.0,.54,shoal));
    c=lerp(c,float3(.014,.61,.596),smoothstep(.38,.93,shoal));
    c=lerp(c,float3(.37,.84,.72),smoothstep(.09,.47,bank));
    c*=.77+.38*waves+.14*(swell-.5);
    float glint=smoothstep(.67,.84,waves)*smoothstep(.36,.73,chop);
    c+=float3(.32,.54,.67)*glint*(1-.78*_Night)*(1-.55*smoothstep(.04,.18,footprint));
    if(_Detail>.5){
        float caustic=abs(noise(q*2.4+.68*roll+t*.48)+noise(q*1.76-t*.34)-1);
        c+=float3(.055,.117,.082)*(1-smoothstep(.012,.094,caustic))*smoothstep(.48,.92,shoal);
    }
    float crest=bank+.049*sin(4*t+large*15)+.09*(waves-.5);
    float lace=1-smoothstep(.008,.046,abs(crest-.235+.038*chop));
    float foam=smoothstep(.35,.47,crest)+.79*lace*smoothstep(.22,.62,roll)+
        .27*smoothstep(.64,.77,chop)*smoothstep(.15,.43,bank);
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
    float grain=.5;
    if(footprint<.085)grain=lerp(noise(float2(p.x-p.y*.68,p.y+p.x*.68)*27),.5,smoothstep(.016,.085,footprint));
    float variation=.42*large+.29*mid+.19*fine+.10*grain;
    float3 sand=lerp(float3(.62,.35,.15),float3(1,.83,.49),smoothstep(.45,.83,bank));
    sand*=.8+.24*mid+.18*grain;
    float lush=smoothstep(.16,.84,.64*large+.24*mid+.12*fine);
    float3 grass=lerp(float3(.043,.225,.101),float3(.267,.509,.097),lush);
    float strokes=noise(float2(p.x*11-p.y*4,p.y*4.4+p.x)+mid);
    grass*=.88+.12*fine+.12*grain+.27*(strokes-.5)*(1-smoothstep(.04,.17,footprint));
    grass+=float3(.034,.024,.002)*smoothstep(.54,.77,variation);
    float meadow=smoothstep(.73,.982,bank+(1-interior)*(.29*(variation-.5)+.12*(fine-.5)+.17*(i.w.y-.28)));
    c=lerp(sand,grass,meadow);
    float cliff=smoothstep(.21,.57,1-i.n.y+i.w.y*.12+.14*(mid-.5));
    c=lerp(c,lerp(float3(.18,.13,.12),float3(.51,.42,.31),fine),cliff);
    float crop=tex2D(_Fields,uv).r;
    c=lerp(c,float3(.48,.267,.045)*(.81+.34*fine),smoothstep(.1,.62,crop+.13*(fine-.5)));
    float yard=smoothstep(.26,.88,field.a+.24*(fine-.5));
    c=lerp(c,float3(.49,.295,.13)*(.66+grain*.47+mid*.23),yard);
    c*=1-.39*field.a;
    c*=.58+.52*saturate(dot(i.n,normalize(float3(-.6,1,-.4))));
 }
 float4 shadowCoord=TransformWorldToShadowCoord(i.w);
 float shade=MainLightRealtimeShadow(shadowCoord);
 #if defined(ISLES_DXR)
 float3 origin=i.w+float3(0,.026,0),tint;
 float3 sunDir=GetMainLight().direction;
 float ao=0,penumbra=0;
 [unroll] for(int j=0;j<8;j++){
    float a=2.39996*j;
    float2 disk=float2(cos(a),sin(a))*sqrt((j+.5)/8.);
    ao+=traceCoast(origin,float3(disk.x,sqrt(1-dot(disk,disk)),disk.y),1.85,tint);
    penumbra+=saturate(8*traceCoast(origin,sunDir+.045*float3(disk.x,0,disk.y),18,tint));
 }
 shade=min(shade,1-penumbra*.125);
 c*=1-.066*ao;
 if(_Sea>.5){
    float3 normal=normalize(float3(.12*(noise(p*3+t)-.5),1,.21*(noise(p*float2(2,7)-t)-.5)));
    float3 reflected=reflect(-GetWorldSpaceNormalizeViewDir(i.w),normal);
    float hit=traceCoast(origin,reflected,14,tint);
    float3 sky=lerp(float3(.73,.81,.95),float3(.12,.43,.84),saturate(reflected.y));
    c=lerp(c,lerp(sky,tint,hit),.13+.42*hit+.25*pow(1-saturate(reflected.y),3));
    c+=float3(1,.82,.49)*pow(saturate(dot(reflected,sunDir)),230)*1.8;
 }
 #endif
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
