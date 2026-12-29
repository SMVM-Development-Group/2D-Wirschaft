using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using System.Linq;
using System.Reflection;
[InitializeOnLoad]
public static class IslesPlayCheck {
    const string Key="IslesPlayCheck.active";
    public static void Start(){
        if(!Application.isBatchMode)return;
        EditorSceneManager.OpenScene("Assets/Scenes/GameScene.unity");
        SessionState.SetBool(Key,true);
        SessionState.SetFloat(Key+"time",(float)EditorApplication.timeSinceStartup);
        EditorApplication.EnterPlaymode();
    }
    static int cycles,frame;
    static int zoomFrame=-1;
    static double zoomStart;
    static float savedZoom;
    static CameraController controller;
    static void CheckZoom(){
        var camera=Camera.main;
        var view=Object.FindAnyObjectByType<IslesView>();
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var update=typeof(IslesView).GetMethod("LateUpdate",flags);
        var next=typeof(IslesView).GetField("next",flags);
        controller=Object.FindAnyObjectByType<CameraController>();
        if(controller)controller.enabled=false;
        savedZoom=camera.orthographicSize;
        camera.orthographicSize=120;
        for(int i=0;i<3;i++){
            next.SetValue(view,0f);
            var watch=System.Diagnostics.Stopwatch.StartNew();
            update.Invoke(view,null);
            Debug.Log("ISLES ZOOM update "+i+" ms "+watch.Elapsed.TotalMilliseconds);
        }
        var cam=GameObject.Find("Strategy").GetComponent<Camera>();
        var rt=RenderTexture.GetTemporary(1120,700,24);
        var previous=RenderTexture.active;
        var target=cam.targetTexture;
        var capture=new Texture2D(1120,700,TextureFormat.RGB24,false);
        try{
            cam.targetTexture=rt;cam.Render();RenderTexture.active=rt;
            capture.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);capture.Apply();
            System.IO.File.WriteAllBytes("Overview.png",capture.EncodeToPNG());
        }finally{
            cam.targetTexture=target;RenderTexture.active=previous;
            RenderTexture.ReleaseTemporary(rt);Object.Destroy(capture);
        }
        zoomFrame=Time.frameCount;
        zoomStart=Time.realtimeSinceStartupAsDouble;
    }
    static int[] buildings;
    static int[] hp;
    static int mask;
    static IslesPlayCheck(){
        if(!Application.isBatchMode)return;
        if(SessionState.GetBool(Key,false))IslesView.TestMode=0;
        EditorApplication.update+=Check;
    }
    static void Check(){
        if(!SessionState.GetBool(Key,false))return;
        if(zoomFrame>=0){
            int count=Time.frameCount-zoomFrame;
            if(count<30)return;
            Debug.Log("ISLES ZOOM mean ms "+(Time.realtimeSinceStartupAsDouble-zoomStart)*1000/count);
            Camera.main.orthographicSize=savedZoom;
            if(controller)controller.enabled=true;
            zoomFrame=-1;
            IslesView.TestMode=0;
            frame=Time.frameCount;
            return;
        }
        if(EditorApplication.timeSinceStartup-SessionState.GetFloat(Key+"time",0)>150){Debug.LogError("ISLES timeout");EditorApplication.Exit(2);return;}
        if(!Application.isPlaying||!IslandManager.Instance||!IslandManager.Instance.IsGenerated||Time.frameCount<frame+10)return;
        frame=Time.frameCount;
        int[] ids=BuildingInstance.AllBuildings.Select(b=>b.netId).OrderBy(n=>n).ToArray();
        var health=BuildingInstance.AllBuildings.OrderBy(b=>b.netId).Select(b=>b.currentHP).ToArray();
        if(buildings==null){
            CheckIslandLand();
            buildings=ids;hp=health;mask=Camera.main.cullingMask;
            int before=PlayerPrefs.GetInt("Isles.View",0);
            IslesView.Options();
            var menu=GameObject.Find("Darstellung");
            var buttons=menu.GetComponentsInChildren<UnityEngine.UI.Button>(true);
            buttons.First(b=>b.name.StartsWith("2D")).onClick.Invoke();
            var quality=buttons.First(b=>b.name=="Quality");
            if(!quality.gameObject.activeSelf)throw new System.Exception("Missing quality");
            quality.onClick.Invoke();
            buttons.First(b=>b.name.StartsWith("Abbrechen")).onClick.Invoke();
            if(before!=PlayerPrefs.GetInt("Isles.View",0))throw new System.Exception("Cancel wrote preferences");
            Debug.Log("ISLES SETTINGS OK");
        }
        bool three=cycles%2==1;
        var go=GameObject.Find("Strategy");
        if(!ids.SequenceEqual(buildings)||!hp.SequenceEqual(health)||three!=(go!=null)||(!three&&Camera.main.cullingMask!=mask)){
            Debug.LogError("ISLES cycle failed "+cycles+" "+ids.Length+" "+go);EditorApplication.Exit(3);return;
        }
        Debug.Log("ISLES MATCH "+cycles+" buildings "+ids.Length+" memory "+UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong());
        if(cycles==1||cycles==0){
            if(three){
                foreach(var name in new[]{"Worker","Villager","Weizenfeld","Laubbaum","Obstbaum"}){
                    var a=GameObject.Find("Island display/"+name);
                    if(!a){Debug.Log("ABSENT "+name);continue;}
                    var rs=a.GetComponentsInChildren<Renderer>();
                    Debug.Log("ISLES UNIT "+name+" "+a.transform.position+" "+rs[0].bounds+" "+string.Join(",",rs.SelectMany(r=>r.sharedMaterials).Select(m=>m.mainTexture?m.mainTexture.name:m.color.ToString()).Distinct()));
                }
            }
            Camera cam=three?go.GetComponent<Camera>():Camera.main;
            var rt=new RenderTexture(1120,700,24);
            cam.targetTexture=rt;cam.Render();RenderTexture.active=rt;
            var t=new Texture2D(1120,700,TextureFormat.RGB24,false);
            t.ReadPixels(new Rect(0,0,1120,700),0,0);t.Apply();
            System.IO.File.WriteAllBytes("Match"+cycles+".png",t.EncodeToPNG());
            if(three){
                var main=Camera.main;
                var start=cam.transform.rotation;
                IslesView.Orbit(main,new Vector2(360,150));
                bool ok=Vector2.Distance(IslesView.GroundDelta(main,Vector2.right),Vector2.down)<.001f
                    && Mathf.Abs(cam.transform.eulerAngles.x-30)<.01f;
                IslesView.Orbit(main,new Vector2(-190,-40));
                cam.Render();RenderTexture.active=rt;
                t.ReadPixels(new Rect(0,0,1120,700),0,0);t.Apply();
                System.IO.File.WriteAllBytes("Orbit.png",t.EncodeToPNG());
                IslesView.Orbit(main,Vector2.zero,true);
                if(!ok||Quaternion.Angle(start,cam.transform.rotation)>.1f){
                    Debug.LogError("ISLES orbit failed");EditorApplication.Exit(4);return;
                }
                Debug.Log("ISLES orbit OK");
                CheckResourceScale();
                try{CheckHeadings();CheckPlacement();}
                catch(System.Exception e){Debug.LogException(e);EditorApplication.Exit(5);return;}
                var plot=GameObject.Find("Island display").GetComponentsInChildren<MeshFilter>()
                    .FirstOrDefault(f=>f.name=="Weizenfeld"&&f.GetComponent<MeshRenderer>().enabled&&f.sharedMesh.vertexCount>0);
                if(plot){
                    var fields=plot.sharedMesh;
                    var positions=fields.vertices;
                    var center=positions[positions.Length/2];
                    var previous=cam.transform.position;
                    float zoom=cam.orthographicSize;
                    cam.transform.position=center-cam.transform.forward*26;
                    cam.orthographicSize=3.7f;
                    cam.Render();RenderTexture.active=rt;
                    t.ReadPixels(new Rect(0,0,1120,700),0,0);t.Apply();
                    System.IO.File.WriteAllBytes("Wheat.png",t.EncodeToPNG());
                    cam.transform.position=previous;cam.orthographicSize=zoom;
                    Debug.Log("ISLES wheat vertices "+fields.vertexCount);
                }
            }
            if(three&&GameObject.Find("Island display/Worker") is GameObject worker){
                cam.transform.position=worker.transform.position-cam.transform.forward*26;
                cam.orthographicSize=3;
                cam.Render();RenderTexture.active=rt;
                t.ReadPixels(new Rect(0,0,1120,700),0,0);t.Apply();
                System.IO.File.WriteAllBytes("Crew.png",t.EncodeToPNG());
            }
            RenderTexture.active=null;cam.targetTexture=null;Object.Destroy(rt);Object.Destroy(t);
        }
        if(cycles==1){CheckZoom();cycles++;return;}
        if(++cycles>20){
            SessionState.SetBool(Key,false);
            try{CheckBarracksAndShips();EditorApplication.Exit(0);}
            catch(System.Exception e){Debug.LogException(e);EditorApplication.Exit(6);}
            return;
        }
        IslesView.TestMode=three?0:1+cycles/2%3;
    }
    static void CheckIslandLand(){
        var im=IslandManager.Instance;
        int target=(int)typeof(IslandManager).GetField("blocksPerIsland",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(im);
        int lakeCount=0;
        for(int i=0;i<im.IslandCount;i++){
            var cells=IslandManager.GetIslandCells(i);
            var dry=new System.Collections.Generic.HashSet<Vector2Int>(cells.Where(p=>!IslandManager.IsLake(p)));
            if(dry.Count!=target)throw new System.Exception("Island "+i+" has "+dry.Count+" dry cells, expected "+target);
            if(cells.Count>dry.Count)lakeCount++;
            var open=new System.Collections.Generic.Queue<Vector2Int>();
            var first=dry.First();open.Enqueue(first);dry.Remove(first);
            var dirs=new[]{Vector2Int.up,Vector2Int.down,Vector2Int.left,Vector2Int.right};
            while(open.Count>0){var p=open.Dequeue();foreach(var d in dirs)if(dry.Remove(p+d))open.Enqueue(p+d);}
            if(dry.Count!=0)throw new System.Exception("Island "+i+" has disconnected dry land");
        }
        Debug.Log("ISLES LAND OK: "+im.IslandCount+" islands, "+target+" dry tiles each, "+lakeCount+" lakes");
    }
    static void CheckBarracksAndShips(){
        var manager=BuildingManager.Instance;
        string[] names={"SmallShip","MediumShip","LargeShip"};
        float[] radii={22.95f,25.5f,30.6f};
        for(int i=0;i<names.Length;i++){
            var data=Resources.Load<BuildingData>("BuildingData/"+names[i]);
            var ship=manager.SpawnBuilding(data,new Vector2(-110+i*65,-150),startConstructed:true);
            var sight=ship.GetComponent<FogRevealer>();
            if(!sight.isLocalPlayer||!sight.enabled||Mathf.Abs(sight.radius-radii[i])>.001f)
                throw new System.Exception(names[i]+" radius "+sight.radius);
            Debug.Log("ISLES sight "+names[i]+" "+sight.radius);
        }
        var barracks=manager.SpawnBuilding(AssetDatabase.LoadAssetAtPath<BuildingData>("Assets/Data/Buildings/Land/Kaserne.asset"),Vector2.zero,startConstructed:true);
        // Spawn and inspect in the same editor callback, before Start runs.
        typeof(BuildingInstance).GetField("isConstructed",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(barracks,true);
        var panel=BuildingInfoPanel.Instance;
        panel.Show(barracks);
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var scroll=(UnityEngine.UI.ScrollRect)typeof(BuildingInfoPanel).GetField("contentScroll",flags).GetValue(panel);
        var root=(RectTransform)scroll.transform.parent;
        var cam=new GameObject("Inspector camera").AddComponent<Camera>();
        cam.clearFlags=CameraClearFlags.SolidColor;
        cam.backgroundColor=Color.black;
        cam.enabled=false;
        cam.transform.position=new Vector3(5000,5000,-50);
        var rt=RenderTexture.GetTemporary(500,820,24);
        cam.targetTexture=rt;
        var canvas=new GameObject("Inspector test",typeof(Canvas)).GetComponent<Canvas>();
        canvas.renderMode=RenderMode.ScreenSpaceCamera;
        canvas.worldCamera=cam;
        canvas.planeDistance=10;
        var area=UITheme.CreateRect("Test bounds",canvas.transform);
        area.anchorMin=area.anchorMax=new Vector2(.5f,.5f);
        root.SetParent(area,false);
        typeof(BuildingInfoPanel).GetField("currentPosX",flags).SetValue(panel,-16f);
        foreach(var size in new[]{new Vector2(1920,1080),new Vector2(1280,720),new Vector2(390,640),new Vector2(500,820)}){
            area.sizeDelta=size;panel.Show(barracks);
            Canvas.ForceUpdateCanvases();
            scroll.verticalNormalizedPosition=1;
            var buttons=scroll.content.GetComponentsInChildren<UnityEngine.UI.Button>();
            var corners=new Vector3[4];
            void Inside(RectTransform rect){
                rect.GetWorldCorners(corners);
                foreach(var corner in corners){
                    var point=scroll.viewport.InverseTransformPoint(corner);
                    var box=scroll.viewport.rect;
                    if(point.x<box.xMin-.1f||point.x>box.xMax+.1f||point.y<box.yMin-.1f||point.y>box.yMax+.1f)
                        throw new System.Exception(size+" clipped "+rect.name+" at "+point+" in "+box);
                }
            }
            for(int i=0;i<4;i++){
                var button=buttons.Single(x=>x.name=="Mat_"+i);
                Inside((RectTransform)button.transform);
                button.onClick.Invoke();
                if((int)barracks.selectedResource!=i)throw new System.Exception("Material selection failed");
            }
            if(size.x==500)Capture("Barracks");
            scroll.verticalNormalizedPosition=0;
            Canvas.ForceUpdateCanvases();
            Inside((RectTransform)buttons.Single(x=>x.name=="DemolishBtn").transform);
            if(size.x==500)Capture("Recruit");
            Debug.Log("ISLES barracks materials and footer OK "+size);
        }
        cam.targetTexture=null;RenderTexture.ReleaseTemporary(rt);
        void Capture(string name){
            var old=RenderTexture.active;
            cam.Render();RenderTexture.active=rt;
            var pic=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
            pic.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);pic.Apply();
            System.IO.File.WriteAllBytes(name+".png",pic.EncodeToPNG());
            RenderTexture.active=old;Object.Destroy(pic);
        }
    }
    static void CheckPlacement(){
        var view=Object.FindAnyObjectByType<IslesView>();
        var flags=BindingFlags.Instance|BindingFlags.NonPublic;
        var pm=PlacementManager.Instance;
        var previews=(System.Collections.IDictionary)typeof(IslesView).GetField("previews",flags).GetValue(view);
        void Sync()=>typeof(IslesView).GetMethod("SyncPreviews",flags).Invoke(view,null);
        GameObject Root(object proxy)=>(GameObject)proxy.GetType().GetField("root").GetValue(proxy);
        var data=ScriptableObject.CreateInstance<BuildingData>();
        try{
            data.buildingName="Kleines Haus";data.width=3;data.height=2;
            pm.StartPlacement(data);Sync();
            var old=Root(previews.Values.Cast<object>().Single());
            pm.RotateOrFlipCurrent();Sync();
            var rotated=Root(previews.Values.Cast<object>().Single());
            if(old.activeSelf||Quaternion.Angle(rotated.transform.rotation,Quaternion.Euler(0,-90,0))>.01f)
                throw new System.Exception("Stale placement after rotation");
            pm.CancelPlacement(true);Sync();
            if(previews.Count!=0||rotated.activeSelf)throw new System.Exception("Stale cancelled preview");
            data.placementRule=PlacementRule.Pier;data.buildingName="Steg";
            pm.StartPlacement(data);
            var cells=new System.Collections.Generic.List<Vector2Int>{new(100,100),new(101,100),new(102,100)};
            typeof(PlacementManager).GetMethod("RenderPierPreview",flags).Invoke(pm,new object[]{cells,cells.GetRange(0,2)});
            Sync();
            var block=new MaterialPropertyBlock();
            foreach(var p in previews.Values){
                var root=Root(p);
                bool valid=root.transform.position.x<102;
                root.GetComponentInChildren<Renderer>().GetPropertyBlock(block);
                Color color=block.GetColor("_BaseColor");
                if(valid!=(color.g>color.r)||valid&&Mathf.Abs(root.transform.forward.x)<.99f)
                    throw new System.Exception("Pier color or direction mismatch");
            }
            if(previews.Count!=3)throw new System.Exception("Missing pier previews");
            Debug.Log("ISLES placement rotation, cancellation, pier colors and alignment OK");
        }finally{pm.CancelPlacement(true);Sync();Object.Destroy(data);}
    }
    static void CheckHeadings(){
        // Use the actual imported meshes. Measuring the eyes relative to the ears
        // catches an inverted model axis even when the transform itself looks right.
        var view=Object.FindAnyObjectByType<IslesView>();
        var walker=Object.FindObjectsByType<Villager>().First(v=>v.isLocal&&v.Exposed);
        var original=walker.transform.position;
        var dummy=new GameObject("Heading test").AddComponent<SpriteRenderer>();
        var type=typeof(Villager).Assembly.GetType("UnitSpriteAnimation");
        var proxyType=typeof(IslesView).GetNestedType("Proxy",BindingFlags.NonPublic);
        try{
            foreach(string id in new[]{"Worker","Villager","Spearman","Swordsman","Shieldbearer","Archer"}){
                var anim=type.GetMethod("Create").Invoke(null,new object[]{dummy,id});
                var proxy=System.Activator.CreateInstance(proxyType,new object[]{view,Resources.Load<GameObject>("Isles3D/"+id),walker,id,1,1,anim,null});
                var root=(GameObject)proxyType.GetField("root").GetValue(proxy);
                var parts=root.GetComponentsInChildren<MeshRenderer>();
                Vector3 Mid(string prefix){
                    var pair=parts.Where(r=>r.name.Split('.')[0]==prefix).ToArray();
                    if(pair.Length!=2)throw new System.Exception(id+" "+prefix+" missing");
                    return (pair[0].bounds.center+pair[1].bounds.center)*.5f;
                }
                for(int i=0;i<8;i++){
                    float angle=i*Mathf.PI/4;
                    var dir=new Vector2(Mathf.Sin(angle),Mathf.Cos(angle));
                    type.GetMethod("Face").Invoke(anim,new object[]{dir});
                    type.GetMethod("Play").Invoke(anim,new object[]{"Walk",true});
                    walker.transform.position+=(Vector3)(dir*.1f);
                    foreach(var action in new[]{"Walk","Idle"}){
                        type.GetMethod("Play").Invoke(anim,new object[]{action,false});
                        proxyType.GetMethod("Tick").Invoke(proxy,new object[]{view});
                        var face=Mid("Eye")-Mid("Ear");
                        if(Vector2.Dot(dir,new Vector2(face.x,face.z).normalized)<.94f)
                            throw new System.Exception(id+" wrong heading "+action+" "+dir+" "+face);
                    }
                }
                var rig=root.GetComponentInChildren<Animation>();
                foreach(string action in (id switch {
                    "Worker"=>"Build Chop Harvest Mine", "Villager"=>"Gather",
                    "Spearman"=>"Thrust", "Swordsman"=>"Slash",
                    "Shieldbearer"=>"Guard Bash", _=>"Shoot"
                }).Split(' ')){
                    if(rig[action]==null||!(bool)type.GetMethod("Play").Invoke(anim,new object[]{action,true}))
                        throw new System.Exception(id+" missing "+action);
                    proxyType.GetMethod("Tick").Invoke(proxy,new object[]{view});
                    var positions=parts.Select(r=>r.bounds.center).ToArray();
                    type.GetField("frame",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(anim,3f);
                    proxyType.GetMethod("Tick").Invoke(proxy,new object[]{view});
                    if(!parts.Where((part,index)=>Vector3.Distance(positions[index],part.bounds.center)>.001f).Any())
                        throw new System.Exception(id+" frozen "+action);
                }
                type.GetMethod("BeginDeath").Invoke(anim,new object[]{"Down",0f});
                proxyType.GetMethod("Tick").Invoke(proxy,new object[]{view});
                float eyeHeight=Mid("Eye").y;
                type.GetMethod("AdvanceDeath").Invoke(anim,new object[]{2f});
                proxyType.GetMethod("Tick").Invoke(proxy,new object[]{view});
                if(Mid("Eye").y>eyeHeight-.16f||root.transform.Find("Team").gameObject.activeSelf)
                    throw new System.Exception(id+" invalid death pose");
                Debug.Log("ISLES actions OK "+id);
                proxyType.GetMethod("Dispose").Invoke(proxy,null);
                Debug.Log("ISLES heading OK "+id);
            }
        }finally{walker.transform.position=original;Object.Destroy(dummy.gameObject);}
    }
    static void CheckResourceScale(){
        var view=Object.FindAnyObjectByType<IslesView>();
        var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        var proxies=(System.Collections.IDictionary)typeof(IslesView).GetField("proxies",flags).GetValue(view);
        var refresh=typeof(IslesView).GetMethod("Refresh",flags);
        var walker=Object.FindObjectsByType<Villager>().First(v=>v.isLocal&&v.Exposed);
        var original=walker.transform.position;
        var targets=proxies.Keys.OfType<SpriteRenderer>()
            .Where(sr=>((GameObject)proxies[sr].GetType().GetField("root").GetValue(proxies[sr])).activeInHierarchy)
            .GroupBy(r=>IslandManager.GetResourceType(r.transform.position)).Select(g=>g.First()).ToArray();
        try{
            foreach(var sr in targets){
                var proxy=proxies[sr];
                var root=(GameObject)proxy.GetType().GetField("root").GetValue(proxy);
                var size=root.transform.localScale;
                foreach(float step in new[]{-1f,0f,1f}){
                    walker.transform.position=sr.transform.position+Vector3.up*step;
                    refresh.Invoke(view,new object[]{(Vector2)Camera.main.transform.position,IslandManager.Instance,0f});
                    if(proxies[sr]!=proxy||!root.activeInHierarchy||root.transform.localScale!=size)
                        throw new System.Exception("Resource changed during crossing: "+root.name);
                }
                Debug.Log("ISLES crossing OK "+root.name);
            }
        }finally{walker.transform.position=original;}
    }
}
