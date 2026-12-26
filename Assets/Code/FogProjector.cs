using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// Overhauled Fog of War Projector.
/// Fixes:
/// - IndexFormat.UInt32 on ExploredMesh (fixes 16-bit vertex overflow on frame 1!)
/// - Strips BOTH Layer 30 (ExploredMesh) AND Layer 31 (MaskIndicator) from Camera.main!
/// - Clears static exploredCells & revealers cleanly on Awake/OnDestroy (no cross-match leaks!)
/// - Releases RenderTextures & Meshes cleanly on OnDestroy
/// - Throttles ExploredMesh rebuilds to max 4Hz and ONLY calls exploredCamera.Render() when dirty!
/// - Adds RegisterSingleCell() for instant colony island reveal.
/// </summary>
public class FogProjector : MonoBehaviour
{
    private static readonly List<FogRevealer> revealers = new List<FogRevealer>();
    private static readonly HashSet<Vector2Int> exploredCells = new HashSet<Vector2Int>();
    private static int explorationVersion = 0;

    [Header("Fog Settings (Preserved Scene Bindings)")]
    [SerializeField] private Material fogMaterial;
    [SerializeField] private int maskResolution = 1024;
    [SerializeField] private float mapSize = 2000f;

    private RenderTexture maskTexture;
    private RenderTexture exploredTexture;
    private Camera maskCamera;
    private Camera exploredCamera;
    private GameObject fogQuad;

    private GameObject exploredMeshObj;
    private Mesh exploredMesh;
    private Material exploredMeshMat;
    private int cachedExploredVersion = -1;
    private float nextRebuildAllowedTime;

    public static bool IsExplored(Vector2 pos)
    {
        return exploredCells.Contains(new Vector2Int(Mathf.RoundToInt(pos.x), Mathf.RoundToInt(pos.y)));
    }

    public static void RegisterSingleCell(Vector2Int cell)
    {
        if (exploredCells.Add(cell)) explorationVersion++;
    }

    public static void RegisterExploration(Vector2 center, float radius)
    {
        int r = Mathf.CeilToInt(radius);
        float rSq = radius * radius;
        int cx = Mathf.RoundToInt(center.x);
        int cy = Mathf.RoundToInt(center.y);

        for (int x = -r; x <= r; x++)
        {
            for (int y = -r; y <= r; y++)
            {
                if (x * x + y * y <= rSq)
                {
                    if (exploredCells.Add(new Vector2Int(cx + x, cy + y)))
                    {
                        explorationVersion++;
                    }
                }
            }
        }
    }

    public static void AddRevealer(FogRevealer r)
    {
        if (r != null && !revealers.Contains(r)) revealers.Add(r);
    }

    public static void RemoveRevealer(FogRevealer r)
    {
        revealers.Remove(r);
    }

    private void Awake()
    {
        exploredCells.Clear();
        revealers.Clear();
        explorationVersion = 0;
        cachedExploredVersion = -1;
    }

    private void Start()
    {
        if (GridManager.Instance != null)
        {
            int gridSize = GridManager.Instance.GetGridSize();
            mapSize = Mathf.Clamp(gridSize * 1.15f, 600f, 1600f);
        }
        else
        {
            mapSize = Mathf.Clamp(mapSize, 600f, 1600f);
        }

        SetupFog();
    }

    private void OnDestroy()
    {
        if (maskTexture != null) { maskTexture.Release(); Destroy(maskTexture); }
        if (exploredTexture != null) { exploredTexture.Release(); Destroy(exploredTexture); }
        if (exploredMesh != null) Destroy(exploredMesh);
        if (exploredMeshMat != null) Destroy(exploredMeshMat);
        exploredCells.Clear();
        revealers.Clear();
    }

    private void SetupFog()
    {
        if (fogMaterial == null)
        {
            Shader fogShader = Shader.Find("Custom/CloudFogShader");
            Shader fallback = fogShader ?? Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Texture");
            if (fallback == null) { enabled = false; return; }
            fogMaterial = new Material(fallback);
            if (fogShader == null) fogMaterial.color = new Color(0.12f, 0.14f, 0.18f, 0.72f);
        }

        maskTexture = new RenderTexture(maskResolution, maskResolution, 16, RenderTextureFormat.ARGB32);
        maskTexture.filterMode = FilterMode.Bilinear;
        maskTexture.Create();

        exploredTexture = new RenderTexture(maskResolution, maskResolution, 0, RenderTextureFormat.ARGB32);
        exploredTexture.filterMode = FilterMode.Bilinear;
        exploredTexture.Create();
        RenderTexture prev = RenderTexture.active;
        RenderTexture.active = exploredTexture;
        GL.Clear(true, true, Color.clear);
        RenderTexture.active = prev;

        CreateMaskCamera();
        CreateExploredCamera();

        Camera mainCamera = Camera.main;
        if (mainCamera != null)
        {
            // Strip BOTH Layer 30 (ExploredMesh) AND Layer 31 (Live Fog Masks)!
            mainCamera.cullingMask &= ~((1 << 30) | (1 << 31));
        }

        CreateFogOverlay();
    }

