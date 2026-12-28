using UnityEngine;
using UnityEngine.UI;
using System.Collections.Generic;
using TMPro;

[DefaultExecutionOrder(9000)]
public sealed partial class IslesView : MonoBehaviour
{
    const string Key="Isles.View", Folder="Isles3D/";
    const int Layer=30;
    static IslesView active;
    public static int TestMode=-1;
    static int Mode => Application.isBatchMode && TestMode>=0?TestMode:Mathf.Clamp(PlayerPrefs.GetInt(Key,0),0,3);
    static readonly string[] Names={"2D","3D Low","3D Normal","3D Expensive"};
    public static string Label=>"Darstellung / View · "+Names[Mode];
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Boot(){
        active=new GameObject("Local view").AddComponent<IslesView>();
        DontDestroyOnLoad(active.gameObject);
    }
    public static void Options(){
        int draft=Mode;
        var panel=new GameObject("Darstellung",typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
        var canvas=panel.GetComponent<Canvas>();
        canvas.renderMode=RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder=32760;
        var scaler=panel.GetComponent<CanvasScaler>();
        scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution=new Vector2(1024,640);
        scaler.matchWidthOrHeight=.5f;
        var dim=UITheme.CreateRect("Backdrop",panel.transform);
        dim.anchorMin=Vector2.zero;dim.anchorMax=Vector2.one;dim.sizeDelta=Vector2.zero;
        dim.gameObject.AddComponent<Image>().color=UITheme.BackdropDim;
        var box=UITheme.CreateRect("View",dim);
        box.anchorMin=box.anchorMax=Vector2.one*.5f;box.sizeDelta=new Vector2(480,350);
        UITheme.ApplyPanelStyle(box.gameObject,UITheme.PanelBg,UITheme.BorderGold);
        var layout=box.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.padding=new RectOffset(25,25,20,20);layout.spacing=8;
        var title=UITheme.CreateText(box,"Title",Label,19,UITheme.TextGold,TextAlignmentOptions.Center);
        Button Add(string text,UnityEngine.Events.UnityAction click)=>UITheme.CreateButton(box,text,text,UITheme.ButtonNeutral,UITheme.BorderGoldSoft,16,click);
        Button quality=null;
        void Refresh(){
            title.text="Darstellung / View · "+Names[draft];
            quality.gameObject.SetActive(draft!=0);
            quality.GetComponentInChildren<TMP_Text>().text="Qualität / Quality · "+Names[draft];
        }
        Add("2D  ⇄  3D",()=>{draft=draft==0?2:0;Refresh();});
        quality=Add("Quality",()=>{draft=draft%3+1;Refresh();});
        UITheme.CreateText(box,"Path","URP · Raster · Raytracing nicht verfügbar / unavailable",13,UITheme.TextGold,TextAlignmentOptions.Center);
        Add("Übernehmen / Apply",()=>{PlayerPrefs.SetInt(Key,draft);PlayerPrefs.Save();Destroy(panel);});
        Add("Abbrechen / Cancel",()=>Destroy(panel));
        Refresh();
    }

    Camera source,view;
    GameObject world;
    int mode,oldMask;
    [System.Serializable] class Preset {public int lights=6,shadows=2048,detail=1,decor=65;}
    Preset settings;
    Material marker;
    Mesh circle;
    Light sun;
    float next;
    readonly Dictionary<Object,Proxy> proxies=new();
    readonly Dictionary<Material,Material> materials=new();
    readonly HashSet<Object> seen=new();
    readonly List<Object> stale=new();
    readonly List<Villager> villagers=new();
    readonly List<Soldier> soldiers=new();
    readonly List<Light> lamps=new();
    readonly List<Vector3> lights=new();
    readonly Vector4[] pools=new Vector4[12];
    int radius;
    Vector2Int origin;
    Mesh terrain,seaMesh,meadow;
    MeshCollider surface;
    Material ground,water,leaves,wake;
    Texture2D vision;
    Color32[] pixels;
    int layoutHash;
    readonly Dictionary<Vector2Int,float> heights=new();
    static Vector3 XYZ(Vector2 p,float h)=>new Vector3(p.x,h,p.y);
    const float DefaultPitch=49, MinPitch=30;
    float yaw,pitch=DefaultPitch;
    public static bool Is3D(Camera cam)=>active&&active.world&&active.view&&cam&&active.source==cam;
    public static void Orbit(Camera cam,Vector2 drag,bool reset=false){
        if(!Is3D(cam))return;
        active.yaw=reset?0:Mathf.Repeat(active.yaw+drag.x*.25f,360);
        active.pitch=reset?DefaultPitch:Mathf.Clamp(active.pitch-drag.y*.2f,MinPitch,82);
        active.SyncCamera();
    }
    // Orthographic projection compresses distances along the ground's forward axis.
    public static Vector2 GroundDelta(Camera cam,Vector2 delta){
        if(!Is3D(cam))return delta;
        float a=active.yaw*Mathf.Deg2Rad;
        float x=delta.x,y=delta.y/Mathf.Sin(active.pitch*Mathf.Deg2Rad);
        return new Vector2(x*Mathf.Cos(a)+y*Mathf.Sin(a),y*Mathf.Cos(a)-x*Mathf.Sin(a));
    }
    void SyncCamera(){
        view.orthographicSize=source.orthographicSize;
        Quaternion rotation=Quaternion.Euler(pitch,yaw,0);
        float distance=23+view.orthographicSize/Mathf.Tan(pitch*Mathf.Deg2Rad);
        view.transform.SetPositionAndRotation(XYZ(source.transform.position,0)-rotation*Vector3.forward*distance,rotation);
    }
    public static Vector3 Viewport(Camera camera,Vector3 position){
        if(!active||!active.world||camera!=active.source)return camera.WorldToViewportPoint(position);
        return active.view.WorldToViewportPoint(XYZ(position,active.Height(position)));
    }
    MaterialPropertyBlock shot;
    public static void Projectile(Vector2 pos,Vector2 direction,float height,bool cannon,bool fire){
        if(!active||!active.world||!FogProjector.IsVisible(pos))return;
        var m=Resources.GetBuiltinResource<Mesh>(cannon?"Sphere.fbx":"Cube.fbx");
        var scale=cannon?Vector3.one*.25f:new Vector3(.06f,.06f,.56f);
        var rot=Quaternion.Euler(0,Mathf.Atan2(direction.x,direction.y)*Mathf.Rad2Deg,0);
        active.shot.SetColor("_BaseColor",fire?new Color(1,.21f,.01f):cannon?Color.black:new Color(.37f,.18f,.06f));
        Graphics.DrawMesh(m,Matrix4x4.TRS(XYZ(pos,active.Height(pos)+height+.52f),rot,scale),active.marker,Layer,active.view,0,active.shot);
    }
    public static Vector3 Pointer(Camera camera,Vector3 pixel){
        if(!Is3D(camera))return camera.ScreenToWorldPoint(pixel);
        active.SyncCamera();
        Ray ray=active.view.ScreenPointToRay(pixel);
        new Plane(Vector3.up,0).Raycast(ray,out float dist);
        if(active.surface.Raycast(ray,out var hit,dist))dist=hit.distance;
        Vector3 p=ray.GetPoint(dist);
        return new Vector3(p.x,p.z,0);
    }
    void Close(){
        if(source)source.cullingMask=oldMask;
        foreach(var proxy in proxies.Values)proxy.Dispose();
        foreach(var proxy in previews.Values)proxy.Dispose();
        previews.Clear();
        if(world){world.SetActive(false);Release(world);}
        foreach(var m in materials.Values)Release(m);
        materials.Clear();proxies.Clear();lamps.Clear();heights.Clear();villagers.Clear();soldiers.Clear();
        Release(meadow);Release(leaves);Release(wake);
        Release(circle);Release(marker);Release(stone);Release(ground);Release(water);Release(terrain);Release(seaMesh);Release(vision);
        world=null;source=null;mode=radius=0;next=0;
    }
    static void Release(Object item){
        if(!item)return;
        if(Application.isPlaying)Destroy(item);else DestroyImmediate(item);
    }
    GameObject Child(string name){
        var go=new GameObject(name);go.layer=Layer;go.transform.SetParent(world.transform,false);return go;
    }
    void Open(Camera cam,int preset){
        shot??=new MaterialPropertyBlock();
        source=cam;oldMask=cam.cullingMask;mode=preset;
        settings=JsonUtility.FromJson<Preset>(Resources.Load<TextAsset>(Folder+Names[preset].Substring(3)).text);
        marker=new Material(Resources.Load<Material>(Folder+"Marker"));
        var rim=new Vector3[64];var triangles=new int[192];
        for(int i=0;i<32;i++){
            float a=i*Mathf.PI/16;
            Vector3 axis=new Vector3(Mathf.Sin(a),0,Mathf.Cos(a));
            int j=i*2,k=(j+2)%64;
            rim[j]=axis*.41f;rim[j+1]=axis*.5f;
            int t=i*6;
            triangles[t]=j;triangles[t+1]=j+1;triangles[t+2]=k;
            triangles[t+3]=k;triangles[t+4]=j+1;triangles[t+5]=k+1;
        }
        circle=new Mesh{vertices=rim,triangles=triangles};
        world=new GameObject("Island display");
        view=Child("Strategy").AddComponent<Camera>();
        view.orthographic=true;view.clearFlags=CameraClearFlags.SolidColor;
        view.backgroundColor=new Color(.014f,.032f,.066f);
        SyncCamera();
        view.cullingMask=1<<Layer;view.depth=cam.depth+1;view.farClipPlane=900;
        sun=Child("Sun").AddComponent<Light>();sun.type=LightType.Directional;
        sun.cullingMask=view.cullingMask;sun.shadows=mode==1?LightShadows.Hard:LightShadows.Soft;
        sun.shadowCustomResolution=settings.shadows;
        for(int i=0;i<Mathf.Clamp(settings.lights,0,12);i++){
            Light l=Child("Lantern").AddComponent<Light>();l.type=LightType.Point;
            l.cullingMask=view.cullingMask;l.color=new Color(1,.51f,.16f);l.range=3;l.intensity=0;lamps.Add(l);
        }
        ground=new Material(Resources.Load<Shader>(Folder+"Coast"));
        water=new Material(ground);water.SetFloat("_Sea",1);water.SetFloat("_Detail",settings.detail);
        leaves=new Material(ground);leaves.SetFloat("_Sea",2);
        wake=new Material(water){renderQueue=2010};wake.SetFloat("_Sea",3);
        var grass=Child("Wildflowers");
        meadow=new Mesh{indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
        grass.AddComponent<MeshFilter>().sharedMesh=meadow;
        grass.AddComponent<MeshRenderer>().sharedMaterial=leaves;
        var land=Child("Shore");terrain=new Mesh{indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};
        land.AddComponent<MeshFilter>().sharedMesh=terrain;
        land.AddComponent<MeshRenderer>().sharedMaterial=ground;
        surface=land.AddComponent<MeshCollider>();
        var sea=Child("Water");
        seaMesh=new Mesh{vertices=new[]{new Vector3(-.5f,0,-.5f),new Vector3(-.5f,0,.5f),new Vector3(.5f,0,.5f),new Vector3(.5f,0,-.5f)},triangles=new[]{0,1,2,2,3,0}};
        seaMesh.RecalculateNormals();
        sea.AddComponent<MeshFilter>().sharedMesh=seaMesh;
        sea.AddComponent<MeshRenderer>().sharedMaterial=water;
    }
    void LateUpdate(){
        try{
            var im=IslandManager.Instance;
            int target=im&&im.IsGenerated?Mode:0;
            if(mode!=0&&(mode!=target||!source||!world))Close();
            if(target==0)return;
            if(!world){if(!Camera.main)return;Open(Camera.main,target);}
            Vector2 center=source.transform.position;
            SyncCamera();
            float night=DayNightManager.Instance?DayNightManager.Instance.NightFactor:0;
            sun.transform.rotation=Quaternion.Euler(42-night*19,46,0);
            sun.intensity=1.08f-night*.85f;
            sun.color=Color.Lerp(new Color(1,.94f,.82f),new Color(.44f,.56f,1),night);
            water.SetFloat("_Night",night);ground.SetFloat("_Night",night);leaves.SetFloat("_Night",night);wake.SetFloat("_Night",night);
            if(Time.unscaledTime>=next||!vision||RequiredRadius()>radius||reliefVersion!=IslandManager.ReliefVersion||Vector2.Distance(center,origin+Vector2.one*radius)>10){
                next=Time.unscaledTime+.22f;
                Landscape(center,im);
                villagers.Clear();villagers.AddRange(FindObjectsByType<Villager>());
                soldiers.Clear();soldiers.AddRange(FindObjectsByType<Soldier>());
                Refresh(center,im,night);
            }
            SyncPreviews();
            foreach(var pair in proxies){
                if(pair.Key)pair.Value.Tick(this);
                else pair.Value.root.SetActive(false);
            }
            source.cullingMask=oldMask&(1<<5);
        }catch(System.Exception e){Debug.LogException(e);Close();PlayerPrefs.SetInt(Key,0);}
    }

    float Base(Vector2Int p){
        if(!IslandManager.IsLand(p)||IslandManager.IsLake(p))return -.19f;
        for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)
            if(!IslandManager.IsLand(p+new Vector2Int(x,y)))return .19f;
        float seed=IslandManager.Instance.VisualSeed%1000;
        float n=Mathf.PerlinNoise(p.x*.095f+seed,p.y*.095f+43);
        var r=IslandManager.GetResourceType(p);
        return .32f+.54f*n+(r==ResourceType.Stone||r==ResourceType.Iron||r==ResourceType.Gold?1.15f:0);
    }
    float H(Vector2Int p)=>heights.TryGetValue(p,out float h)?h:Base(p);
    float Height(Vector2 p){
        Vector2Int a=Vector2Int.FloorToInt(p);
        float x=p.x-a.x,z=p.y-a.y;
        float v=H(a+Vector2Int.right),w=H(a+Vector2Int.up);
        return Mathf.Max(0,x+z<=1?H(a)*(1-x-z)+v*x+w*z:H(a+Vector2Int.one)*(x+z-1)+v*(1-z)+w*(1-x));
    }
    float Floor(Vector2 p,int w,int d)=>Support(p,w,d,Base);
    // Include both ends of each triangle below an edge at a half-cell offset.
    public static float Support(Vector2 p,int w,int d,System.Func<Vector2Int,float> sample){
        float top=.12f;
        for(int x=Mathf.FloorToInt(p.x-w*.5f);x<=Mathf.CeilToInt(p.x+w*.5f);x++)
        for(int y=Mathf.FloorToInt(p.y-d*.5f);y<=Mathf.CeilToInt(p.y+d*.5f);y++)
            top=Mathf.Max(top,sample(new Vector2Int(x,y)));
        return top+.025f;
    }
    int reliefVersion;
    int RequiredRadius(){
        // Cover the rotated viewport at the shallowest tilt without rebuilding on every drag.
        float stretch=1/Mathf.Sin(MinPitch*Mathf.Deg2Rad);
        return Mathf.CeilToInt(view.orthographicSize*Mathf.Sqrt(view.aspect*view.aspect+stretch*stretch)/8)*8+12;
    }
    static bool VisibleSite(BuildingInstance b)=>b&&b.data&&!b.data.shipData&&b.data.buildingName!="Steg"&&(b.isLocal||FogProjector.IsVisible(b.transform.position));
    void Landscape(Vector2 center,IslandManager im){
        int r=RequiredRadius();
        if(radius>r&&radius-r<=8)r=radius;
        var start=Vector2Int.RoundToInt(center/8)*8-new Vector2Int(r,r);
        reliefVersion=IslandManager.ReliefVersion;
        int hash=unchecked(im.VisualSeed*31+reliefVersion);
        foreach(var b in BuildingInstance.AllBuildings)if(VisibleSite(b))hash=unchecked(hash*31+b.netId+b.transform.position.GetHashCode()+b.FootprintWidth*397+b.FootprintHeight);
        int n=r*2+1;
        if(r!=radius||start!=origin||hash!=layoutHash){
            layoutHash=hash;origin=start;radius=r;heights.Clear();
            foreach(var b in BuildingInstance.AllBuildings){
                if(!VisibleSite(b))continue;
                Vector2 pos=b.transform.position;
                int w=b.FootprintWidth,d=b.FootprintHeight;
                float floor=Floor(pos,w,d)-.025f;
                for(int x=Mathf.FloorToInt(pos.x-w*.5f);x<=Mathf.CeilToInt(pos.x+w*.5f);x++)
                for(int y=Mathf.FloorToInt(pos.y-d*.5f);y<=Mathf.CeilToInt(pos.y+d*.5f);y++){
                    var a=new Vector2Int(x,y);
                    if(IslandManager.IsLand(a)&&!IslandManager.IsLake(a))
                        heights[a]=heights.TryGetValue(a,out float other)?Mathf.Min(floor,other):floor;
                }
            }
            var verts=new Vector3[n*n];var indices=new int[(n-1)*(n-1)*6];int t=0;
            for(int y=0;y<n;y++)for(int x=0;x<n;x++){
                int i=y*n+x;var p=start+new Vector2Int(x,y);
                float h=H(p);heights[p]=h;verts[i]=XYZ(p,h);
                if(x==n-1||y==n-1)continue;
                indices[t++]=i;indices[t++]=i+n;indices[t++]=i+1;
                indices[t++]=i+1;indices[t++]=i+n;indices[t++]=i+n+1;
            }
            surface.sharedMesh=null;
            terrain.Clear();terrain.vertices=verts;terrain.triangles=indices;terrain.RecalculateNormals();
            surface.sharedMesh=terrain;
            var sea=world.transform.Find("Water");sea.position=XYZ(start+new Vector2Int(r,r),0);sea.localScale=Vector3.one*n;
            if(!vision||vision.width!=n){
                Release(vision);
                vision=new Texture2D(n,n,TextureFormat.RGBA32,false,true){wrapMode=TextureWrapMode.Clamp};
                pixels=new Color32[n*n];
            }
            for(int i=0;i<pixels.Length;i++){
                Vector2Int p=start+new Vector2Int(i%n,i/n);
                bool dry=IslandManager.IsLand(p)&&!IslandManager.IsLake(p);
                int depth=dry?255:IslandManager.IsShallowWater(p)?152:0;
                if(!dry)for(int j=1;j<=4;j++){
                    if(IslandManager.IsLand(p+Vector2Int.up*j)||IslandManager.IsLand(p+Vector2Int.down*j)||
                       IslandManager.IsLand(p+Vector2Int.left*j)||IslandManager.IsLand(p+Vector2Int.right*j)){
                        depth=Mathf.Max(depth,236-j*46);break;
                    }
                }
                pixels[i]=new Color32(0,(byte)depth,(byte)(dry?255:0),0);
            }
            var region=new Vector4(start.x-.5f,start.y-.5f,n,n);
            foreach(var mat in new[]{ground,water,leaves,wake}){mat.SetTexture("_Vision",vision);mat.SetVector("_Region",region);}
            Plant(im.VisualSeed);
        }
        for(int i=0;i<pixels.Length;i++){
            Vector2 p=start+new Vector2Int(i%n,i/n);
            pixels[i].r=(byte)(FogProjector.IsVisible(p)?255:FogProjector.IsExplored(p)?125:0);
            pixels[i].a=0;
        }
        foreach(var b in BuildingInstance.AllBuildings){
            if(!VisibleSite(b))continue;
            Vector2 site=(Vector2)b.transform.position-start;
            Vector2 half=new Vector2(b.FootprintWidth,b.FootprintHeight)*.5f;
            for(int y=Mathf.Max(0,Mathf.FloorToInt(site.y-half.y-2));y<=Mathf.Min(n-1,site.y+half.y+2);y++)
            for(int x=Mathf.Max(0,Mathf.FloorToInt(site.x-half.x-2));x<=Mathf.Min(n-1,site.x+half.x+2);x++){
                Vector2 delta=new Vector2(Mathf.Abs(x-site.x),Mathf.Abs(y-site.y))-half;
                float dist=b.data.buildingName=="Turm"?(delta+half).magnitude-Mathf.Min(half.x,half.y):Vector2.Max(delta,Vector2.zero).magnitude;
                int idx=y*n+x;
                pixels[idx].a=(byte)Mathf.Max(pixels[idx].a,255*Mathf.Clamp01(1-dist*.82f));
            }
        }
        vision.SetPixels32(pixels);vision.Apply(false);
    }

    // One mesh per terrain update. The visibility texture hides grass in yards and unexplored areas.
    void Plant(int seed){
        var points=new List<Vector3>();
        var tint=new List<Color>();
        void StoneFace(Vector3 a,Vector3 b,Vector3 c,Color color){
            var n=Vector3.Cross(b-a,c-a).normalized;
            color*=.64f+.53f*Mathf.Max(0,Vector3.Dot(n,new Vector3(-.54f,.68f,-.5f)));
            color.a=0;
            points.Add(a);points.Add(b);points.Add(c);
            tint.Add(color);tint.Add(color);tint.Add(color);
        }
        void Boulder(Vector3 p,float size,Color color){
            Vector3 Edge(int index,float level){
                float a=index*Mathf.PI/3+size*5+level*.24f;
                return p+size*new Vector3(Mathf.Sin(a)*(1-level*.23f),level,.78f*Mathf.Cos(a)*(1-level*.29f));
            }
            for(int j=0;j<6;j++){
                Vector3 a=Edge(j,-.44f),b=Edge(j+1,-.44f),c=Edge(j+1,.49f),d=Edge(j,.49f);
                StoneFace(a,b,c,color);StoneFace(a,c,d,color);
                StoneFace(d,c,p+size*new Vector3(.13f,.72f,.06f),color);
            }
        }
        void Blade(Vector3 a,Vector3 b,Vector3 tip,Color color){
            points.Add(a);points.Add(b);points.Add(tip);
            var dark=color*.47f;dark.a=0;
            tint.Add(dark);tint.Add(dark);tint.Add(color);
        }
        foreach(var pair in heights){
            Vector2 cell=pair.Key;
            if(pair.Value<.15f||pair.Value>1||IslandManager.GetResourceType(cell)!=ResourceType.None)continue;
            uint state=unchecked((uint)(pair.Key.x*73856093^pair.Key.y*19349663^seed));
            float Rand(){state=unchecked(state*1664525u+1013904223u);return (state>>8)/16777216f;}
            if(Rand()*121>settings.decor)continue;
            var patch=cell+new Vector2(Rand()-.5f,Rand()-.5f);
            bool beach=pair.Value<.28f;
            if(Rand()<(beach?.34f:.22f)){
                bool bush=!beach&&Rand()>.27f;
                float size=.13f+Rand()*(bush?.3f:.17f);
                for(int j=0;j<4;j++){
                    var q=patch+new Vector2(Rand()-.5f,Rand()-.5f)*size*2;
                    var color=bush?Color.Lerp(new Color(.022f,.16f,.053f),new Color(.14f,.38f,.06f),Rand()):
                        Color.Lerp(new Color(.19f,.15f,.12f),new Color(.58f,.52f,.39f),Rand());
                    Boulder(XYZ(q,Height(q)),size*(1-j*.19f),color);
                }
            }
            if(beach||Mathf.PerlinNoise(cell.x*.39f+71,cell.y*.39f)<.32f)continue;
            bool flowers=Rand()<.24f;
            for(int j=0;j<5;j++){
                var p=patch+new Vector2(Rand()-.5f,Rand()-.5f)*.82f;
                var basePoint=XYZ(p,Height(p)-.018f);
                var color=Color.Lerp(new Color(.14f,.38f,.04f),new Color(.57f,.78f,.15f),Rand());
                for(int k=-1;k<=1;k++){
                    var tip=basePoint+new Vector3(k*.085f,.09f+Rand()*.15f,.03f);
                    Blade(basePoint-Vector3.right*.029f,basePoint+Vector3.right*.029f,tip,color);
                    if(flowers&&k==0){
                        Color petal=j%2==0?new Color(1,.66f,.04f):new Color(1,.97f,.71f);
                        Blade(tip-Vector3.right*.055f,tip+Vector3.right*.055f,tip+Vector3.up*.088f,petal);
                    }
                }
            }
        }
        var indices=new int[points.Count];
        for(int i=0;i<indices.Length;i++)indices[i]=i;
        meadow.Clear();meadow.SetVertices(points);meadow.SetColors(tint);meadow.triangles=indices;
    }
}


