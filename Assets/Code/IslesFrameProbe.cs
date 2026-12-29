#if DEVELOPMENT_BUILD || UNITY_EDITOR
using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Copy this single file into the unmodified game for an A/B run with the same camera path.
// Development builds only. F8 starts or aborts. No changes to the game clock or simulation.
[DefaultExecutionOrder(8900)]
public sealed class IslesFrameProbe : MonoBehaviour
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot(){
        if(!Application.isBatchMode)DontDestroyOnLoad(new GameObject("Frame probe").AddComponent<IslesFrameProbe>().gameObject);
    }
    Camera cam;
    CameraController controls;
    Vector3 start;
    int mode,count,slow;
    float zoom;
    bool running,restoreControls;
    double begin,last,total;
    readonly float[] samples=new float[16384];
    void OnDisable(){Stop();}
    void Stop(){
        if(!running)return;
        running=false;
        if(cam){cam.transform.position=start;cam.orthographicSize=zoom;}
        if(controls&&restoreControls)controls.enabled=true;
    }
    void LateUpdate(){
        if(Keyboard.current!=null&&Keyboard.current.f8Key.wasPressedThisFrame){
            if(running){Stop();return;}
            if(!IslandManager.Instance||!IslandManager.Instance.IsGenerated||!Camera.main)return;
            cam=Camera.main;start=cam.transform.position;zoom=cam.orthographicSize;mode=IslesView.CurrentMode;
            controls=UnityEngine.Object.FindAnyObjectByType<CameraController>();
            restoreControls=controls&&controls.enabled;
            if(controls)controls.enabled=false;
            begin=Time.realtimeSinceStartupAsDouble;last=0;total=0;count=slow=0;running=true;
            Debug.Log($"ISLES BENCH start mode={mode} seed={IslandManager.Instance.VisualSeed} center={start} yaw={IslesView.CurrentYaw} size={Screen.width}x{Screen.height} buildings={BuildingInstance.AllBuildings.Count} soldiers={Soldier.ActiveSoldiers.Count} villagers={UnityEngine.Object.FindObjectsByType<Villager>().Length} nodes={IslandManager.Instance.Nodes.Count} night={(DayNightManager.Instance?DayNightManager.Instance.NightFactor:0)}");
        }
        if(!running)return;
        if(!cam||!IslandManager.Instance||!Application.isFocused||mode!=IslesView.CurrentMode){
            Stop();Debug.Log("ISLES BENCH cancelled");return;
        }
        double now=Time.realtimeSinceStartupAsDouble;
        float t=(float)(now-begin)-5f;
        // Warm up for 5 seconds, then two identical 15-second pan and zoom cycles.
        float phase=Mathf.Max(t,0)*Mathf.PI*2f/15;
        cam.transform.position=start+new Vector3(18*Mathf.Sin(phase),8*Mathf.Sin(phase*2),0);
        cam.orthographicSize=8+36*(1-Mathf.Cos(phase));
        if(t<0)return;
        if(last>0&&count<samples.Length){
            float ms=(float)((now-last)*1000);
            samples[count++]=ms;total+=ms;
            if(ms>1000f/30)slow++;
        }
        last=now;
        if(t<30&&count<samples.Length)return;
        Stop();
        if(count==0)return;
        Array.Sort(samples,0,count);
        float P(float fraction)=>samples[Mathf.CeilToInt(fraction*count)-1];
        var pipe=GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        Debug.Log($"ISLES BENCH mode={mode} frames={count} avgFPS={1000*count/total:F1} median={P(.5f):F2}ms p95={P(.95f):F2}ms p99={P(.99f):F2}ms max={samples[count-1]:F2}ms over33ms={100f*slow/count:F1}% endScale={(pipe?pipe.renderScale:1):F2}");
    }
}
#endif
