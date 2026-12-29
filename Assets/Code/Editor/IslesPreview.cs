using UnityEngine;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor.SceneManagement;
using System.IO;
public static class IslesPreview
{
    // Dedicated batch scene. Never touch the open editor scene.
    public static void Check(){
        if(!Application.isBatchMode)return;
        CheckSupport();
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        var im=IslandManager.Instance=new GameObject().AddComponent<IslandManager>();
        var land=(HashSet<Vector2>)IslandManager.GetAllLandCells();
        for(int x=-10;x<=10;x++)for(int z=-8;z<=8;z++)
            if(x*x+2*z*z<70+8*Mathf.Sin(x))land.Add(new Vector2(x,z));
        var fog=new GameObject().AddComponent<FogRevealer>();
        fog.radius=50;fog.isLocalPlayer=true;FogProjector.AddRevealer(fog);
        var cam=new GameObject().AddComponent<Camera>();
        cam.orthographic=true;cam.orthographicSize=8;cam.aspect=1.6f;
        var test=new GameObject().AddComponent<IslesView>();
        void Run(string method,params object[] args)=>typeof(IslesView).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic).Invoke(test,args);
        void Place(string name,int x,int z,int w,int d){
            var b=new GameObject(name).AddComponent<BuildingInstance>();
            b.transform.position=new Vector3(x,z,0);
            b.data=ScriptableObject.CreateInstance<BuildingData>();
            b.data.buildingName=name;b.data.width=w;b.data.height=d;
            b.netId=BuildingInstance.AllBuildings.Count+1;
            typeof(BuildingInstance).GetField("isConstructed",BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public).SetValue(b,true);
            if(name.EndsWith("Ship"))b.data.shipData=ScriptableObject.CreateInstance<ShipData>();
            BuildingInstance.AllBuildings.Add(b);
        }
        Place("Farm",-4,1,4,4);Place("Hauptlager",1,2,4,4);Place("Turm",5,0,2,2);
        Place("Kleines Haus",0,-2,3,3);Place("Large Ship",-7,-5,4,4);
        Place("Medium Ship",8,-4,3,3);Place("Small Ship",9,4,2,2);
        Run("Open",cam,2);
        Run("Landscape",Vector2.zero,im);
        Run("Refresh",Vector2.zero,im,0f);
        var camera=GameObject.Find("Strategy").GetComponent<Camera>();
        camera.transform.position=-camera.transform.forward*31;
        camera.orthographicSize=8;
        var rt=new RenderTexture(1120,700,24);
        camera.targetTexture=rt;
        var proxies=(System.Collections.IDictionary)typeof(IslesView).GetField("proxies",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(test);
        foreach(var p in proxies.Values){
            p.GetType().GetMethod("Tick").Invoke(p,new object[]{test});
            if((string)p.GetType().GetField("id").GetValue(p)=="SmallShip")
                p.GetType().GetMethod("SetWake",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(p,new object[]{1f,1f});
        }
        var plinth=GameObject.Find("Island display/Turm/Foundation").GetComponent<Renderer>();
        if(Mathf.Abs(plinth.bounds.size.x-1.88f)>.01f)throw new System.Exception("Tower foundation mismatch");
        var sun=GameObject.Find("Sun").GetComponent<Light>();
        sun.transform.rotation=Quaternion.Euler(42,46,0);
        camera.Render();
        camera.Render();
        RenderTexture.active=rt;
        var tex=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
        tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);tex.Apply();
        File.WriteAllBytes("Island.png",tex.EncodeToPNG());
        Debug.Log("ISLES SCREEN "+proxies.Count);
        sun.intensity=.22f;
        sun.color=new Color(.42f,.5f,1);
        foreach(var m in Object.FindObjectsByType<MeshRenderer>())
            if(m.sharedMaterial&&m.sharedMaterial.shader.name=="Isles/Coast")m.sharedMaterial.SetFloat("_Night",1);
        Run("Refresh",Vector2.zero,im,1f);
        foreach(var p in proxies.Values)p.GetType().GetMethod("Tick").Invoke(p,new object[]{test});
        camera.Render();RenderTexture.active=rt;
        tex.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);tex.Apply();
        File.WriteAllBytes("Night.png",tex.EncodeToPNG());
        RenderTexture.active=null;camera.targetTexture=null;
        var cells=(HashSet<Vector2Int>)typeof(IslesView).GetField("nextWheat",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(test);
        // The small test plot lies inside one streamed tile. Force near detail even in batch mode.
        typeof(IslesView).GetField("showWheat",BindingFlags.Instance|BindingFlags.NonPublic).SetValue(test,true);
        void Sow()=>Run("UpdateWheat",123);
        cells.Add(new Vector2Int(-4,-3));Sow();
        var plot=GameObject.Find("Island display/Weizenfeld");
        var field=plot.GetComponent<MeshFilter>().sharedMesh;
        int single=field.vertexCount;
        cells.Add(new Vector2Int(-3,-3));Sow();
        int joined=field.vertexCount;
        bool bridge=false;
        foreach(var p in field.vertices)if(Mathf.Abs(p.x+3.5f)<.065f&&Mathf.Abs(p.z+3)<.24f)bridge=true;
        if(single==0||joined<=single||!bridge)throw new System.Exception("Missing wheat across cell edges");
        cells.Remove(new Vector2Int(-3,-3));Sow();
        if(field.vertexCount!=single)throw new System.Exception("Wheat changed after restoring cell");
        cells.Clear();Sow();
        if(plot.GetComponent<MeshRenderer>().enabled)throw new System.Exception("Removed wheat still visible");
        Debug.Log("ISLES wheat join, restore and clear OK");
        var cell=new Vector2(-4,-3);
        var nodes=(Dictionary<Vector2,ResourceType>)typeof(IslandManager).GetField("resourceNodes",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null);
        var surfaces=GameObject.Find("Island display").GetComponentsInChildren<MeshCollider>();
        if(surfaces.Length<4)throw new System.Exception("Expected terrain on all sides of the origin");
        MeshCollider surface=null;
        float Ground(){
            Run("Landscape",Vector2.zero,im);
            var ray=new Ray(new Vector3(cell.x,5,cell.y),Vector3.down);
            foreach(var part in surfaces)if(part.Raycast(ray,out var hit,10)){
                surface=part;
                var distance=(float)typeof(IslesView).GetMethod("TerrainDistance",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(test,new object[]{ray,5f});
                if(Mathf.Abs(distance-hit.distance)>.001f)throw new System.Exception("Pointer missed terrain");
                return hit.point.y;
            }
            throw new System.Exception("Missing terrain collider");
        }
        float low=Ground();
        nodes.Add(cell,ResourceType.Iron);
        IslandManager.SetResourceNodeHidden(cell,true);
        IslandManager.SetResourceNodeHidden(cell,false);
        float high=Ground();
        IslandManager.SetResourceNodeHidden(cell,true);
        float hidden=Ground();
        IslandManager.SetResourceNodeHidden(cell,false);
        float restored=Ground();
        IslandManager.RemoveResourceNodeAt(cell);
        float removed=Ground();
        if(Mathf.Abs(high-low-1.15f)>.01f||Mathf.Abs(hidden-low)>.01f||Mathf.Abs(restored-high)>.01f||Mathf.Abs(removed-low)>.01f)
            throw new System.Exception("Resource terrain out of sync");
        var before=surface.sharedMesh;
        cam.orthographicSize=120;
        if(Mathf.Abs(Ground()-low)>.01f||surface.sharedMesh!=before)throw new System.Exception("Zoom changed terrain");
        cam.orthographicSize=8;
        var origin=new Vector2Int(-60,-60);
        var pixels=new Color32[121*121];
        fog.transform.position=new Vector3(.35f,-2.16f,0);
        FogProjector.PaintVisibility(pixels,origin,121);
        for(int i=0;i<pixels.Length;i++){
            Vector2 point=origin+new Vector2Int(i%121,i/121);
            if(pixels[i].r!=(FogProjector.IsVisible(point)?255:FogProjector.IsExplored(point)?125:0))
                throw new System.Exception("Visibility mismatch at "+point);
        }
        Debug.Log("ISLES resource terrain, zoom collider and visibility OK");
        Run("Close");
        for(int i=0;i<10;i++){
            Run("Open",cam,1+i%3);
            Run("Landscape",Vector2.zero,im);
            Run("Refresh",Vector2.zero,im,0f);
            if(proxies.Count!=7||BuildingInstance.AllBuildings.Count!=7)throw new System.Exception("Lost building");
            Run("Close");
        }
        Debug.Log("ISLES 10 cycles OK");
    }
    static void CheckSupport(){
        int checks=0;
        foreach(string guid in UnityEditor.AssetDatabase.FindAssets("t:BuildingData",new[]{"Assets"})){
            var data=UnityEditor.AssetDatabase.LoadAssetAtPath<BuildingData>(UnityEditor.AssetDatabase.GUIDToAssetPath(guid));
            if(!data||data.shipData||data.buildingName=="Steg")continue;
            for(int rot=0;rot<4;rot++)for(int scenario=0;scenario<5;scenario++){
                int w=Mathf.Max(1,rot%2==0?data.width:data.height);
                int d=Mathf.Max(1,rot%2==0?data.height:data.width);
                var p=new Vector2((w+1)%2*.5f,(d+1)%2*.5f);
                float Sample(Vector2Int v)=>scenario switch{
                    0=>.42f,1=>.4f+v.x*.15f+v.y*.07f,2=>v.x>=0?2.45f:.32f,
                    3=>v.y<0?-.19f:.19f,_=>v.x==Mathf.CeilToInt(p.x+w*.5f)?1.8f:.39f};
                float h=IslesView.Support(p,w,d,Sample);
                for(int i=0;i<=w*4;i++)for(int j=0;j<=d*4;j++){
                    Vector2 q=p+new Vector2(i*.25f-w*.5f,j*.25f-d*.5f);
                    float a=Sample(Vector2Int.FloorToInt(q)),b=Sample(Vector2Int.CeilToInt(q));
                    if(h<Mathf.Max(a,b)||Mathf.Min(a,b)<-.2f)throw new System.Exception(data.name+" support "+rot+" "+scenario);
                }
                checks++;
            }
        }
        if(checks==0)throw new System.Exception("No footprints");
        Debug.Log("ISLES SUPPORT "+checks);
    }
}

