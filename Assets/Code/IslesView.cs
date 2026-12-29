#if (UNITY_WEBGL || UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
#define ISLES_ADAPTIVE_RESOLUTION
#endif
using UnityEngine;
using UnityEngine.UI;
using System.Collections.Generic;
using TMPro;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

[DefaultExecutionOrder(9000)]
public sealed partial class IslesView : MonoBehaviour
{
    const string Key="Isles.View", Folder="Isles3D/";
    const int Layer=30;
    static IslesView active;
    public static int TestMode=-1;
    static int Mode => Application.isBatchMode && TestMode>=0?TestMode:Mathf.Clamp(PlayerPrefs.GetInt(Key,0),0,3);
    public static int CurrentMode => Mode;
    public static void SetMode(int value){
        value=Mathf.Clamp(value,0,3);
        if(value>0)PlayerPrefs.SetInt("Isles.Last3DQuality",value);
        PlayerPrefs.SetInt(Key,value);
        PlayerPrefs.Save();
    }
    public static float CurrentYaw => active ? active.yaw : 0f;
    static readonly string[] Names={"2D","3D Low","3D Normal","3D Expensive"};
    public static string Label=>"Darstellung / View · "+Names[Mode];
    public static void QuickToggleMode(){
        int cur=Mode;
        int next=cur==0?Mathf.Clamp(PlayerPrefs.GetInt("Isles.Last3DQuality",PointerInput.Mobile?1:2),1,3):0;
        if(cur!=0)PlayerPrefs.SetInt("Isles.Last3DQuality",cur);
        PlayerPrefs.SetInt(Key,next);
        PlayerPrefs.Save();
    }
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
    Mesh seaMesh;
    Texture2D fields;
    readonly HashSet<Vector2Int> nextWheat=new(),planted=new();
    bool fieldDirty;
    Material ground,water,leaves,wake;
    Texture2D vision,sightTexture;
    byte[] sight,explored;
    void RememberCell(Vector2Int cell){
        var p=cell-origin;
        int n=radius*2+1;
        if((uint)p.x<n&&(uint)p.y<n)explored[p.y*n+p.x]=125;
    }
    Color32[] pixels,coast;
    byte[] wheatMask;
    bool buildIconsActive;
    Vector2 lastRefresh,cameraCenter,cameraRight,cameraUp;
    float halfWidth,halfHeight,verticalScale,lastYaw,lastPitch,lastWidth,lastHeight;
    bool distantUnits,distantNodes;
    static readonly List<Villager> trackedVillagers=new();
    static readonly List<Soldier> trackedSoldiers=new();
    internal static void Track(Villager v)=>trackedVillagers.Add(v);
    internal static void Track(Soldier s)=>trackedSoldiers.Add(s);
    internal static void Forget(Villager v)=>trackedVillagers.Remove(v);
    internal static void Forget(Soldier s)=>trackedSoldiers.Remove(s);
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ClearTracked(){trackedVillagers.Clear();trackedSoldiers.Clear();}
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
        cameraCenter=source.transform.position;
        var right=rotation*Vector3.right;
        var up=rotation*Vector3.up;
        cameraRight=new Vector2(right.x,right.z);
        cameraUp=new Vector2(up.x,up.z);
        verticalScale=up.y;
        halfHeight=view.orthographicSize;halfWidth=halfHeight*view.aspect;
        view.transform.SetPositionAndRotation(XYZ(source.transform.position,0)-rotation*Vector3.forward*distance,rotation);
    }
    public static Vector3 Viewport(Camera camera,Vector3 position){
        if(!active||!active.world||camera!=active.source)return camera.WorldToViewportPoint(position);
        return active.view.WorldToViewportPoint(XYZ(position,active.Height(position)));
    }
    MaterialPropertyBlock shot;
    public static void Projectile(Vector2 pos,Vector2 direction,float height,bool cannon,bool fire,float pitchDeg=0f,WeaponMod mod=WeaponMod.None){
        if(!active||!active.world||!active.OnScreen(pos,3f,3f+height)||!FogProjector.IsVisible(pos))return;
        float yawDeg=Mathf.Atan2(direction.x,direction.y)*Mathf.Rad2Deg;
        float baseY=fire&&mod==WeaponMod.None?Mathf.Lerp(.38f,1.20f,Mathf.Clamp01(height*.5f)):.38f;
        Vector3 worldPos=XYZ(pos,active.Height(pos)+height+baseY);
        if(cannon){
            var m=active.unitSphereMesh??Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
            active.shot.Clear();
            active.shot.SetColor("_BaseColor",new Color(.10f,.10f,.12f));
            Graphics.DrawMesh(m,Matrix4x4.TRS(worldPos,Quaternion.identity,Vector3.one*.24f),active.marker,Layer,active.view,0,active.shot);
            active.shot.SetColor("_BaseColor",new Color(1f,.48f,.12f,.70f));
            if(active.vfxTransMat)Graphics.DrawMesh(m,Matrix4x4.TRS(worldPos,Quaternion.identity,Vector3.one*.31f),active.vfxTransMat,Layer,active.view,0,active.shot);
        }else if(fire){
            var m=active.unitCubeMesh??Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            Quaternion rot=Quaternion.Euler(-pitchDeg,yawDeg,0);
            active.shot.Clear();
            active.shot.SetColor("_BaseColor",new Color(1f,.72f,.14f));
            Graphics.DrawMesh(m,Matrix4x4.TRS(worldPos,rot,new Vector3(.08f,.08f,.62f)),active.marker,Layer,active.view,0,active.shot);
            var tip=active.unitSphereMesh??Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
            active.shot.SetColor("_BaseColor",new Color(1f,.34f,.04f,.88f));
            if(active.vfxTransMat)Graphics.DrawMesh(tip,Matrix4x4.TRS(worldPos+rot*Vector3.forward*.24f,Quaternion.identity,Vector3.one*.20f),active.vfxTransMat,Layer,active.view,0,active.shot);
        }else{
            var m=active.unitCubeMesh??Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            Quaternion rot=Quaternion.Euler(-pitchDeg,yawDeg,0);
            active.shot.Clear();
            bool poison=mod==WeaponMod.Bow_Poison, frost=mod==WeaponMod.Bow_Frost;
            // Wooden / elemental arrow shaft
            active.shot.SetColor("_BaseColor",poison?new Color(.18f,.54f,.20f):frost?new Color(.34f,.78f,.98f):new Color(.48f,.28f,.12f));
            Graphics.DrawMesh(m,Matrix4x4.TRS(worldPos,rot,new Vector3(.044f,.044f,.54f)),active.marker,Layer,active.view,0,active.shot);
            // Fletching tail
            active.shot.SetColor("_BaseColor",poison?new Color(.42f,1f,.48f):frost?new Color(.82f,.97f,1f):new Color(1f,.96f,.82f));
            Graphics.DrawMesh(m,Matrix4x4.TRS(worldPos-rot*Vector3.forward*.22f,rot,new Vector3(.095f,.075f,.13f)),active.marker,Layer,active.view,0,active.shot);
            // Elemental glowing arrowhead
            active.shot.SetColor("_BaseColor",poison?new Color(.24f,1f,.38f):frost?new Color(.48f,.94f,1f):new Color(.88f,.93f,1f));
            Graphics.DrawMesh(m,Matrix4x4.TRS(worldPos+rot*Vector3.forward*.26f,rot,new Vector3(.068f,.068f,.12f)),active.marker,Layer,active.view,0,active.shot);
        }
    }
    public static Vector3 Pointer(Camera camera,Vector3 pixel){
        if(!Is3D(camera))return camera.ScreenToWorldPoint(pixel);
        active.SyncCamera();
        Ray ray=active.view.ScreenPointToRay(pixel);
        new Plane(Vector3.up,0).Raycast(ray,out float dist);
        dist=active.TerrainDistance(ray,dist);
        Vector3 p=ray.GetPoint(dist);
        return new Vector3(p.x,p.z,0);
    }
    // Scale the mobile 2D world and WebGL Low view. UI and input stay in screen pixels.
