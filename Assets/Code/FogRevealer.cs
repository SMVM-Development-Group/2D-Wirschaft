using UnityEngine;

/// <summary>
/// Fog of War vision revealer. Automatically explores terrain as mobile units (soldiers, ships) move!
/// </summary>
public class FogRevealer : MonoBehaviour
{
    public float radius = 6f;
    public bool isLocalPlayer = true;

    private GameObject maskObj;
    private Material maskMat;
    private Vector2 lastExploredPos;
    private static Texture2D maskCircleTexture;

    private void Start()
    {
        if (isLocalPlayer)
        {
            CreateMask();
            lastExploredPos = transform.position;
            FogProjector.RegisterExploration(lastExploredPos, radius);
        }
    }

    private void Update()
    {
        if (!isLocalPlayer)
        {
            if (maskObj != null && maskObj.activeSelf) maskObj.SetActive(false);
            return;
        }

        if (maskObj == null) CreateMask();
        else if (!maskObj.activeSelf) maskObj.SetActive(true);

        Vector2 pos = transform.position;
        if (Vector2.Distance(pos, lastExploredPos) >= 2.2f)
        {
            lastExploredPos = pos;
            FogProjector.RegisterExploration(pos, radius);
        }
    }

    private void CreateMask()
    {
        if (!isLocalPlayer || maskObj != null) return;

        maskObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
        maskObj.name = "MaskIndicator";
        maskObj.transform.SetParent(transform, false);
        maskObj.transform.localPosition = Vector3.zero;

        // Compensate for parent scale so mask radius is exact in world units!
        Vector3 ps = transform.localScale;
        float invX = Mathf.Abs(ps.x) > 0.01f ? 1f / ps.x : 1f;
        float invY = Mathf.Abs(ps.y) > 0.01f ? 1f / ps.y : 1f;
        float diameter = radius * 2.1f;
        maskObj.transform.localScale = new Vector3(diameter * invX, diameter * invY, 1f);
        maskObj.layer = 31;

        Destroy(maskObj.GetComponent<MeshCollider>());
        Renderer rend = maskObj.GetComponent<Renderer>();
        Shader maskShader = Shader.Find("Unlit/Transparent") ?? Shader.Find("Sprites/Default");
        maskMat = new Material(maskShader);
        maskMat.mainTexture = GetMaskCircleTexture();
        maskMat.color = Color.white;
        maskMat.renderQueue = 3000;
        rend.sharedMaterial = maskMat;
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
        float feather = 14f;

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
        if (isLocalPlayer)
        {
            lastExploredPos = transform.position;
            FogProjector.RegisterExploration(lastExploredPos, radius);
        }
    }

    private void OnDisable()
    {
        FogProjector.RemoveRevealer(this);
        if (maskObj != null) maskObj.SetActive(false);
    }

    private void OnDestroy()
    {
        if (maskMat != null) Destroy(maskMat);
    }
}
