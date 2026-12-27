using UnityEngine;
using Photon.Pun;

public class GridManager : MonoBehaviour
{
    public static GridManager Instance;

    [Header("Grid Settings (Preserved Scene Bindings)")]
    [SerializeField] private int gridSize = 1000;
    [SerializeField] private Material gridMaterial;

    [Header("Spawning")]
    [SerializeField] private float spawnRadius = 180f;

    private GameObject gridObj;
    private Transform mainCamTransform;
    private Material runtimeBorderMat;
    private Material runtimeFallbackGridMat;
    private Material runtimeGridMat;

    public float HalfGridSize => gridSize * 0.5f;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else
        {
            Destroy(gameObject);
            return;
        }

        ApplyLobbySettings();

        float maxSafeRadius = (gridSize / 2f) * 0.8f;
        if (spawnRadius > maxSafeRadius) spawnRadius = maxSafeRadius;

        CreateGridPlane();
        CreateBorder();
        if (Camera.main != null) mainCamTransform = Camera.main.transform;
    }

    private void ApplyLobbySettings()
    {
        string preset = "Standard";
        if (PhotonNetwork.InRoom &&
            PhotonNetwork.CurrentRoom != null &&
            PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue(LobbySettingsKeys.WorldSize, out object worldSizeObj) &&
            worldSizeObj != null)
        {
            preset = worldSizeObj.ToString();
        }

        switch (preset)
        {
            case "Kompakt":
                gridSize = 500;
                spawnRadius = 100f;
                break;
            case "Gross":
                gridSize = 1000;
                spawnRadius = 200f;
                break;
            default:
                gridSize = 700;
                spawnRadius = 140f;
                break;
        }
    }

    private void CreateGridPlane()
    {
        gridObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
        gridObj.name = "BackgroundGrid";
        gridObj.transform.SetParent(transform);
        gridObj.transform.position = new Vector3(0f, 0f, 10f);
        gridObj.transform.localScale = new Vector3(gridSize, gridSize, 1f);

        Destroy(gridObj.GetComponent<MeshCollider>());

        Renderer gridRenderer = gridObj.GetComponent<Renderer>();
        if (gridMaterial != null)
        {
            runtimeGridMat = new Material(gridMaterial);
            gridRenderer.sharedMaterial = runtimeGridMat;
        }
        else
        {
            Shader fallbackShader = UITheme.FindSafeShader("Unlit/Color", "Sprites/Default");
            runtimeFallbackGridMat = new Material(fallbackShader);
            runtimeFallbackGridMat.color = new Color(0.06f, 0.13f, 0.22f, 1f);
            gridRenderer.sharedMaterial = runtimeFallbackGridMat;
        }
    }

    private void OnDestroy()
    {
        if (runtimeBorderMat != null) Destroy(runtimeBorderMat);
        if (runtimeFallbackGridMat != null) Destroy(runtimeFallbackGridMat);
        if (runtimeGridMat != null) Destroy(runtimeGridMat);
        if (Instance == this) Instance = null;
    }

    private void CreateBorder()
    {
        float half = gridSize / 2f;
        float thickness = 24f;
        Color borderColor = new Color(0.03f, 0.06f, 0.15f, 1f);

        GameObject borderParent = new GameObject("MapBorder");
        borderParent.transform.SetParent(transform);
        borderParent.transform.position = Vector3.zero;

        Vector3[] positions =
        {
            new Vector3(0f,  half + thickness * 0.5f, -0.06f),
            new Vector3(0f, -half - thickness * 0.5f, -0.06f),
            new Vector3(-half - thickness * 0.5f, 0f, -0.06f),
            new Vector3( half + thickness * 0.5f, 0f, -0.06f)
        };
        Vector3[] scales =
        {
            new Vector3(gridSize + thickness * 2f, thickness, 1f),
            new Vector3(gridSize + thickness * 2f, thickness, 1f),
            new Vector3(thickness, gridSize, 1f),
            new Vector3(thickness, gridSize, 1f)
        };

        runtimeBorderMat = new Material(UITheme.FindSafeShader("Sprites/Default", "Unlit/Color"));
        runtimeBorderMat.color = borderColor;

        for (int i = 0; i < 4; i++)
        {
            GameObject side = GameObject.CreatePrimitive(PrimitiveType.Quad);
            side.name = "BorderSide_" + i;
            side.transform.SetParent(borderParent.transform);
            side.transform.position = positions[i];
            side.transform.localScale = scales[i];
            Destroy(side.GetComponent<MeshCollider>());
            side.GetComponent<Renderer>().sharedMaterial = runtimeBorderMat;
        }
    }

    private void LateUpdate()
    {
        if (mainCamTransform == null && Camera.main != null)
            mainCamTransform = Camera.main.transform;

        if (mainCamTransform != null && gridObj != null)
        {
            gridObj.transform.position = new Vector3(mainCamTransform.position.x, mainCamTransform.position.y, 10f);
        }
    }

    public int GetGridSize() => gridSize;

    public Vector3 GetSpawnPosition(int playerIndex, int totalPlayers)
    {
        if (totalPlayers <= 1) return Vector3.zero;
        float angle = playerIndex * Mathf.PI * 2f / totalPlayers;
        return new Vector3(Mathf.Cos(angle) * spawnRadius, Mathf.Sin(angle) * spawnRadius, 0f);
    }
}