#if ISLES_ADAPTIVE_RESOLUTION
    UniversalRenderPipelineAsset scaledPipeline;
    float defaultScale,appliedScale,scaleWindow,scaleWait;
    int scaleFrames,goodWindows;
    void RestoreResolution(){
        if(scaledPipeline&&Mathf.Approximately(scaledPipeline.renderScale,appliedScale))
            scaledPipeline.renderScale=defaultScale;
        scaledPipeline=null;
        scaleFrames=goodWindows=0;scaleWindow=scaleWait=0;
    }
    void AdaptResolution(){
        var pipeline=GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if(pipeline!=scaledPipeline){
            RestoreResolution();
            if(!pipeline)return;
            scaledPipeline=pipeline;
            defaultScale=appliedScale=pipeline.renderScale;
            scaleWait=3f;
        }
        float dt=Time.unscaledDeltaTime;
        if(!pipeline||!Application.isFocused||dt<=0||dt>(mode==0?1f:.25f)||
            !Mathf.Approximately(pipeline.renderScale,appliedScale))return;
        if(scaleWait>0){scaleWait-=dt;return;}
        scaleWindow+=dt;scaleFrames++;
        if(scaleWindow<2f)return;
        float fps=scaleFrames/scaleWindow;
        scaleWindow=0;scaleFrames=0;
        goodWindows=fps>45f?goodWindows+1:0;
        // A browser pacing a 30 FPS limit can average slightly below 30.
        float threshold=mode==0?27f:30f;
        float wanted=fps<threshold?appliedScale-.1f:goodWindows>=3?appliedScale+.1f:appliedScale;
        wanted=Mathf.Clamp(wanted,Mathf.Min(.6f,defaultScale),defaultScale);
        if(Mathf.Abs(wanted-appliedScale)<.01f)return;
        pipeline.renderScale=appliedScale=wanted;
        goodWindows=0;scaleWait=2f;
    }
