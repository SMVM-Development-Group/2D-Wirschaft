using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// Hybrid Fog of War Projector combining:
/// - CPU-backed Texture2D for _ExploredTex (works 100% reliably with URP RenderGraph & survives Alt-Tab!)
/// - Throttled 16 FPS live visibility mask camera (Layer 31)
/// - VisibilityDepth() / IsVisible() API powering FogMemory last-seen ghosts!
/// - Clean static reset on Awake/OnDestroy (zero cross-match leaks) & RegisterSingleCell()
/// </summary>
public class FogProjector : MonoBehaviour
{
    private static readonly List<FogRevealer> revealers = new List<FogRevealer>();
    private static readonly HashSet<Vector2Int> exploredCells = new HashSet<Vector2Int>();
    private static int explorationVersion = 0;

    private static Texture2D exploredTexture;
    private static byte[] exploredPixels;
    private static bool exploredDirty;
    private static int exploredResolution = 1024;
    private static float exploredWorldSize = 1000f;

    internal static List<Vector2Int> CaptureLocalExploration() => new List<Vector2Int>(exploredCells);
    public static int ExplorationVersion => explorationVersion;

    [Header("Fog Settings (Preserved Scene Bindings)")]
    [SerializeField] private Material fogMaterial;
    [SerializeField] private int maskResolution = 1024;
    [SerializeField] private float mapSize = 0f;

    private RenderTexture maskTexture;
    private Camera maskCamera;
    private GameObject fogQuad;
    private Material instancedFogMat;

    private const float MaskRenderInterval = 0.06f; // ~16 FPS
    private const float ExploredApplyInterval = 0.14f;
    private float maskRenderTimer;
    private readonly List<Vector3> maskVision = new();
    private int maskVersion = -1;
    private float exploredApplyTimer;

    public static bool IsExplored(Vector2 pos)
    {
        return exploredCells.Contains(new Vector2Int(Mathf.RoundToInt(pos.x), Mathf.RoundToInt(pos.y)));
    }

    /// <summary>
    /// Distance inside the nearest active local FogRevealer's vision circle (>0 visible, <0 outside).
    /// Used by FogMemory to freeze/unfreeze and purge enemy last-seen ghosts cleanly!
    /// </summary>
    public static float VisibilityDepth(Vector2 pos) => QueryDepth(pos, false);

    private static float QueryDepth(Vector2 pos, bool stopWhenVisible)
    {
        float best = float.NegativeInfinity;
        for (int i = revealers.Count - 1; i >= 0; i--)
        {
            FogRevealer r = revealers[i];
            if (r == null)
            {
                revealers.RemoveAt(i);
                continue;
            }
            if (!r.isLocalPlayer || !r.isActiveAndEnabled) continue;

            float rad = r.radius;
            float depth = rad - Vector2.Distance(pos, r.transform.position);
            if (stopWhenVisible && depth >= 0f) return depth;
            if (depth > best) best = depth;
        }
        return best;
    }

    public static bool IsVisible(Vector2 pos) => QueryDepth(pos, true) >= 0f;

    internal static bool VisionChanged(List<Vector3> state, ref int version)
    {
        bool changed = version != explorationVersion;
        version = explorationVersion;
        int n = 0;
        foreach (var r in revealers)
        {
            if (!r || !r.isLocalPlayer || !r.isActiveAndEnabled || r.radius < 0) continue;
            Vector3 sample = r.transform.position;
            sample.z = r.radius;
            if (n == state.Count) { state.Add(sample); changed = true; }
            else if (!state[n].Equals(sample)) { state[n] = sample; changed = true; }
            n++;
        }
        if (n < state.Count) { state.RemoveRange(n, state.Count - n); changed = true; }
        return changed;
    }

    internal static bool VisibleIn(List<Vector3> samples, Vector2 p)
    {
        for (int i = samples.Count - 1; i >= 0; i--)
        {
            var r = samples[i];
            if (Mathf.Abs(p.x - r.x) <= r.z && Mathf.Abs(p.y - r.y) <= r.z && Vector2.Distance(p, r) <= r.z)
                return true;
        }
        return false;
    }

    internal static event System.Action<Vector2Int> CellDiscovered;

    // Editor reference check uses exactly the same rasterizer as the 3D view.
    public static void PaintVisibility(Color32[] map, Vector2Int origin, int width)
    {
        var discs = new List<Vector3>();
        int version = -1;
        VisionChanged(discs, ref version);
        var bytes = new byte[width * width];
        CopyExplored(bytes, origin, width);
        PaintSight(bytes, origin, width, discs);
        for (int i = 0; i < bytes.Length; i++) map[i].r = bytes[i];
    }

