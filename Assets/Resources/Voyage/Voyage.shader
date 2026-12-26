Shader "Isles/Voyage" {
Properties {
    coast ("Harbor", 2D) = "black" {}
    brig ("Ship", 2D) = "black" {}
    palm ("Foreground", 2D) = "black" {}
    room ("Interior", 2D) = "black" {}
    tableTop ("Table", 2D) = "black" {}
    localGround ("Local terrain", 2D) = "white" {}
    localCoast ("Local shoreline", 2D) = "black" {}
    ocean ("Sea", 2D) = "black" {}
    Sailor0 ("Captain", 2D) = "black" {}
    Sailor1 ("Red", 2D) = "black" {}
    Sailor2 ("Yellow", 2D) = "black" {}
    Sailor3 ("Purple", 2D) = "black" {}
}
SubShader { Pass {
Cull Off ZWrite Off ZTest Always
CGPROGRAM
#pragma vertex vert_img
#pragma fragment frag
#pragma target 4.0
#include "UnityCG.cginc"
#include "Assets/Scenes/Shaders/IslandSurface.cginc"
sampler2D localGround,localCoast;
float4 terrainData,homeData;
float2 cameraScale;
sampler2D coast,brig,palm,room,tableTop,ocean,Sailor0,Sailor1,Sailor2,Sailor3;
float clockTime,travel,elapsed,zoom,shade,inside,chartScale,chartAge;
float2 drift,marker;
float4 crew[8],motion[8];
float ease(float x){x=saturate(x);return x*x*(3-2*x);}
float2 turn(float2 p,float a){return float2(p.x*cos(a)+p.y*sin(a),p.y*cos(a)-p.x*sin(a));}
bool within(float2 p){return all(p>=0)&&all(p<=1);}
float4 picture(sampler2D tex,float2 uv){
    if(!within(uv)) return 0;
    return tex2Dlod(tex,float4(uv.x,1-uv.y,0,0));
}
void paint(inout float3 col,sampler2D tex,float2 uv,float alpha){
    float4 ink=picture(tex,uv);
    col=lerp(col,ink.rgb,ink.a*alpha);
}
void glow(inout float3 c,float2 p,float r,float a){
    c=lerp(c,float3(1,.68,.19),a*pow(saturate(1-length(p)/r),2.1));
}
// Small painted glints in the water and dust in the lamplight.
float fleck(float2 p, float2 cell, float2 radius, float t){
    float2 tile=floor(p/cell);
    float h=frac(sin(dot(tile,float2(17.31,73.75)))*4375.52);
    float2 offset=.5+.4*sin(float2(h*201+t*.32,h*73+t*.21));
    float2 q=(frac(p/cell)-offset)*cell/radius;
    return saturate(1-dot(q,q))*(.5+.5*sin(t+h*67));
}
void ship(inout float3 c,float2 p,float w,float t){
    float2 q=turn(p/w-float2(0,.009*sin(t*1.9)),.024*sin(t*1.6));
    if(q.y>=0)paint(c,brig,float2(q.x+.5-.03*sin(q.y*100+t*3),.915-q.y*2.2),.38*saturate(1-q.y/.36));
    paint(c,brig,q+float2(.5,.92),1);
}
float3 harbor(float2 p,float t){
    float2 q=p;
    if(p.y<390&&p.x>496&&p.x<1184) q.x-=(1-ease(travel*3))*(12*sin(t*.085)+drift.x)*sin(p.y*.008055);
    if(p.y>550&&p.x>max(420+.78*(p.y-550),570+2.18*(p.y-742))&&p.x<1010+4.92*(p.y-550)){
        float j=p.y-549,s=7*(.22+j/351);
        q+=s*float2(-sin(j*.14+t*1.6)-sin(j*.05-t),.29*sin(j*.1+t));
    }
    float3 c=picture(coast,q/float2(1600,900)).rgb;
    if(travel>.4)return c;
    if(p.y>555&&p.y<870&&abs(p.x-930)<30+(p.y-555)*.48)
        c=lerp(c,float3(1,.95,.48),fleck(p,float2(14,6),float2(6,1.4),t*2)*.7);
    glow(c,p-float2(1420,110),85,.55+.4*sin(t*2));
    ship(c,p-float2(770+145*sin(t*.035)+drift.x,669+10*sin(t*.08)),247,t);
    ship(c,p-float2(556+73*sin(t*.061),580),60,t);
    paint(c,palm,1+turn(p-float2(1640,945)-drift*2,.026*sin(t*1.2))/float2(540,304),1);
    if(p.y<330&&p.x>420&&p.x<1200){
        for(int i=0;i<6;i++){
            float2 b=p-float2(1200-fmod(t+4,32)*53+i*22,255+sin(i*31.)*34+20*sin(t*.55+i));
            float u=abs(b.x)*.1;
            if(u<1&&abs(b.y-lerp(2,sin(t*5+i)*6,u)+10*u*(1-u))<1)c*=.16;
        }
    }
    return c;
}
void sailor(inout float3 c,float2 p,int i){
    float4 a=crew[i],m=motion[i];
    float2 uv=turn(p-a.xy,m.x)/a.z*float2(.859375,.859375/m.y)+float2(.5,.9453125);
    if(!within(uv))return;
    uv=(uv+float2(fmod(a.w,8),floor(a.w/8)))/8;
    if(m.z==0)paint(c,Sailor0,uv,1);
    else if(m.z==1)paint(c,Sailor1,uv,1);
    else if(m.z==2)paint(c,Sailor2,uv,1);
    else paint(c,Sailor3,uv,1);
}
void chart(inout float3 c,float2 p,float t){
    float u=ease((elapsed-.55)/2.7),live=ease((zoom-.13)/.74);
    if(u<=0)return;
    float2 d=abs(p);
    if(d.x<400*u+700*live&&d.y<216+500*live){
        c=float3(.80,.56,.26);
        if(d.x<391&&d.y<207){
            c=float3(.228,.43,.435);
            if(any(fmod(d,50)<1))c*=.75;
            for(int i=0;i<2;i++)paint(c,brig,(p-float2(-165+fmod(t*21+i*155,300),-36+i*35))/34,1-live);
        }
        float2 water=p;
        water.x+=1.6*sin(p.y*.36+t)+.8*sin(p.y*.8-t);
        paint(c,ocean,water/float2(1280,720)+.5,live);
        c=lerp(c,float3(1,.94,.63),.45*fleck(p,float2(38,30),float2(4,1),t));
        // No world atlas. Only the local terrain material and its signed coast are bound.
        if(chartAge>0){
            float2 offset=(p-marker)*float2(1,-1)/chartScale;
            float2 uv=offset/terrainData.zw+.5;
            if(within(uv)){
                float4 ink=IslandSurface(homeData.xy+offset,uv,localCoast,localGround,terrainData.x,terrainData.y);
                float gray=dot(ink.rgb,float3(.3,.59,.11));
                c=lerp(c,lerp(gray*float3(1.3,1,.6),ink.rgb,live),ink.a*ease(chartAge/1.2));
            }
        }
    }
    float edge=abs(d.x-400*u);
    if(edge<11&&d.y<226)c=lerp(c,edge<5?float3(1,.72,.36):float3(.42,.14,.036),1-ease(zoom*3));
}
float3 interior(float2 p,float t){
    float2 q=p;
    if(p.y>413&&p.y<504&&((p.x>884&&p.x<1094)||(p.x>1278&&p.x<1404)))q.x+=2*sin(p.y*.15+t);
    float3 c=picture(room,q/float2(1600,900)).rgb;
    glow(c,p-float2(720,108),120,.44+.06*sin(t*8));
    glow(c,p-float2(1465,150),120,.44+.06*sin(t*8+3));
    glow(c,p-float2(1200,360),120,.44+.06*sin(t*8+1));
    glow(c,p-float2(370,360),120,.44+.06*sin(t*8+2));
    if(p.y<650)c=lerp(c,float3(1,.68,.19),.8*fleck(p,float2(155,122),float2(3,3),t));
    c=lerp(c,float3(.011,.004,.004),.82*ease(elapsed/5));
    float up=ease((elapsed-1)/4);
    float2 magnification=pow(max(cameraScale/chartScale,.001),zoom);
    q=(p-lerp(float2(1080,649),float2(800,450),up))/magnification
        +(marker+homeData.zw*chartScale)*zoom;
    [loop] for(int i=0;i<8;i++)if(crew[i].z>0)sailor(c,q,i);
    q.y/=lerp(.53,1.,up);
    float2 uv=q/float2(960,600)+.5;
    if(up<1&&q.y>0)for(int j=38;j>0;j-=5)paint(c,tableTop,uv-float2(0,j*(1-up)/600),1);
    paint(c,tableTop,uv,1);
    paint(c,brig,(q+float2(65,115))/float2(130,145),1-ease(elapsed/.85));
    chart(c,q,t);
    return c;
}
float4 frag(v2f_img input):SV_Target{
    float t=clockTime,pan=ease(travel/.76);
    float2 p=float2(input.uv.x,1-input.uv.y)*float2(1600,900);
    float2 window=float2(1454.54545,428.48),center=float2(800,450);
    float2 delta=p-center-((window-center)*1.035+drift+float2(6*sin(t*.15),4*cos(t*.23)))*(1-pan);
    float lens=(5.8*pan+exp(5.43*ease((travel-.23)/.77)))*1.035;
    float3 c=0;
    if(travel<.87)c=harbor(window+delta/lens,t);
    if(travel>.18){
        float open=ease((travel-.18)/.36),w=lens*11;
        float2 edge=abs(delta)/w;
        if(length(max(edge-float2(.45,1.10),0))<.15)c=lerp(c,lerp(float3(.03,.006,.003),float3(.43,.11,.027),ease((edge.x-.50)/.10)),open);
        if(length(max(edge-float2(.36,.996),0))<.14){
            float s=.27+.73*ease((travel-.32)/.386)+.025*ease((travel-.7)/.3);
            c=lerp(c,interior(center+delta/s,t),open);
        }
        glow(c,delta,min(1300.,w*2),.48*open*(1-ease((travel-.55)/.32)));
    }
    float x=input.uv.x;
    float dark=inside>0?.96-.11*saturate(x/.28)-.85*saturate((x-.28)/.14):.68-.24*saturate(x/.24)-.44*saturate((x-.24)/.2);
    c=lerp(c,inside>0?float3(.006,.005,.009):float3(.001,.008,.018),shade*(1-pow(1-saturate(dark),2.2)));
    return float4(c,1);
}
ENDCG
} }
}