#endif
    void OnDestroy(){
        if(mode!=0)Close();
#if ISLES_ADAPTIVE_RESOLUTION
        else RestoreResolution();
#endif
        if(active==this)active=null;
    }
    void Close(){
        ReleaseRays();
#if ISLES_ADAPTIVE_RESOLUTION
        RestoreResolution();
#endif
        if(source)source.cullingMask=oldMask;
        foreach(var proxy in proxies.Values)proxy.Dispose();
        foreach(var proxy in previews.Values)proxy.Dispose();
        previews.Clear();
        ClearLand();ClearDetail();ClearDistant();
        if(world){world.SetActive(false);Release(world);}
        foreach(var m in materials.Values)Release(m);
        materials.Clear();proxies.Clear();lamps.Clear();heights.Clear();villagers.Clear();soldiers.Clear();
        Release(leaves);Release(wake);Release(fields);Release(leafTips);
        planted.Clear();nextWheat.Clear();
        Release(circle);Release(marker);Release(stone);Release(ground);Release(water);Release(seaMesh);Release(vision);Release(sightTexture);
        // Destroy runs at frame end. Reopening in this frame must not reuse
        // a foundation or foliage material already scheduled for destruction.
        stone=leafTips=null;
        FogProjector.CellDiscovered-=RememberCell;
        sight=explored=null;sightTexture=null;
        DisposeCombat3D();
        DisposeSkinGear3D();
        world=null;source=null;mode=radius=0;next=0;
        distantUnits=distantNodes=buildIconsActive=false;pixels=coast=null;vision=fields=null;wheatMask=null;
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
        // The strategy shaders sample neither the camera colour nor depth copy.
        // On PC, slot 1 uses the existing forward renderer without the deferred
        // G-buffer and SSAO passes. Keep full shading on the highest preset.
        var cameraData=view.GetUniversalAdditionalCameraData();
        cameraData.requiresColorTexture=false;
        cameraData.requiresDepthTexture=false;
        if(mode<3&&GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipe&&pipe.name=="PC_RPAsset")
            cameraData.SetRenderer(1);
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
        // Render opaque land before the full-screen sea so depth can reject covered pixels.
        water=new Material(ground){renderQueue=2001};water.SetFloat("_Sea",1);water.SetFloat("_Detail",settings.detail);
        leaves=new Material(ground);leaves.SetFloat("_Sea",2);
        wake=new Material(water){renderQueue=2010};wake.SetFloat("_Sea",3);
        IslandManager.ReliefChanged+=ResourceChanged;
        if(mode==1){
            ground.SetFloat("_Lite",1);water.SetFloat("_Lite",1);wake.SetFloat("_Lite",1);
        }
        var sea=Child("Water");
        sea.transform.localScale=Vector3.one*4096;
        seaMesh=new Mesh{vertices=new[]{new Vector3(-.5f,0,-.5f),new Vector3(-.5f,0,.5f),new Vector3(.5f,0,.5f),new Vector3(.5f,0,-.5f)},triangles=new[]{0,1,2,2,3,0}};
        seaMesh.RecalculateNormals();
        sea.AddComponent<MeshFilter>().sharedMesh=seaMesh;
        sea.AddComponent<MeshRenderer>().sharedMaterial=water;
        InitCombat3D();
        InitSkinGear3D();
    }
    void LateUpdate(){
        try{
            var im=IslandManager.Instance;
            int target=im&&im.IsGenerated?Mode:0;
            if(mode!=0&&(mode!=target||!source||!world))Close();
#if ISLES_ADAPTIVE_RESOLUTION
            if(mode==0){
                if(target==0&&im&&im.IsGenerated&&PointerInput.Mobile)AdaptResolution();
                else if(scaledPipeline)RestoreResolution();
            }
#endif
            if(target==0)return;
            if(!world){if(!Camera.main)return;Open(Camera.main,target);}
#if UNITY_WEBGL && !UNITY_EDITOR
            if(mode==1)AdaptResolution();
#endif
            Vector2 center=source.transform.position;
            SyncCamera();
            float night=DayNightManager.Instance?DayNightManager.Instance.NightFactor:0;
            // Cinematic Golden-Hour Sunset/Dawn warmth peaking during twilight transitions!
            float sunset=Mathf.Sin(Mathf.Clamp01(night)*Mathf.PI);
            float sunPitch=Mathf.Lerp(44f,19f,Mathf.Clamp01(night*1.25f));
            float sunYaw=46f+sunset*24f;
            sun.transform.rotation=Quaternion.Euler(sunPitch,sunYaw,0);
            sun.intensity=1.12f-night*.84f+sunset*.14f;
            Color dayNightCol=Color.Lerp(new Color(1f,.95f,.84f),new Color(.42f,.55f,1f),night);
            sun.color=Color.Lerp(dayNightCol,new Color(1f,.62f,.28f),sunset*.62f);
            water.SetFloat("_Night",night);ground.SetFloat("_Night",night);leaves.SetFloat("_Night",night);wake.SetFloat("_Night",night);
            bool icons=(Player_UI.Instance&&Player_UI.Instance.IsSubMenuOpen)||
                       (PlacementManager.Instance&&PlacementManager.Instance.IsPlacing);
            bool lodChanged=UpdateZoom();
            bool worldChanged=Time.unscaledTime>=next||!vision||reliefVersion!=IslandManager.ReliefVersion||
                              nodeVersion!=im.NodeVersion;
            if(worldChanged||lodChanged||icons!=buildIconsActive||CameraMoved()){
                detailDirty|=lodChanged||icons!=buildIconsActive;
                buildIconsActive=icons;
                // Fast orbiting may refill the view often. Don't also upload a full visibility
                // texture on every step when revealers move during the same camera gesture.
                if(worldChanged){
                    next=Time.unscaledTime+.22f;
                    Landscape(center,im);
                }
                lastRefresh=center;lastYaw=yaw;lastPitch=pitch;lastWidth=halfWidth;lastHeight=halfHeight;
                villagers.Clear();villagers.AddRange(trackedVillagers);
                soldiers.Clear();soldiers.AddRange(trackedSoldiers);
                Refresh(center,im,night);
            }
            StreamDetail();
            EnsureMovingUnits();
            DrawDistant(night);
            SyncPreviews();
            foreach(var pair in proxies){
                if(pair.Key)pair.Value.TickVisible(this);
                else pair.Value.root.SetActive(false);
            }
            UpdateRays();
            DrawRigBatches();
            TickCombat3D(Time.deltaTime);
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
    int reliefVersion,exploration=-1;
    readonly List<Vector3> visionState=new();
    // Orthographic world-space extents. Allow raised ground and silhouettes above the anchor.
    bool OnScreen(Vector2 p,float margin,float height=3f){
        Vector2 delta=p-cameraCenter;
        if(Mathf.Abs(Vector2.Dot(delta,cameraRight))>halfWidth+margin)return false;
        float y=Vector2.Dot(delta,cameraUp);
        return y<=halfHeight+margin&&y>=-halfHeight-margin-verticalScale*height;
    }
    bool CameraMoved(){
        float span=Mathf.Max(lastWidth,halfWidth)+2*Mathf.Max(lastHeight,halfHeight);
        float rotation=Mathf.Abs(Mathf.DeltaAngle(lastYaw,yaw))+2*Mathf.Abs(lastPitch-pitch);
        return (cameraCenter-lastRefresh).magnitude+Mathf.Abs(lastWidth-halfWidth)+
               2*Mathf.Abs(lastHeight-halfHeight)+span*rotation*Mathf.Deg2Rad>6;
    }
    bool UpdateZoom(){
        // Thresholds use projected size, independent of screen aspect. Hysteresis prevents churn.
        float px=view.pixelHeight/Mathf.Max(1f,2*halfHeight);
        float blades=mode==1?24:mode==2?16:9;
        bool grass=px>blades*(showGrass?.9f:1.1f)&&halfHeight<(showGrass?52:44);
        bool crop=px>blades*.72f*(showWheat?.9f:1.1f)&&halfHeight<(showWheat?52:44);
        bool units=px<(mode==1?30:mode==2?20:12)*(distantUnits?1.12f:.9f);
        bool nodes=px<(mode==1?22:mode==2?14:9)*(distantNodes?1.12f:.9f);
        bool changed=grass!=showGrass||crop!=showWheat||units!=distantUnits||nodes!=distantNodes;
        showGrass=grass;showWheat=crop;distantUnits=units;distantNodes=nodes;
        if(mode==1&&changed)sun.shadows=units?LightShadows.None:LightShadows.Hard;
        return changed;
    }
    bool VisibleSite(BuildingInstance b)=>b&&b.data&&!b.data.shipData&&b.data.buildingName!="Steg"&&(b.isLocal||RenderVisible(b.transform.position));
    void Landscape(Vector2 center,IslandManager im){
        detailSeed=im.VisualSeed;
        if(!Application.isPlaying){SyncCamera();detailDirty|=UpdateZoom();}
        int r=radius;
        if(r==0){
            r=GridManager.Instance?GridManager.Instance.GetGridSize()/2+8:64;
            foreach(var pos in IslandManager.GetAllLandCells())
                r=Mathf.Max(r,Mathf.CeilToInt(Mathf.Max(Mathf.Abs(pos.x),Mathf.Abs(pos.y)))+8);
        }
        var start=new Vector2Int(-r,-r);
        reliefVersion=IslandManager.ReliefVersion;
        int hash=unchecked(im.VisualSeed*31+reliefVersion);
        foreach(var b in BuildingInstance.AllBuildings)if(VisibleSite(b))hash=unchecked(hash*31+b.netId+b.transform.position.GetHashCode()+b.FootprintWidth*397+b.FootprintHeight);
        int n=r*2+1;
        bool newMap=!vision||vision.width!=n;
        bool groundChanged=newMap||r!=radius||start!=origin||hash!=layoutHash;
        if(groundChanged){
            layoutHash=hash;origin=start;radius=r;nextPads.Clear();
            foreach(var b in BuildingInstance.AllBuildings){
                if(!VisibleSite(b))continue;
                Vector2 pos=b.transform.position;
                int w=b.FootprintWidth,d=b.FootprintHeight;
                float floor=Floor(pos,w,d)-.025f;
                for(int x=Mathf.FloorToInt(pos.x-w*.5f);x<=Mathf.CeilToInt(pos.x+w*.5f);x++)
                for(int y=Mathf.FloorToInt(pos.y-d*.5f);y<=Mathf.CeilToInt(pos.y+d*.5f);y++){
                    var a=new Vector2Int(x,y);
                    if(IslandManager.IsLand(a)&&!IslandManager.IsLake(a))
                        nextPads[a]=nextPads.TryGetValue(a,out float other)?Mathf.Min(floor,other):floor;
                }
            }
            RefitLand();
            if(newMap){
                Release(sightTexture);
                sightTexture=new Texture2D(n,n,TextureFormat.R8,false,true){wrapMode=TextureWrapMode.Clamp};
                sight=new byte[n*n];
                explored=new byte[n*n];
                FogProjector.CopyExplored(explored,start,n);
                FogProjector.CellDiscovered-=RememberCell;
                FogProjector.CellDiscovered+=RememberCell;
                Release(vision);
                vision=new Texture2D(n,n,TextureFormat.RGBA32,false,true){wrapMode=TextureWrapMode.Clamp};
                Release(fields);
                fields=new Texture2D(n,n,TextureFormat.R8,false,true){wrapMode=TextureWrapMode.Clamp};
                wheatMask=new byte[n*n];
                ground.SetTexture("_Fields",fields);
                pixels=new Color32[n*n];
                coast=new Color32[n*n];
                // Stamp the shallow-water falloff outwards from land once per map.
                foreach(var pos in IslandManager.GetAllLandCells()){
                    var cell=Vector2Int.RoundToInt(pos)-start;
                    int i=cell.y*n+cell.x;
                    if(!IslandManager.IsLake(pos)){
                        coast[i]=new Color32(0,255,255,0);
                        grassAreas.Add(Block(cell+start,DetailSize));
                    }
                    for(int j=1;j<=4;j++){
                        byte depth=(byte)(236-j*46);
                        Stamp(i+j,depth);Stamp(i-j,depth);Stamp(i+j*n,depth);Stamp(i-j*n,depth);
                    }
                }
                void Stamp(int i,byte depth){if(coast[i].g<depth)coast[i].g=depth;}
                var region=new Vector4(start.x-.5f,start.y-.5f,n,n);
                foreach(var mat in new[]{ground,water,leaves,wake}){mat.SetTexture("_Vision",vision);mat.SetTexture("_Sight",sightTexture);mat.SetVector("_Region",region);}
            }
            fieldDirty=true;
        }
        if(FogProjector.VisionChanged(visionState,ref exploration)||newMap){
            System.Array.Copy(explored,sight,sight.Length);
            FogProjector.PaintSight(sight,start,n,visionState);
            sightTexture.SetPixelData(sight,0);
            sightTexture.Apply(false);
            detailDirty=true;
        }
        if(!groundChanged)return;
        detailDirty=true;
        System.Array.Copy(coast,pixels,coast.Length);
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

    // Sample one continuous density field, including the margins between adjacent resource cells.
    void UpdateWheat(int seed){
        if(!fieldDirty&&planted.SetEquals(nextWheat))return;
        fieldDirty=false;
        foreach(var p in planted)if(!nextWheat.Contains(p))InvalidateDetail(p);
        foreach(var p in nextWheat)if(!planted.Contains(p))InvalidateDetail(p);
        planted.Clear();planted.UnionWith(nextWheat);cropAreas.Clear();
        int n=fields.width;
        var mask=wheatMask;
        System.Array.Clear(mask,0,mask.Length);
        foreach(var cell in planted){
            var p=cell-origin;
            mask[p.x+n*p.y]=255;
            cropAreas.Add(Block(cell,DetailSize));cropAreas.Add(Block(cell-Vector2Int.up,DetailSize));
            cropAreas.Add(Block(cell-Vector2Int.right,DetailSize));cropAreas.Add(Block(cell-Vector2Int.one,DetailSize));
        }
        fields.SetPixelData(mask,0);fields.Apply(false);
        if(!Application.isPlaying){detailSeed=seed;StreamDetail();}
    }
    void GrowWheat(Vector2Int key,int seed){
        int n=fields.width;
        var mask=wheatMask;
        var colors=tint;
        void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color bottom,Color top){
            int i=points.Count;
            points.Add(a);points.Add(b);points.Add(c);points.Add(d);
            colors.Add(bottom);colors.Add(bottom);colors.Add(top);colors.Add(top);
            indices.Add(i);indices.Add(i+1);indices.Add(i+2);
            indices.Add(i);indices.Add(i+2);indices.Add(i+3);
        }
        int rows=5+settings.detail;
        var start=key*DetailSize-origin;
        for(int z=start.y;z<start.y+DetailSize;z++)
        for(int x=start.x;x<start.x+DetailSize;x++){
            if(x<0||x>=n-1||z<0||z>=n-1)continue;
            int i=x+z*n;
            float a=mask[i]/255f,b=mask[i+1]/255f,c=mask[i+n]/255f,d=mask[i+n+1]/255f;
            if(a+b+c+d==0)continue;
            Vector2Int cell=origin+new Vector2Int(x,z);
            uint state=unchecked((uint)(cell.x*73856093^cell.y*19349663^seed));
            float Rand(){state=unchecked(state*1664525u+1013904223u);return (state>>8)/16777216f;}
            for(int j=0;j<rows*rows;j++){
                float u=(j%rows+.1f+.8f*Rand())/rows,v=(j/rows+.1f+.8f*Rand())/rows;
                float density=Mathf.Lerp(Mathf.Lerp(a,b,u),Mathf.Lerp(c,d,u),v);
                var p=(Vector2)cell+new Vector2(u,v);
                float h=Rand(),tone=Rand(),angle=Rand()*Mathf.PI;
                if(density<.24f+.19f*Rand()||(!planted.Contains(Vector2Int.RoundToInt(p))&&
                    (BuildingManager.IsOccupied(p)||IslandManager.GetResourceType(p)!=ResourceType.None||!IslandManager.IsLand(Vector2Int.RoundToInt(p)))))continue;
                float band=Mathf.PerlinNoise(p.x*.62f+34,p.y*.62f);
                float height=Height(p);
                if(height<.145f)continue;
                var foot=XYZ(p,height-.022f);
                var side=new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle));
                var ear=foot+new Vector3(.045f+(tone-.5f)*.07f,.13f+.13f*density+.1f*h+.11f*band,.03f);
                var tip=ear+new Vector3(.022f+.028f*tone,.112f+.052f*h,.036f*(tone-.5f));
                var gold=Color.Lerp(new Color(.65f,.30f,.045f),new Color(1,.79f,.25f),.55f*band+.45f*tone);
                var straw=gold*.78f;straw.a=.69f;
                var light=Color.Lerp(gold,new Color(1,.82f,.35f),.32f);
                var root=new Color(.27f,.135f,.022f,0);
                var axis=Vector3.Cross(side,Vector3.up);
                Quad(foot-side*.026f,foot+side*.026f,ear+side*.011f,ear-side*.011f,root,straw);
                Quad(foot-axis*.025f,foot+axis*.025f,ear+axis*.01f,ear-axis*.01f,root,straw);
                var middle=Vector3.Lerp(ear,tip,.45f);
                var seedColor=gold;seedColor.a=.84f;
                Quad(ear-side*.014f,ear+side*.014f,middle+side*.042f,middle-side*.042f,straw,seedColor);
                Quad(middle-side*.042f,middle+side*.042f,tip+side*.006f,tip-side*.006f,seedColor,light);
                Quad(ear-axis*.018f,ear+axis*.018f,tip+axis*.009f,tip-axis*.009f,straw,light);
                if(settings.detail>0){
                    var joint=Vector3.Lerp(foot,ear,.44f);
                    var leaf=ear+axis*.112f;
                    Quad(joint-side*.023f,joint+side*.023f,leaf+side*.003f,leaf-side*.003f,root,straw);
                }
            }
        }
    }

    void Plant(Vector2Int key,int seed){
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
        var start=key*DetailSize;
        for(int x=start.x;x<start.x+DetailSize;x++)
        for(int z=start.y;z<start.y+DetailSize;z++){
            var grid=new Vector2Int(x,z);
            Vector2 cell=grid;
            if(!heights.TryGetValue(grid,out float elevation)||elevation<.15f||elevation>1||IslandManager.GetResourceType(cell)!=ResourceType.None)continue;
            uint state=unchecked((uint)(grid.x*73856093^grid.y*19349663^seed));
            float Rand(){state=unchecked(state*1664525u+1013904223u);return (state>>8)/16777216f;}
            if(Rand()*100>settings.decor+12)continue;
            var patch=cell+new Vector2(Rand()-.5f,Rand()-.5f);
            bool beach=elevation<.28f;
            if(Rand()<(beach?.25f:.075f)){
                bool bush=!beach&&Rand()>.27f;
                float size=.13f+Rand()*(bush?.3f:.17f);
                for(int j=0;j<4;j++){
                    var q=patch+new Vector2(Rand()-.5f,Rand()-.5f)*size*2;
                    var color=bush?Color.Lerp(new Color(.022f,.16f,.053f),new Color(.14f,.38f,.06f),Rand()):
                        Color.Lerp(new Color(.19f,.15f,.12f),new Color(.58f,.52f,.39f),Rand());
                    Boulder(XYZ(q,Height(q)),size*(1-j*.19f),color);
                }
            }
            float lush=Mathf.PerlinNoise(cell.x*.39f+71,cell.y*.39f);
            if(beach||lush<.24f)continue;
            bool flowers=Rand()<.135f;
            for(int j=0;j<4+lush*(6+4*settings.detail);j++){
                var p=patch+new Vector2(Rand()-.5f,Rand()-.5f)*1.12f;
                float h=Height(p);
                if(h<.29f)continue;
                var basePoint=XYZ(p,h-.018f);
                var color=Color.Lerp(new Color(.052f,.29f,.085f),new Color(.49f,.69f,.105f),Rand()*.6f+lush*.36f);
                float phase=Rand()*6.28f;
                for(int k=0;k<4;k++){
                    float angle=phase+k*2.4f;
                    var side=new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle));
                    var tip=basePoint+Vector3.Cross(side,Vector3.up)*(.04f+Rand()*.105f)+Vector3.up*(.08f+Rand()*.17f);
                    Blade(basePoint-side*.035f,basePoint+side*.035f,tip,color);
                    if(flowers&&k==0&&j%2==0){
                        Color petal=j%4==0?new Color(1,.67f,.06f):new Color(1,.98f,.84f);
                        for(int l=0;l<5;l++){
                            var dir=Quaternion.Euler(0,l*72,0)*side;
                            var end=tip+dir*.052f+Vector3.up*.018f;
                            var width=Vector3.Cross(dir,Vector3.up)*.025f;
                            points.Add(tip);points.Add(end-width);points.Add(end+width);
                            tint.Add(new Color(1,.42f,.018f));tint.Add(petal);tint.Add(petal);
                        }
                    }
                }
            }
        }
        for(int i=0;i<points.Count;i++)indices.Add(i);
    }
}