    private void CreateMaskCamera()
    {
        GameObject camObj = new GameObject("FogMaskCamera");
        camObj.transform.SetParent(transform);
        camObj.transform.position = new Vector3(0f, 0f, -50f);
        maskCamera = camObj.AddComponent<Camera>();
        maskCamera.orthographic = true;
        maskCamera.orthographicSize = mapSize * 0.5f;
        maskCamera.targetTexture = maskTexture;
        maskCamera.clearFlags = CameraClearFlags.SolidColor;
        maskCamera.backgroundColor = Color.black;
        maskCamera.cullingMask = 1 << 31;
        maskCamera.depth = -2;
    }

    private void CreateExploredCamera()
    {
        GameObject camObj = new GameObject("ExploredMaskCamera");
        camObj.transform.SetParent(transform);
        camObj.transform.position = new Vector3(0f, 0f, -49f);
        exploredCamera = camObj.AddComponent<Camera>();
        exploredCamera.orthographic = true;
        exploredCamera.orthographicSize = mapSize * 0.5f;
        exploredCamera.targetTexture = exploredTexture;
        exploredCamera.clearFlags = CameraClearFlags.SolidColor;
        exploredCamera.backgroundColor = Color.clear;
        exploredCamera.cullingMask = 1 << 30;
        exploredCamera.depth = -3;
        exploredCamera.enabled = false; // Manually rendered ONLY when exploration changes!
    }

    private void CreateFogOverlay()
    {
        fogQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        fogQuad.name = "FogOverlay";
        fogQuad.transform.SetParent(transform);
        fogQuad.transform.position = new Vector3(0f, 0f, -5f);
        fogQuad.transform.localScale = new Vector3(mapSize, mapSize, 1f);
        Destroy(fogQuad.GetComponent<MeshCollider>());

        Renderer fogRenderer = fogQuad.GetComponent<Renderer>();
        if (fogRenderer == null) return;

        Material instancedMat = new Material(fogMaterial);
        fogRenderer.material = instancedMat;

        if (instancedMat.HasProperty("_MaskTex")) instancedMat.SetTexture("_MaskTex", maskTexture);
        if (instancedMat.HasProperty("_ExploredTex")) instancedMat.SetTexture("_ExploredTex", exploredTexture);

        Texture2D fog1 = Resources.Load<Texture2D>("Textures/Fog1") ?? Resources.Load<Texture2D>("Fog1");
        Texture2D fog2 = Resources.Load<Texture2D>("Textures/Fog2") ?? Resources.Load<Texture2D>("Fog2");
        if (fog1 != null && instancedMat.HasProperty("_MainTex")) instancedMat.SetTexture("_MainTex", fog1);
        if (fog2 != null && instancedMat.HasProperty("_DetailTex")) instancedMat.SetTexture("_DetailTex", fog2);
    }

    private void Update()
    {
        if (exploredTexture == null || exploredCamera == null) return;

        if (explorationVersion != cachedExploredVersion && Time.unscaledTime >= nextRebuildAllowedTime)
        {
            cachedExploredVersion = explorationVersion;
            nextRebuildAllowedTime = Time.unscaledTime + 0.25f;
            RebuildExploredMesh();
            exploredCamera.Render();
        }
    }

    private void RebuildExploredMesh()
    {
        if (exploredCells.Count == 0) return;

        if (exploredMeshObj == null)
        {
            exploredMeshObj = new GameObject("ExploredMesh");
            exploredMeshObj.layer = 30;
            exploredMeshObj.transform.SetParent(transform);
            exploredMeshObj.transform.position = Vector3.zero;
            exploredMeshObj.AddComponent<MeshFilter>();
            MeshRenderer mr = exploredMeshObj.AddComponent<MeshRenderer>();
            exploredMeshMat = new Material(Shader.Find("Unlit/Color"));
            exploredMeshMat.color = Color.white;
            mr.sharedMaterial = exploredMeshMat;
        }

        int count = exploredCells.Count;
        Vector3[] verts = new Vector3[count * 4];
        int[] tris = new int[count * 6];

        int vi = 0;
        int ti = 0;
        foreach (Vector2Int cell in exploredCells)
        {
            float cx = cell.x;
            float cy = cell.y;
            verts[vi]     = new Vector3(cx - 0.55f, cy - 0.55f, 0f);
            verts[vi + 1] = new Vector3(cx + 0.55f, cy - 0.55f, 0f);
            verts[vi + 2] = new Vector3(cx + 0.55f, cy + 0.55f, 0f);
            verts[vi + 3] = new Vector3(cx - 0.55f, cy + 0.55f, 0f);

            tris[ti]     = vi;
            tris[ti + 1] = vi + 1;
            tris[ti + 2] = vi + 2;
            tris[ti + 3] = vi;
            tris[ti + 4] = vi + 2;
            tris[ti + 5] = vi + 3;

            vi += 4;
            ti += 6;
        }

        if (exploredMesh == null)
        {
            exploredMesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        }
        else
        {
            exploredMesh.Clear();
            exploredMesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        }

        exploredMesh.vertices = verts;
        exploredMesh.triangles = tris;
        exploredMeshObj.GetComponent<MeshFilter>().sharedMesh = exploredMesh;
    }
}