    internal static void CopyExplored(byte[] map, Vector2Int origin, int width)
    {
        foreach (var cell in exploredCells)
        {
            var p = cell - origin;
            if ((uint)p.x < width && (uint)p.y < width) map[p.y * width + p.x] = 125;
        }
    }

    internal static void PaintSight(byte[] map, Vector2Int origin, int width, List<Vector3> discs)
    {
        foreach (var r in discs)
        {
            Vector2 center = r;
            float radius = r.z;
            int left = Mathf.Max(origin.x, Mathf.CeilToInt(center.x - radius));
            int right = Mathf.Min(origin.x + width - 1, Mathf.FloorToInt(center.x + radius));
            int bottom = Mathf.Max(origin.y, Mathf.CeilToInt(center.y - radius));
            int top = Mathf.Min(origin.y + width - 1, Mathf.FloorToInt(center.y + radius));
            for (int y = bottom; y <= top; y++)
            {
                // A circle covers one contiguous span. Test the two boundaries with
                // the original distance rule, including exact tangencies.
                int lo = left, hi = right;
                while (lo <= hi && Vector2.Distance(center, new Vector2(lo, y)) > radius) lo++;
                while (hi > lo && Vector2.Distance(center, new Vector2(hi, y)) > radius) hi--;
                int row = (y - origin.y) * width - origin.x;
                for (int x = lo; x <= hi; x++) map[row + x] = 255;
            }
        }
    }

    public static void RegisterSingleCell(Vector2Int cell)
    {
        if (exploredCells.Add(cell))
        {
            explorationVersion++;
            CellDiscovered?.Invoke(cell);
            PaintExploredCell(cell);
        }
    }

