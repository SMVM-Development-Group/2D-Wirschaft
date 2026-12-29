using UnityEngine;

/// <summary>
/// Fog of War vision revealer.
/// CRITICAL: isLocalPlayer defaults to FALSE and OnEnable() never explores on its own,
/// so AddComponent&lt;FogRevealer&gt;() on enemy units/buildings NEVER leaks enemy islands into Fog of War!
/// Always call Configure(isLocal, revealRadius) after adding.
/// </summary>
public class FogRevealer : MonoBehaviour
{
    public float radius = 7f;
    public bool isLocalPlayer = false;

    private GameObject maskObj;
    private Vector2 lastExploredPos;
    private bool hasExploredInitial;
    private static Texture2D maskCircleTexture;
    private static Material sharedMaskMat;

    private static Material GetSharedMaskMaterial()
    {
        if (sharedMaskMat != null) return sharedMaskMat;
        Shader maskShader = UITheme.FindSafeShader("Unlit/Transparent", "Sprites/Default");
        sharedMaskMat = new Material(maskShader);
        sharedMaskMat.mainTexture = GetMaskCircleTexture();
        sharedMaskMat.color = Color.white;
        sharedMaskMat.renderQueue = 3000;
        return sharedMaskMat;
    }

    /// <summary>
    /// Safely configures ownership and vision radius without ever leaking enemy terrain.
    /// </summary>
    public void Configure(bool local, float revealRadius)
    {
        isLocalPlayer = local;
        radius = Mathf.Clamp(revealRadius, 1f, 32f);

        if (isLocalPlayer)
        {
            if (enabled && gameObject.activeInHierarchy)
            {
                EnsureMask();
                UpdateMaskScale();
                if (maskObj != null) maskObj.SetActive(true);
                lastExploredPos = transform.position;
                hasExploredInitial = true;
                FogProjector.RegisterExploration(lastExploredPos, radius);
            }
        }
        else
        {
            if (maskObj != null)
            {
                // Destroy is deferred. A cached mask must exclude this circle immediately.
                maskObj.SetActive(false);
                Destroy(maskObj);
                maskObj = null;
            }
        }
    }

    private void Start()
    {
        if (isLocalPlayer && enabled)
        {
            EnsureMask();
            UpdateMaskScale();
            if (!hasExploredInitial)
            {
                lastExploredPos = transform.position;
                hasExploredInitial = true;
                FogProjector.RegisterExploration(lastExploredPos, radius);
            }
        }
    }

    private void Update()
    {
        if (!isLocalPlayer)
        {
            if (maskObj != null)
            {
                maskObj.SetActive(false);
                Destroy(maskObj);
                maskObj = null;
            }
            return;
        }

        if (maskObj == null)
        {
            EnsureMask();
            UpdateMaskScale();
        }
        else if (!maskObj.activeSelf)
        {
            maskObj.SetActive(true);
        }

        Vector2 pos = transform.position;
        if (!hasExploredInitial || Vector2.Distance(pos, lastExploredPos) >= 2.0f)
        {
            lastExploredPos = pos;
            hasExploredInitial = true;
            FogProjector.RegisterExploration(pos, radius);
        }
    }

    private void EnsureMask()
    {
        if (!isLocalPlayer || maskObj != null) return;

        maskObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
        maskObj.name = "MaskIndicator";
        maskObj.transform.SetParent(transform, false);
        maskObj.transform.localPosition = Vector3.zero;
        maskObj.layer = 31;

        Destroy(maskObj.GetComponent<MeshCollider>());
        Renderer rend = maskObj.GetComponent<Renderer>();
        rend.sharedMaterial = GetSharedMaskMaterial();

        UpdateMaskScale();
    }

    public void UpdateMaskScale()
    {
        if (maskObj == null) return;
        // Compensate for parent scale so mask diameter matches exact world radius!
        Vector3 ps = transform.localScale;
        float invX = Mathf.Abs(ps.x) > 0.01f ? 1f / Mathf.Abs(ps.x) : 1f;
        float invY = Mathf.Abs(ps.y) > 0.01f ? 1f / Mathf.Abs(ps.y) : 1f;
        float diameter = radius * 2.0f;
        maskObj.transform.localScale = new Vector3(diameter * invX, diameter * invY, 1f);
    }

    private static Texture2D GetMaskCircleTexture()
    {
        if (maskCircleTexture != null) return maskCircleTexture;

        const int size = 128;
        maskCircleTexture = new Texture2D(size, size, TextureFormat.RGBA32, false);
        maskCircleTexture.wrapMode = TextureWrapMode.Clamp;

        Color[] pixels = new Color[size * size];
        Vector2 center = new Vector2(size * 0.5f, size * 0.5f);
        float radiusPx = size * 0.5f;
        float feather = 16f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dist = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), center);
                float alpha = Mathf.Clamp01((radiusPx - dist) / feather);
                pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
            }
        }

        maskCircleTexture.SetPixels(pixels);
        maskCircleTexture.Apply();
        return maskCircleTexture;
    }

    private void OnEnable()
    {
        FogProjector.AddRevealer(this);
        if (maskObj != null) maskObj.SetActive(isLocalPlayer);
    }

    private void OnDisable()
    {
        FogProjector.RemoveRevealer(this);
        if (maskObj != null) maskObj.SetActive(false);
    }

    private void OnDestroy()
    {
        FogProjector.RemoveRevealer(this);
    }
}
