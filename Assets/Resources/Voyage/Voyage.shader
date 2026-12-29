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
    c=lerp(c,float3(1,.72,.24),a*pow(saturate(1-length(p)/r),2.0));
}
// Small painted glints in the water and golden dust motes in the lamplight.
float fleck(float2 p, float2 cell, float2 radius, float t){
    float2 tile=floor(p/cell);
    float h=frac(sin(dot(tile,float2(17.31,73.75)))*4375.52);
    float2 offset=.5+.4*sin(float2(h*201+t*.32,h*73+t*.21));
    float2 q=(frac(p/cell)-offset)*cell/radius;
    return saturate(1-dot(q,q))*(.5+.5*sin(t+h*67));
}
float4 _Holes[3],_Shot;
void damagedBrig(inout float3 c,float2 q,float t){
    float sink=_Shot.w;
    float split=ease((_Shot.y-.46)/1.8)*step(2.5,_Shot.x);
    if(q.y>=0)paint(c,brig,float2(q.x+.5-.03*sin(q.y*100+t*3),.915-q.y*2.2),.38*saturate(1-q.y/.36)*(1-split));
    if(q.y<.03+.009*sin(q.x*59+t*4)&&abs(q.x)<.85&&q.y>-1.2){
        // Each impact defines a jagged seam. Move the four sections independently.
        float3 cuts=float3(_Holes[0].x,_Holes[1].x,_Holes[2].x);
        float3 heights=float3(_Holes[0].y,_Holes[1].y,_Holes[2].y);
        [unroll] for(int j=0;j<4;j++){
            if(j>0 && split==0)break;
            float side=j-1.5;
            float2 part=turn(q-float2(side*.083*split,sink*1.36+split*.035*abs(side)),side*.29*split);
            float3 dy=part.y-heights;
            float3 seams=cuts+.023*sin(dy*28)+.009*sin(dy*101)+.07*dy*float3(-1,.35,1);
            float3 above=step(seams,part.xxx);
            if(split>0 && abs(dot(above,float3(1,1,1))-j)>.1)continue;
            float4 ink=picture(brig,part+float2(.5,.92));
            [unroll] for(int k=0;k<3;k++){
                if(k<_Shot.x){
                    float2 v=part-_Holes[k].xy;
                    float r=length(v)+.005*sin(v.x*350)*sin(v.y*420);
                    ink.rgb*=.13+.87*smoothstep(.03,.065,r);
                    ink.a*=smoothstep(.017,.026,r);
                }
            }
            c=lerp(c,ink.rgb,ink.a*(1-smoothstep(.005,.03,q.y)));
        }
    }
    if(_Shot.z>.5){
        float f=saturate(_Shot.y/.46);
        float2 ball=lerp(float2(.98,1.08),_Holes[min(2,(int)_Shot.x)].xy,f);
        ball.y-=1.65*f*(1-f);
        float2 v=(q-ball)/lerp(.072,.027,f);
        c=lerp(c,float3(.025,.028,.04)+.35*saturate(1-length(v+.36)),1-smoothstep(.88,1,length(v)));
    }else if(_Shot.x>.5){
        float age=_Shot.y-.46;
        float2 v=q-_Holes[max(0,(int)_Shot.x-1)].xy;
        glow(c,v,.28,2*saturate(1-age*4));
        v.y+=age*.21;
        c=lerp(c,float3(.56,.51,.42),.63*saturate(1-age)*saturate(1-length(v)/(.05+age*.24)));
    }
}
void ship(inout float3 c,float2 p,float w,float t){
    float2 q=turn(p/w-float2(0,.009*sin(t*1.9)),.024*sin(t*1.6));
    if(w>200 && (_Shot.x>0 || _Shot.z>0)){damagedBrig(c,q,t);return;}
    if(q.y>=0)paint(c,brig,float2(q.x+.5-.03*sin(q.y*100+t*3),.915-q.y*2.2),.38*saturate(1-q.y/.36));
    paint(c,brig,q+float2(.5,.92),1);
}
float leftShore(float y){
    // Exact piecewise contour along the dark foreground boulders of coast.png (1600x900 space)
    if(y<620) return lerp(445,536,saturate((y-550)/70));
    if(y<690) return lerp(536,578,saturate((y-620)/70));
    if(y<745) return lerp(578,722,saturate((y-690)/55));
    if(y<805) return lerp(722,808,saturate((y-745)/60));
    if(y<865) return lerp(808,926,saturate((y-805)/60));
    return lerp(926,938,saturate((y-865)/35));
}
float rightShore(float y){
    // Exact contour keeping the right harbor cliff, quay wall, and wooden piers rock-steady
    if(y<585) return lerp(1012,1155,saturate((y-550)/35));
    if(y<640) return lerp(1155,1230,saturate((y-585)/55));
    if(y<685) return lerp(1230,1395,saturate((y-640)/45));
    return lerp(1395,1630,saturate((y-685)/30));
}
float oceanMask(float2 p){
    float top=smoothstep(548,566,p.y);
    float left=smoothstep(0,46,p.x-leftShore(p.y));
    float right=smoothstep(0,38,rightShore(p.y)-p.x);
    return top*left*right;
}
float3 harbor(float2 p,float t){
    float2 q=p;
    if(p.y<390&&p.x>496&&p.x<1184) q.x-=(1-ease(travel*3))*(12*sin(t*.085)+drift.x)*sin(p.y*.008055);
    float3 baseCol=picture(coast,p/float2(1600,900)).rgb;
    float wMask=oceanMask(p);
    if(wMask>.001){
        // Extra pixel-level guard: dark foreground rocks/foliage on the left never warp
        float baseLuma=dot(baseCol,float3(.299,.587,.114));
        float rockSafe=p.x<960?smoothstep(.16,.28,baseLuma):1;
        float w=wMask*rockSafe;
        float j=max(0,p.y-549),s=6.2*(.22+j/351)*w;
        float2 disp=s*float2(-sin(j*.14+t*1.6)-.85*sin(j*.055-t*1.05),.26*sin(j*.105+t));
        float2 sampleP=p+disp;
        // Prevent displaced water samples from pulling dark rock pixels out into the sea
        float sampleMask=oceanMask(sampleP);
        q=lerp(p,sampleP,sampleMask);
    }
    float3 c=picture(coast,q/float2(1600,900)).rgb;
    if(wMask>.001&&p.x<960){
        float warpedLuma=dot(c,float3(.299,.587,.114));
        // If a wave trough ever grazed a boulder shadow, keep the original crisp shoreline pixel
        if(warpedLuma<.15) c=lerp(baseCol,c,smoothstep(.08,.15,warpedLuma));
    }
    if(travel>.4)return c;
    // Warm sunlit ocean glints masked cleanly to open water only
    if(wMask>.15&&p.y<885&&abs(p.x-935)<42+(p.y-555)*.56)
        c=lerp(c,float3(1,.95,.58),fleck(p,float2(14,6),float2(6,1.4),t*2.1)*.80*wMask);
    // Subtle animated coastal surf sheen right where waves meet the foreground rocks
    float surfEdge=smoothstep(0,22,p.x-leftShore(p.y))*(1-smoothstep(22,74,p.x-leftShore(p.y)))*smoothstep(575,650,p.y);
    if(surfEdge>.01){
        float foamPulse=.5+.5*sin(p.y*.09-t*2.4+sin(p.x*.04+t));
        c=lerp(c,float3(.88,.97,1),surfEdge*foamPulse*.14*fleck(p+float2(t*8,0),float2(24,12),float2(10,3),t*1.8));
    }
    // Warm sunset sun halo breathing gently
    glow(c,p-float2(936,468),235,.19+.05*sin(t*1.1));
    // Lighthouse lantern shimmer + soft sweeping sunset light beam
    float2 lhDelta=p-float2(1420,110);
    float lhDist=length(lhDelta);
    glow(c,lhDelta,104,.64+.36*sin(t*2.1));
    if(lhDelta.x<-6&&lhDist<520){
        float beamAngle=atan2(lhDelta.y,-lhDelta.x);
        float sweep=.08+.12*sin(t*.72);
        float beam=pow(saturate(1-abs(beamAngle-sweep)/.22),3.0)*saturate(1-lhDist/520);
        c=lerp(c,float3(1,.86,.45),beam*(.18+.06*sin(t*2.1)));
    }
    c=lerp(c,float3(1,.88,.54),.22*fleck(p+float2(0,t*14),float2(128,110),float2(2.6,2.6),t*1.3));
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
void paintCrispSailor(inout float3 col,sampler2D tex,float2 uv,float2 cellMin,float2 cellMax){
    if(!within(uv))return;
    // Unsharp mask strictly clamped inside the 1/8x1/8 sprite cell so adjacent frames never bleed
    float2 px=float2(1.0/2048.0,1.0/2048.0);
    float4 c0=tex2Dlod(tex,float4(uv.x,1-uv.y,0,0));
    float2 u1=clamp(uv+float2(px.x,0),cellMin,cellMax);
    float2 u2=clamp(uv-float2(px.x,0),cellMin,cellMax);
    float2 u3=clamp(uv+float2(0,px.y),cellMin,cellMax);
    float2 u4=clamp(uv-float2(0,px.y),cellMin,cellMax);
    float4 blur=(tex2Dlod(tex,float4(u1.x,1-u1.y,0,0))+tex2Dlod(tex,float4(u2.x,1-u2.y,0,0))+
                 tex2Dlod(tex,float4(u3.x,1-u3.y,0,0))+tex2Dlod(tex,float4(u4.x,1-u4.y,0,0)))*.25;
    float3 sharpRgb=saturate(c0.rgb+(c0.rgb-blur.rgb)*1.15);
    // Tighten alpha silhouette cleanly so hat & body edges look vector-sharp
    float sharpAlpha=smoothstep(.12,.86,c0.a);
    // Subtle warm candlelight rim highlight on the captain silhouette
    float rim=saturate(sharpAlpha*(1-smoothstep(.55,.98,blur.a)))*.22;
    sharpRgb=saturate(sharpRgb+float3(1.0,.86,.58)*rim);
    col=lerp(col,sharpRgb,sharpAlpha);
}
void sailorFrame(inout float3 c,float2 p,int i,float frameId){
    float4 a=crew[i],m=motion[i];
    float2 uv=turn(p-a.xy,m.x)/a.z*float2(.859375,.859375/m.y)+float2(.5,.9453125);
    if(!within(uv))return;
    float2 cell=float2(fmod(frameId,8),floor(frameId/8));
    float2 cellMin=(cell+.004)/8.0, cellMax=(cell+.996)/8.0;
    uv=(uv+cell)/8.0;
    if(m.z==0)paintCrispSailor(c,Sailor0,uv,cellMin,cellMax);
    else if(m.z==1)paintCrispSailor(c,Sailor1,uv,cellMin,cellMax);
    else if(m.z==2)paintCrispSailor(c,Sailor2,uv,cellMin,cellMax);
    else paintCrispSailor(c,Sailor3,uv,cellMin,cellMax);
}
void sailor(inout float3 c,float2 p,int i){
    float f=crew[i].w;
    float3 next=c;
    sailorFrame(c,p,i,floor(f));
    sailorFrame(next,p,i,ceil(f));
    c=lerp(c,next,ease(frac(f)));
}
void chart(inout float3 c,float2 p,float t){
    float u=ease((elapsed-.35)/1.75),live=ease((zoom-.12)/.74);
    if(u<=0)return;
    float2 d=abs(p);
    float3 behind=c;
    float spread=ease(zoom/.74);
    if(d.x<400*u+700*spread&&d.y<216+500*spread){
        c=float3(.82,.58,.28);
        if(d.x<391&&d.y<207){
            c=float3(.228,.43,.435);
            if(any(fmod(d,50)<1))c*=.75;
            for(int i=0;i<2;i++)paint(c,brig,(p-float2(-165+fmod(t*21+i*155,300),-36+i*35))/34,1-live);
        }
        float2 water=p;
        water.x+=1.6*sin(p.y*.36+t)+.8*sin(p.y*.8-t);
        paint(c,ocean,frac(water/float2(1280,720)+.5),live);
        c=lerp(behind,c,1-smoothstep(0,90,max(d.x-400*u,d.y-216)-450*spread));
        c=lerp(c,float3(1,.94,.63),.48*fleck(p,float2(38,30),float2(4,1),t));
        if(chartAge>0){
            float2 offset=(p-marker)*float2(1,-1)/chartScale;
            float2 uv=offset/terrainData.zw+.5;
            if(within(uv)){
                float4 ink=IslandSurface(homeData.xy+offset,uv,localCoast,localGround,terrainData.x,terrainData.y);
                float gray=dot(ink.rgb,float3(.3,.59,.11));
                c=lerp(c,lerp(gray*float3(1.3,1,.6),ink.rgb,live),ink.a*ease(chartAge/.95));
            }
        }
    }
    float edge=abs(d.x-400*u);
    if(edge<11&&d.y<226)c=lerp(c,edge<5?float3(1,.74,.38):float3(.42,.14,.036),1-ease(zoom*3));
}
float3 interior(float2 p,float t){
    float2 q=p;
    if(p.y>413&&p.y<504&&((p.x>884&&p.x<1094)||(p.x>1278&&p.x<1404)))q.x+=2*sin(p.y*.15+t);
    float3 c=picture(room,q/float2(1600,900)).rgb;
    glow(c,p-float2(720,108),130,.46+.07*sin(t*7.2));
    glow(c,p-float2(1465,150),130,.46+.07*sin(t*7.2+3));
    glow(c,p-float2(1200,360),126,.45+.07*sin(t*7.2+1));
    glow(c,p-float2(370,360),126,.45+.07*sin(t*7.2+2));
    if(p.y<650)c=lerp(c,float3(1,.72,.24),.82*fleck(p+float2(0,-t*8),float2(148,118),float2(3,3),t));
    c=lerp(c,float3(.011,.004,.004),.80*ease(elapsed/3.2));
    float up=ease((elapsed-.6)/2.4);
    float2 magnification=pow(max(cameraScale/chartScale,.001),zoom);
    q=(p-lerp(float2(1080,649),float2(800,450),up))/magnification
        +(marker+homeData.zw*chartScale)*zoom;
    [loop] for(int i=0;i<8;i++)if(crew[i].z>0)sailor(c,q,i);
    q.y/=lerp(.53,1.,up);
    float2 uv=q/float2(960,600)+.5;
    if(up<1&&q.y>0)for(int j=38;j>0;j-=5)paint(c,tableTop,uv-float2(0,j*(1-up)/600),1);
    paint(c,tableTop,uv,1);
    paint(c,brig,(q+float2(65,115))/float2(130,145),1-ease(elapsed/.65));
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
    float dark=inside>0?.94-.10*saturate(x/.30)-.84*saturate((x-.30)/.15):.64-.22*saturate(x/.26)-.42*saturate((x-.26)/.22);
    c=lerp(c,inside>0?float3(.006,.007,.012):float3(.003,.009,.018),shade*(1-pow(1-saturate(dark),2.1)));
    // Subtle warm cinematic vignette around far edges
    float2 vig=(input.uv-.5)*2;
    c*=1-.18*saturate(dot(vig,vig)-.45);
    return float4(c,1);
}
ENDCG
} }
}
