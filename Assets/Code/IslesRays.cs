using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public sealed partial class IslesView
{
    internal static void Arrive(float progress)
    {
        if (!active) return;
        active.pitch = Mathf.Lerp(79, DefaultPitch, progress);
        active.yaw = Mathf.Lerp(-28, 0, progress);
    }

    const string RayKey = "Graphics.CoastDXR";
    public static bool RaysSupported => !rayFailed && SystemInfo.graphicsDeviceType == GraphicsDeviceType.Direct3D12
        && SystemInfo.supportsInlineRayTracing;
    static bool rayFailed;
    public static bool RaysRequested => PlayerPrefs.GetInt(RayKey, 0) == 1;
    public static void SetRays(bool on)
    {
        PlayerPrefs.SetInt(RayKey, on && RaysSupported ? 1 : 0);
        PlayerPrefs.Save();
    }
    RayTracingAccelerationStructure coastScene;
    readonly List<MeshRenderer> rayMeshes = new();
    void ReleaseRays()
    {
        if (coastScene == null) return;
        if (ground) ground.DisableKeyword("ISLES_DXR");
        if (water) water.DisableKeyword("ISLES_DXR");
        coastScene.Dispose();
        coastScene = null;
        rayMeshes.Clear();
    }
    void UpdateRays()
    {
        if (mode != 3 || !RaysRequested || !RaysSupported) { ReleaseRays(); return; }
        try
        {
            coastScene ??= new RayTracingAccelerationStructure();
            coastScene.ClearInstances();
            world.GetComponentsInChildren(false, rayMeshes);
            foreach (var mesh in rayMeshes)
            {
                if (!mesh.enabled || mesh.forceRenderingOff || !mesh.sharedMaterial ||
                    mesh.sharedMaterial.shader == ground.shader || mesh.sharedMaterial.renderQueue > 2500 ||
                    !mesh.TryGetComponent<MeshFilter>(out var filter) || !filter.sharedMesh || filter.sharedMesh.vertexCount == 0) continue;
                var mat = mesh.sharedMaterial;
                Color32 color = mat.HasProperty("_BaseColor") ? mat.GetColor("_BaseColor") : new Color(.32f,.21f,.12f);
                uint tint = (uint)(color.r | color.g << 8 | color.b << 16);
                coastScene.AddInstance(mesh, null, false, false, 255u, tint);
            }
            coastScene.Build();
            Shader.SetGlobalRayTracingAccelerationStructure("_IslesScene", coastScene);
            ground.EnableKeyword("ISLES_DXR");
            water.EnableKeyword("ISLES_DXR");
        }
        catch (System.Exception exception)
        {
            rayFailed = true;
            ReleaseRays();
            SetRays(false);
            Debug.LogWarning("DXR deaktiviert: " + exception.Message);
        }
    }
}
