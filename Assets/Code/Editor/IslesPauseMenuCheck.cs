using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

// Run with Unity -batchmode -nographics -executeMethod IslesPauseMenuCheck.Start.
// This smoke check uses Temp/IslesPauseMenuCheck rather than the player's saved games.
[InitializeOnLoad]
public static class IslesPauseMenuCheck
{
    const string Key = "IslesPauseMenuCheck.active";
    static int openedFrame = -1;
    static IslesPauseMenuCheck() { if (Application.isBatchMode) EditorApplication.update += Check; }
    public static void Start()
    {
        if (!Application.isBatchMode) return;
        SessionState.SetBool(Key,true);
        SessionState.SetFloat(Key+"time",(float)EditorApplication.timeSinceStartup);
        EditorSceneManager.OpenScene("Assets/Scenes/GameScene.unity");
        EditorApplication.EnterPlaymode();
    }
    static void Check()
    {
        if (!SessionState.GetBool(Key,false)) return;
        if (EditorApplication.timeSinceStartup - SessionState.GetFloat(Key+"time",0) > 90) { Finish(false,"timeout"); return; }
        if (!Application.isPlaying || !Player_UI.Instance || !IslandManager.Instance || !IslandManager.Instance.IsGenerated) return;
        try
        {
            var saveType = typeof(GameManager).Assembly.GetType("LocalSave",true);
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            if (!(bool)saveType.GetProperty("Available",flags).GetValue(null)) return;
            if (openedFrame < 0)
            {
                string folder = Path.GetFullPath(Path.Combine("Temp","IslesPauseMenuCheck",Guid.NewGuid().ToString("N")));
                saveType.GetField("EditorTestFolder",flags).SetValue(null,folder);
                Player_UI.Instance.TogglePauseMenu(); openedFrame=Time.frameCount; return;
            }
            if (Time.frameCount < openedFrame + 8) return;
            var menu = GameObject.Find("PauseWindow");
            if (!menu) throw new Exception("Pause menu missing");
            var rect = (RectTransform)menu.transform;
            var buttons = menu.GetComponentsInChildren<Button>(true);
            foreach(var tab in buttons.Where(b=>b.name.StartsWith("Tab_")))
            {
                tab.onClick.Invoke(); Canvas.ForceUpdateCanvases();
                var body = rect.Find("Content"); var active = body.GetComponentsInChildren<ScrollRect>().Single();
                LayoutRebuilder.ForceRebuildLayoutImmediate(active.content); Canvas.ForceUpdateCanvases();
                if (active.viewport.rect.height < 300) throw new Exception("Content collapsed: "+active.viewport.rect.height);
                float previous = float.PositiveInfinity;
                foreach(RectTransform row in active.content)
                {
                    var corners=new Vector3[4];row.GetWorldCorners(corners);
                    if (corners[1].y > previous + 1) throw new Exception("Rows overlap: "+tab.name+"/"+row.name);
                    previous=corners[0].y;
                    if(row.rect.height<20)throw new Exception("Row too short: "+row.name);
                }
                Debug.Log("PAUSE MENU layout OK: "+tab.name+" viewport="+active.viewport.rect.height+" content="+active.content.rect.height);
            }
            var save = buttons.Single(b => b.name=="SaveBtn");
            if (!save.interactable) throw new Exception("Save disabled directly in local GameScene");
            save.onClick.Invoke();
            var status = rect.Find("SaveStatus").GetComponent<TextMeshProUGUI>().text;
            var snapshot = saveType.GetMethod("Load",flags).Invoke(null,new object[]{false});
            if(snapshot==null || status!="Lokal gespeichert")throw new Exception("Save failed: "+status);
            Debug.Log("PAUSE MENU local save roundtrip OK");
            Finish(true,"layout and save");
        }
        catch(Exception ex){Finish(false,ex.ToString());}
    }
    static void Finish(bool ok,string message)
    {
        SessionState.SetBool(Key,false);
        if(ok) Debug.Log("ISLES PAUSE CHECK PASSED: "+message); else Debug.LogError("ISLES PAUSE CHECK FAILED: "+message);
        EditorApplication.Exit(ok?0:1);
    }
}
