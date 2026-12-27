using System;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;
public static class TouchSmokeCheck
{
    static void Call(object obj, string name) => obj.GetType().GetMethod(name,BindingFlags.NonPublic|BindingFlags.Instance).Invoke(obj,null);
    public static void Run()
    {
        typeof(PointerInput).GetField("mobileBrowser",BindingFlags.NonPublic|BindingFlags.Static).SetValue(null,true);
        var g=new GameObject("Smoke");
        var sm=g.AddComponent<SelectionManager>();
        Call(sm,"Awake");
        var ui=g.AddComponent<Player_UI>();
        Call(ui,"Awake");
        Call(ui,"Start");
        Button Find(string name) => Array.Find(ui.HudCanvas.GetComponentsInChildren<Button>(true),b=>b.name==name);
        if(Find("SchoolModeToggleBtn")!=null || Find("OpenGameWindowBtn")!=null) throw new Exception("desktop");
        Find("Truppen").onClick.Invoke();
        Find("Rahmen").onClick.Invoke();
        Find("Erweitern").onClick.Invoke();
        if(!sm.TouchBox || !sm.TouchAdd) throw new Exception("selection");
        Find("Abwahl").onClick.Invoke();
        if(sm.TouchBox || sm.TouchAdd) throw new Exception("reset");
        Canvas.ForceUpdateCanvases();
        Debug.Log("TOUCH_SMOKE_OK "+ui.HudCanvas.GetComponentsInChildren<Button>(true).Length);
    }
}
