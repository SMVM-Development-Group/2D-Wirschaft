using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using System.Linq;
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
        if(EditorApplication.timeSinceStartup-SessionState.GetFloat(Key+"time",0)>150){Debug.LogError("ISLES timeout");EditorApplication.Exit(2);return;}
        if(!Application.isPlaying||!IslandManager.Instance||!IslandManager.Instance.IsGenerated||Time.frameCount<frame+10)return;
        frame=Time.frameCount;
        int[] ids=BuildingInstance.AllBuildings.Select(b=>b.netId).OrderBy(n=>n).ToArray();
        var health=BuildingInstance.AllBuildings.OrderBy(b=>b.netId).Select(b=>b.currentHP).ToArray();
        if(buildings==null){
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
        if(++cycles>20){SessionState.SetBool(Key,false);EditorApplication.Exit(0);return;}
        IslesView.TestMode=three?0:1+cycles/2%3;
    }
    static void CheckResourceScale(){
        var view=Object.FindAnyObjectByType<IslesView>();
        var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        var proxies=(System.Collections.IDictionary)typeof(IslesView).GetField("proxies",flags).GetValue(view);
        var refresh=typeof(IslesView).GetMethod("Refresh",flags);
        var walker=Object.FindObjectsByType<Villager>().First(v=>v.isLocal&&v.Exposed);
        var original=walker.transform.position;
        var targets=proxies.Keys.OfType<SpriteRenderer>().GroupBy(r=>IslandManager.GetResourceType(r.transform.position)).Select(g=>g.First()).ToArray();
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
