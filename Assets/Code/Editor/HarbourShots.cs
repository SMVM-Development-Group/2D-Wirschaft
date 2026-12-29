using UnityEngine;
using UnityEditor;
using UnityEditor.SceneManagement;
using System.IO;
using System.Linq;

[InitializeOnLoad]
public static class HarbourShots {
    const string Key="Isles.HarbourShots";
    static int step, next;
    static Vector2 home;
    public static void Start(){
        if(!Application.isBatchMode)return;
        EditorSceneManager.OpenScene("Assets/Scenes/GameScene.unity");
        SessionState.SetBool(Key,true);
        SessionState.SetFloat(Key+"start",(float)EditorApplication.timeSinceStartup);
        EditorApplication.EnterPlaymode();
    }
    static HarbourShots(){
        if(!Application.isBatchMode)return;
        if(SessionState.GetBool(Key,false)) IslesView.TestMode=3;
        EditorApplication.update+=Tick;
    }
    static void Tick(){
        if(!SessionState.GetBool(Key,false))return;
        try{
            if(EditorApplication.timeSinceStartup-SessionState.GetFloat(Key+"start",0)>135){EditorApplication.Exit(2);return;}
            if(!Application.isPlaying||!IslandManager.Instance||!IslandManager.Instance.IsGenerated||Time.frameCount<next+12)return;
            next=Time.frameCount;
            var cam=Camera.main;
            if(step==0){
                Object.FindAnyObjectByType<CameraController>().enabled=false;
                home=GameManager.Instance.LocalHomeIslandPos;
                Debug.Log("PHOTO home "+home+" DXR "+SystemInfo.supportsInlineRayTracing);
                var assets=AssetDatabase.FindAssets("t:BuildingData").Select(id=>AssetDatabase.LoadAssetAtPath<BuildingData>(AssetDatabase.GUIDToAssetPath(id))).ToList();
                var cells=IslandManager.GetAllLandCells().OrderBy(v=>(v-home).sqrMagnitude).Take(1000).ToArray();
                foreach(string name in new[]{"Farm","Großes Haus","Kaserne","Turm","Kleines Haus","Viehhof","Holzhütte","Turm","Kleines Haus","Farm","Großes Haus","Kleines Haus","Turm","Kleines Haus","Farm","Kleines Haus","Turm"}){
                    var data=assets.FirstOrDefault(b=>b.buildingName==name);
                    if(!data)continue;
                    foreach(var cell in cells){
                        if((cell-home).magnitude>19)break;
                        bool free=true;
                        for(int x=-1;x<=data.width;x++)for(int y=-1;y<=data.height;y++){
                            var p=cell+new Vector2(x,y);
                            if(!IslandManager.IsLand(p)||BuildingManager.IsOccupied(p))free=false;
                        }
                        if(!free)continue;
                        var pos=cell+new Vector2(data.width-1,data.height-1)*.5f;
                        BuildingManager.Instance.SpawnBuilding(data,pos,startConstructed:true);
                        Debug.Log("PHOTO "+name+" "+(pos-home));
                        break;
                    }
                }
                var water=BuildingManager.FindNearestWaterCell(Vector2Int.RoundToInt(home));
                var dir=((Vector2)water-home).normalized;
                for(int j=-1;j<=1;j++){
                    var pos=Vector2Int.RoundToInt(water+dir*4+Vector2.Perpendicular(dir)*j*4);
                    if(!IslandManager.IsLand(pos))BuildingManager.Instance.SpawnBuilding(Resources.Load<BuildingData>("BuildingData/"+new[]{"Small","Large","Medium"}[j+1]+"Ship"),pos,startConstructed:true);
                }
                Debug.Log("PHOTO water "+(water-home));
                var fog=new GameObject("Photo vision").AddComponent<FogRevealer>();
                fog.transform.position=home;fog.radius=40;fog.isLocalPlayer=true;FogProjector.AddRevealer(fog);
            }
            if(step>0)Capture(GameObject.Find("Strategy").GetComponent<Camera>());
            if(step==5){EditorApplication.Exit(0);return;}
            Vector2 offset=new[]{Vector2.zero,new Vector2(1,1),new Vector2(-2,1),new Vector2(1,-2),Vector2.zero}[step];
            cam.transform.position=new Vector3(home.x+offset.x,home.y+offset.y,cam.transform.position.z);
            cam.orthographicSize=new[]{12f,6f,5f,7f,9f}[step];
            IslesView.Orbit(cam,Vector2.zero,true);
            IslesView.Orbit(cam,new Vector2(new[]{25,-40,65,155,-110}[step]*4,new[]{30,95,85,50,80}[step]));
            step++;
        }catch(System.Exception e){Debug.LogException(e);EditorApplication.Exit(1);}
    }
    static void Capture(Camera c){
        var rt=RenderTexture.GetTemporary(2560,1440,24);
        var old=RenderTexture.active;
        var target=c.targetTexture;
        c.targetTexture=rt;c.Render();RenderTexture.active=rt;
        var t=new Texture2D(rt.width,rt.height,TextureFormat.RGB24,false);
        t.ReadPixels(new Rect(0,0,rt.width,rt.height),0,0);t.Apply();
        File.WriteAllBytes("Promo/Isles-"+step+".png",t.EncodeToPNG());
        c.targetTexture=target;RenderTexture.active=old;RenderTexture.ReleaseTemporary(rt);Object.Destroy(t);
    }
}