    public static void RegisterExploration(Vector2 center, float radius)
    {
        if (radius <= 0f) return;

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
                    Vector2Int cell = new Vector2Int(cx + x, cy + y);
                    if (exploredCells.Add(cell))
                    {
                        explorationVersion++;
                        CellDiscovered?.Invoke(cell);
                        PaintExploredCell(cell);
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

    private static void PaintExploredCell(Vector2Int cell)
    {
        if (exploredPixels == null || exploredResolution <= 0) return;

        float res = exploredResolution;
        float size = exploredWorldSize;

        int x0 = Mathf.FloorToInt(((cell.x - 0.65f) / size + 0.5f) * res);
        int x1 = Mathf.CeilToInt(((cell.x + 0.65f) / size + 0.5f) * res);
        int y0 = Mathf.FloorToInt(((cell.y - 0.65f) / size + 0.5f) * res);
        int y1 = Mathf.CeilToInt(((cell.y + 0.65f) / size + 0.5f) * res);

        if (x1 <= x0) x1 = x0 + 1;
        if (y1 <= y0) y1 = y0 + 1;

        x0 = Mathf.Clamp(x0, 0, exploredResolution - 1);
        x1 = Mathf.Clamp(x1, 0, exploredResolution);
        y0 = Mathf.Clamp(y0, 0, exploredResolution - 1);
        y1 = Mathf.Clamp(y1, 0, exploredResolution);

        for (int py = y0; py < y1; py++)
        {
            int row = py * exploredResolution;
            for (int px = x0; px < x1; px++)
            {
                exploredPixels[row + px] = 255;
            }
        }
        exploredDirty = true;
    }

    private static void RepaintAllExplored()
    {
        if (exploredTexture == null || exploredPixels == null) return;
        System.Array.Clear(exploredPixels, 0, exploredPixels.Length);

        foreach (Vector2Int cell in exploredCells)
        {
            PaintExploredCell(cell);
        }

        exploredTexture.SetPixelData(exploredPixels, 0);
        exploredTexture.Apply(false);
        exploredDirty = false;
    }

    private void Awake()
    {
        exploredCells.Clear();
        revealers.RemoveAll(r => r == null);
        explorationVersion = 0;
        exploredDirty = false;
    }

    private void Start()
    {
        // Re-register any FogRevealer that enabled before FogProjector
        FogRevealer[] existing = FindObjectsByType<FogRevealer>();
        for (int i = 0; i < existing.Length; i++) AddRevealer(existing[i]);

        if (GridManager.Instance != null)
        {
            int gridSize = GridManager.Instance.GetGridSize();
            mapSize = Mathf.Clamp(gridSize * 1.15f, 600f, 1600f);
        }
        else
        {
            mapSize = mapSize > 100f ? Mathf.Clamp(mapSize, 600f, 1600f) : 900f;
        }

        SetupFog();
        RepaintAllExplored();
    }

    private void OnDestroy()
    {
        if (maskTexture != null) { maskTexture.Release(); Destroy(maskTexture); }
        if (exploredTexture != null) { Destroy(exploredTexture); exploredTexture = null; }
        if (instancedFogMat != null) Destroy(instancedFogMat);
        exploredPixels = null;
        exploredCells.Clear();
        revealers.Clear();
    }

    private void SetupFog()
    {
        if (fogMaterial == null)
        {
            Shader fogShader = Shader.Find("Custom/CloudFogShader");
            Shader fallback = fogShader != null ? fogShader : UITheme.FindSafeShader("Sprites/Default", "Unlit/Texture");
            if (fallback == null) { enabled = false; return; }
            fogMaterial = new Material(fallback);
            if (fogShader == null) fogMaterial.color = new Color(0.12f, 0.14f, 0.18f, 0.72f);
        }

        int maskRes = Mathf.Clamp(maskResolution, 512, PointerInput.Mobile ? 1024 : 2048);
        // The visibility shader only reads red. Keep a fallback for older GPUs.
        var maskFormat = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.R8)
            ? RenderTextureFormat.R8 : RenderTextureFormat.ARGB32;
        maskTexture = new RenderTexture(maskRes, maskRes, 16, maskFormat, RenderTextureReadWrite.Linear);
        maskTexture.filterMode = FilterMode.Bilinear;
        maskTexture.Create();

        exploredResolution = Mathf.Min(maskRes, 1024);
        exploredWorldSize = mapSize;
        // R8 single-channel texture cuts GPU upload bandwidth by 4x (1 MB vs 4 MB)!
        exploredTexture = new Texture2D(exploredResolution, exploredResolution, TextureFormat.R8, false);
        exploredTexture.filterMode = FilterMode.Bilinear;
        exploredTexture.wrapMode = TextureWrapMode.Clamp;
        exploredPixels = new byte[exploredResolution * exploredResolution];

        CreateMaskCamera();

        Camera mainCamera = Camera.main;
        if (mainCamera != null)
        {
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
        maskCamera.enabled = false; // Manually rendered at ~16 FPS in Update
    }

    private void CreateFogOverlay()
    {
        fogQuad = GameObject.CreatePrimitive(PrimitiveType.Quad);
        fogQuad.name = "FogOverlay";
        fogQuad.transform.SetParent(transform);
        fogQuad.transform.position = new Vector3(0f, 0f, -5f);
        // Oversized seamless cloud sheet extends far past map edges (eliminates flat grey side borders!)
        fogQuad.transform.localScale = new Vector3(mapSize * 4f, mapSize * 4f, 1f);
        Destroy(fogQuad.GetComponent<MeshCollider>());

        Renderer fogRenderer = fogQuad.GetComponent<Renderer>();
        if (fogRenderer == null) return;

        // Draw above world sprites, even when their sorting order is positive.
        fogRenderer.sortingOrder = 1000;
        instancedFogMat = new Material(fogMaterial);
        if (GridManager.Instance) GridManager.Instance.ConfigureMobileSurface(instancedFogMat);
        fogRenderer.material = instancedFogMat;

        if (instancedFogMat.HasProperty("_MaskTex")) instancedFogMat.SetTexture("_MaskTex", maskTexture);
        if (instancedFogMat.HasProperty("_ExploredTex")) instancedFogMat.SetTexture("_ExploredTex", exploredTexture);
        if (instancedFogMat.HasProperty("_MapSize")) instancedFogMat.SetFloat("_MapSize", mapSize);
    }

    // The mask and explored GPU texture are only sampled by the 2D overlay.
    // Read the requested mode too, so the first frame back in 2D is up to date.
    private void LateUpdate()
    {
        if (IslesView.IsActive3D && IslesView.CurrentMode != 0 && IslandManager.Instance && IslandManager.Instance.IsGenerated)
        {
            maskRenderTimer = exploredApplyTimer = 0f;
            maskVersion = -1;
            return;
        }
        if (maskCamera != null)
        {
            maskRenderTimer -= Time.unscaledDeltaTime;
            if (maskRenderTimer <= 0f)
            {
                maskRenderTimer = MaskRenderInterval;
                // Reuse a stationary mask, but always redraw on returning from 3D
                // or after the browser loses the render target.
                if (!PointerInput.Mobile || VisionChanged(maskVision, ref maskVersion) || !maskTexture.IsCreated())
                    maskCamera.Render();
            }
        }

        if (exploredDirty && exploredTexture != null && exploredPixels != null)
        {
            exploredApplyTimer -= Time.unscaledDeltaTime;
            if (exploredApplyTimer <= 0f)
            {
                exploredApplyTimer = ExploredApplyInterval;
                exploredTexture.SetPixelData(exploredPixels, 0);
                exploredTexture.Apply(false);
                exploredDirty = false;
            }
        }
    }
}
