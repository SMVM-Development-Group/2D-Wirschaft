using UnityEngine;
using System.Collections.Generic;
using Photon.Pun;

public enum IslandType { Plains, Desert, Jungle, Stone }
public enum ResourceType { Wood, Stone, Iron, Gold, Animal, Fruit, Wheat, None }

/// <summary>
/// Deterministic procedural island & resource node generator.
/// Fixes:
/// - Clears shallowWaterCells on Awake (fixes cross-match geometry leak!)
/// - Proper return on duplicate singleton Awake
/// - Deterministic WorldSize preset fallback ("Standard") so all clients always match
/// - Throttled fog-visibility check for resource nodes (4Hz instead of every frame)
/// - Network-synced resource node removal & island index lookup helpers
/// </summary>
public class IslandManager : MonoBehaviour
{
    public static IslandManager Instance;
    private static readonly Dictionary<Vector2, ResourceType> resourceNodes = new Dictionary<Vector2, ResourceType>();
    private static readonly List<Vector2> removedResourceNodes = new List<Vector2>();

    private readonly List<(Vector2 pos, SpriteRenderer sr)> resourceNodeRenderers = new List<(Vector2, SpriteRenderer)>();

    public static ResourceType GetResourceType(Vector2 pos)
    {
        Vector2 snapped = new Vector2(Mathf.Round(pos.x), Mathf.Round(pos.y));
        return resourceNodes.TryGetValue(snapped, out ResourceType type) ? type : ResourceType.None;
    }

    public static IReadOnlyList<Vector2> GetRemovedResourceNodes() => removedResourceNodes;

    /// <summary>
    /// Removes a resource node locally and optionally broadcasts removal to all other clients.
    /// </summary>
    public static void RemoveResourceNodeAt(Vector2 pos, bool broadcast = false)
    {
        Vector2 snapped = new Vector2(Mathf.Round(pos.x), Mathf.Round(pos.y));
        bool removed = resourceNodes.Remove(snapped);
        if (removed)
        {
            removedResourceNodes.Add(snapped);
        }

        if (Instance != null)
        {
            for (int i = Instance.resourceNodeRenderers.Count - 1; i >= 0; i--)
            {
                var entry = Instance.resourceNodeRenderers[i];
                if (new Vector2(Mathf.Round(entry.pos.x), Mathf.Round(entry.pos.y)) == snapped)
                {
                    if (entry.sr != null && entry.sr.gameObject != null)
                    {
                        Destroy(entry.sr.gameObject);
                    }
                    Instance.resourceNodeRenderers.RemoveAt(i);
                }
            }
        }

        if (broadcast && removed && PhotonNetwork.InRoom)
        {
            NetEvents.RaiseReliable(NetEvents.ResourceNodeRemove, new object[] { snapped.x, snapped.y });
        }
    }

    [Header("Island Settings (Preserved Scene Bindings)")]
    [SerializeField] private Material islandMaterial;
    [SerializeField] private int islandCount = 15;
    [SerializeField] private int blocksPerIsland = 1000;
    [SerializeField] private float mapMargin = 45f;
    [SerializeField] private float minDistanceBetweenIslands = 50f;

    private readonly List<Vector2> islandPositions = new List<Vector2>();
    private readonly List<IslandType> islandTypes = new List<IslandType>();
    private readonly List<HashSet<Vector2Int>> islandCellSets = new List<HashSet<Vector2Int>>();
    private static readonly Dictionary<Vector2Int, int> cellToIslandIndex = new Dictionary<Vector2Int, int>();
    private static readonly HashSet<Vector2> allLandCells = new HashSet<Vector2>();
    private static readonly HashSet<Vector2> shallowWaterCells = new HashSet<Vector2>();
    private static Sprite defaultNodeSprite;

    private readonly List<Mesh> runtimeMeshes = new List<Mesh>();
    private readonly List<Material> runtimeMaterials = new List<Material>();
    private Transform resourceNodesRoot;
    private float nextFogCheckTime;

    public bool IsGenerated { get; private set; }
    public int IslandCount => islandPositions.Count;
    public IReadOnlyList<Vector2> AllIslandPositions => islandPositions;

    public static bool IsLand(Vector2 pos)
    {
        return allLandCells.Contains(new Vector2(Mathf.Round(pos.x), Mathf.Round(pos.y)));
    }

    public static bool IsShallowWater(Vector2 pos)
    {
        return shallowWaterCells.Contains(new Vector2(Mathf.Round(pos.x), Mathf.Round(pos.y)));
    }

    /// <summary>
    /// O(1) island ID lookup for any grid cell (replaces expensive 10,000-cell BFS flood fills!).
    /// Returns -1 if cell is water.
    /// </summary>
    public static int GetIslandIdAt(Vector2 pos)
    {
        Vector2Int g = new Vector2Int(Mathf.RoundToInt(pos.x), Mathf.RoundToInt(pos.y));
        return cellToIslandIndex.TryGetValue(g, out int id) ? id : -1;
    }

    public static bool AreOnSameIsland(Vector2 a, Vector2 b)
    {
        int idA = GetIslandIdAt(a);
        if (idA < 0) return false;
        return idA == GetIslandIdAt(b);
    }

    public static IReadOnlyCollection<Vector2> GetAllLandCells() => allLandCells;

    public static IReadOnlyCollection<Vector2Int> GetIslandCells(int islandIndex)
    {
        if (Instance == null || islandIndex < 0 || islandIndex >= Instance.islandCellSets.Count)
            return null;
        return Instance.islandCellSets[islandIndex];
    }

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

        // Normalize transform so child meshes & resource nodes never inherit scene offset
        transform.position = Vector3.zero;
        transform.rotation = Quaternion.identity;
        transform.localScale = Vector3.one;

        ApplyLobbySettings();

        allLandCells.Clear();
        shallowWaterCells.Clear();
        resourceNodes.Clear();
        removedResourceNodes.Clear();
        resourceNodeRenderers.Clear();
        cellToIslandIndex.Clear();

        if (defaultNodeSprite == null)
        {
            Texture2D tex = new Texture2D(1, 1);
            tex.SetPixel(0, 0, Color.white);
            tex.Apply();
            defaultNodeSprite = Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f), 1.0f);
        }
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
                islandCount = 8;
                blocksPerIsland = 900;
                minDistanceBetweenIslands = 35f;
                mapMargin = 30f;
                break;
            case "Gross":
                islandCount = 15;
                blocksPerIsland = 1500;
                minDistanceBetweenIslands = 35f;
                mapMargin = 30f;
                break;
            default: // "Standard"
                islandCount = 10;
                blocksPerIsland = 1200;
                minDistanceBetweenIslands = 30f;
                mapMargin = 25f;
                break;
        }
    }

    private void Start()
    {
        GenerateIslands();
    }

    private void Update()
    {
        if (Time.unscaledTime < nextFogCheckTime) return;
        nextFogCheckTime = Time.unscaledTime + 0.25f;

        for (int i = 0; i < resourceNodeRenderers.Count; i++)
        {
            var entry = resourceNodeRenderers[i];
            if (entry.sr == null) continue;
            bool explored = FogProjector.IsExplored(entry.pos);
            if (entry.sr.enabled != explored) entry.sr.enabled = explored;
        }
    }

    public void GenerateIslands()
    {
        if (IsGenerated) return;
        IsGenerated = true;

        int seed;
        if (PhotonNetwork.InRoom &&
            PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue(LobbySettingsKeys.MapSeed, out object seedObj))
        {
            seed = System.Convert.ToInt32(seedObj);
            Debug.Log($"[IslandManager] Synchronized MapSeed: {seed}");
        }
        else
        {
            seed = Random.Range(1, 1000000);
            Debug.Log($"[IslandManager] Local MapSeed: {seed}");
        }
        Random.InitState(seed);

        float gridSize = GridManager.Instance != null ? GridManager.Instance.GetGridSize() : 700f;
        float range = (gridSize / 2f) - mapMargin;

        int playerCount = PhotonNetwork.InRoom ? PhotonNetwork.CurrentRoom.PlayerCount : 2;
        if (PhotonNetwork.InRoom &&
            PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue(LobbySettingsKeys.InitialPlayerCount, out object ipcObj))
        {
            playerCount = Mathf.Max(1, System.Convert.ToInt32(ipcObj));
        }

        IslandType[] nonPlainsTypes = { IslandType.Desert, IslandType.Jungle, IslandType.Stone };

        int attempts = 0;
        while (islandPositions.Count < islandCount && attempts < 6000)
        {
            attempts++;
            float x = Mathf.Round(Random.Range(-range, range));
            float y = Mathf.Round(Random.Range(-range, range));
            Vector2 newPos = new Vector2(x, y);

            bool tooClose = false;
            for (int i = 0; i < islandPositions.Count; i++)
            {
                if (Vector2.Distance(islandPositions[i], newPos) < minDistanceBetweenIslands)
                {
                    tooClose = true;
                    break;
                }
            }

            if (!tooClose)
            {
                int islandIdx = islandPositions.Count;
                IslandType type = islandIdx < playerCount
                    ? IslandType.Plains
                    : nonPlainsTypes[Random.Range(0, nonPlainsTypes.Length)];

                islandPositions.Add(newPos);
                islandTypes.Add(type);
                CreateIslandMesh(newPos, type, islandIdx);
            }
        }

        // Shallow water ring around every land cell
        Vector2Int[] cardDirs = { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };
        foreach (Vector2 landCell in allLandCells)
        {
            for (int d = 0; d < 4; d++)
            {
                Vector2 neighbor = new Vector2(landCell.x + cardDirs[d].x, landCell.y + cardDirs[d].y);
                if (!allLandCells.Contains(neighbor))
                {
                    shallowWaterCells.Add(neighbor);
                }
            }
        }
        CreateShallowWaterVisual();
    }

    private void CreateShallowWaterVisual()
    {
        if (shallowWaterCells.Count == 0) return;

        GameObject swObj = new GameObject("ShallowWater");
        swObj.transform.SetParent(transform);
        swObj.transform.position = new Vector3(0, 0, -0.08f);

        MeshFilter mf = swObj.AddComponent<MeshFilter>();
        MeshRenderer mr = swObj.AddComponent<MeshRenderer>();
        Material mat = new Material(Shader.Find("Sprites/Default"));
        mat.color = new Color(0.26f, 0.58f, 0.92f, 0.34f);
        runtimeMaterials.Add(mat);
        mr.sharedMaterial = mat;
        mr.sortingOrder = -1;

        List<Vector3> verts = new List<Vector3>(shallowWaterCells.Count * 4);
        List<int> tris = new List<int>(shallowWaterCells.Count * 6);
        Vector2[] offsets = {
            new Vector2(-0.5f, -0.5f), new Vector2(0.5f, -0.5f),
            new Vector2(0.5f, 0.5f), new Vector2(-0.5f, 0.5f)
        };

        foreach (Vector2 cell in shallowWaterCells)
        {
            int vi = verts.Count;
            for (int k = 0; k < 4; k++)
                verts.Add(new Vector3(cell.x + offsets[k].x, cell.y + offsets[k].y, 0f));
            tris.Add(vi); tris.Add(vi + 1); tris.Add(vi + 2);
            tris.Add(vi); tris.Add(vi + 2); tris.Add(vi + 3);
        }

        Mesh mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.vertices = verts.ToArray();
        mesh.triangles = tris.ToArray();
        runtimeMeshes.Add(mesh);
        mf.sharedMesh = mesh;
    }

    private void OnDestroy()
    {
        for (int i = 0; i < runtimeMeshes.Count; i++) if (runtimeMeshes[i] != null) Destroy(runtimeMeshes[i]);
        for (int i = 0; i < runtimeMaterials.Count; i++) if (runtimeMaterials[i] != null) Destroy(runtimeMaterials[i]);
        runtimeMeshes.Clear();
        runtimeMaterials.Clear();
        if (Instance == this) Instance = null;
    }

    private void CreateIslandMesh(Vector2 startPos, IslandType type, int islandIdx)
    {
        HashSet<Vector2> occupiedCells = new HashSet<Vector2> { startPos };
        List<Vector2> edgeGrowthCells = new List<Vector2> { startPos };

        Vector2 biasDir = new Vector2(Random.Range(-1f, 1f), Random.Range(-1f, 1f)).normalized;

        int attempts = 0;
        while (occupiedCells.Count < blocksPerIsland && attempts < blocksPerIsland * 10)
        {
            attempts++;
            if (attempts % Mathf.Max(1, blocksPerIsland / 4) == 0)
                biasDir = new Vector2(Random.Range(-1f, 1f), Random.Range(-1f, 1f)).normalized;

            int index = (Random.value > 0.6f) ? edgeGrowthCells.Count - 1 : Random.Range(0, edgeGrowthCells.Count);
            Vector2 current = edgeGrowthCells[index];

            Vector2[] neighbors = { current + Vector2.up, current + Vector2.down, current + Vector2.left, current + Vector2.right };
            float[] scores = new float[4];
            for (int i = 0; i < 4; i++)
                scores[i] = Vector2.Dot(neighbors[i] - current, biasDir) + Random.Range(-0.5f, 0.5f);

            System.Array.Sort(scores, neighbors);
            System.Array.Reverse(neighbors);

            bool addedAny = false;
            foreach (Vector2 next in neighbors)
            {
                if (!occupiedCells.Contains(next))
                {
                    occupiedCells.Add(next);
                    edgeGrowthCells.Add(next);
                    addedAny = true;
                    if (Random.value > 0.3f) break;
                }
            }

            if (!addedAny)
            {
                bool completelySurrounded = true;
                foreach (Vector2 n in neighbors)
                {
                    if (!occupiedCells.Contains(n)) { completelySurrounded = false; break; }
                }
                if (completelySurrounded) edgeGrowthCells.RemoveAt(index);
            }
        }

        // Fill 1-cell interior holes
        for (int iteration = 0; iteration < 2; iteration++)
        {
            List<Vector2> holesToFill = new List<Vector2>();
            foreach (Vector2 cell in occupiedCells)
            {
                Vector2[] dirs = { cell + Vector2.up, cell + Vector2.down, cell + Vector2.left, cell + Vector2.right };
                foreach (Vector2 n in dirs)
                {
                    if (!occupiedCells.Contains(n))
                    {
                        int landCount = 0;
                        if (occupiedCells.Contains(n + Vector2.up)) landCount++;
                        if (occupiedCells.Contains(n + Vector2.down)) landCount++;
                        if (occupiedCells.Contains(n + Vector2.left)) landCount++;
                        if (occupiedCells.Contains(n + Vector2.right)) landCount++;
                        if (landCount >= 3) holesToFill.Add(n);
                    }
                }
            }
            foreach (Vector2 hole in holesToFill) occupiedCells.Add(hole);
        }

        HashSet<Vector2Int> islandGridSet = new HashSet<Vector2Int>();
        foreach (Vector2 cell in occupiedCells)
        {
            allLandCells.Add(cell);
            Vector2Int g = new Vector2Int(Mathf.RoundToInt(cell.x), Mathf.RoundToInt(cell.y));
            islandGridSet.Add(g);
            if (!cellToIslandIndex.ContainsKey(g))
                cellToIslandIndex[g] = islandIdx;
        }
        islandCellSets.Add(islandGridSet);

        DistributeResources(occupiedCells, type);

        GameObject islandObj = new GameObject($"Island_{islandIdx}_{type}");
        islandObj.transform.SetParent(transform);
        // Strictly keep ALL island meshes behind resource nodes (-0.18), buildings (-0.25), villagers (-0.30) and soldiers (-0.35)!
        float zOffset = -0.05f - (islandIdx * 0.002f);
        islandObj.transform.position = new Vector3(0f, 0f, zOffset);

        MeshFilter meshFilter = islandObj.AddComponent<MeshFilter>();
        MeshRenderer meshRenderer = islandObj.AddComponent<MeshRenderer>();

        List<string> texNames = GetTextureNamesForBiome(type);
        int textureIndex = texNames.Count > 1
            ? Mathf.Abs(((int)startPos.x * 73856093) ^ ((int)startPos.y * 19349663)) % texNames.Count
            : 0;

        string selectedTexture = texNames[textureIndex];
        Texture2D texture = Resources.Load<Texture2D>($"Textures/{selectedTexture}");
        Material mat = new Material(UITheme.FindSafeShader("Sprites/Default", "Unlit/Texture"));
        if (texture != null)
        {
            texture.wrapMode = TextureWrapMode.Repeat;
            mat.mainTexture = texture;
        }
        runtimeMaterials.Add(mat);
        meshRenderer.sharedMaterial = mat;

        List<Vector3> vertices = new List<Vector3>(occupiedCells.Count * 4);
        List<Color> colors = new List<Color>(occupiedCells.Count * 4);
        List<Vector2> uvs = new List<Vector2>(occupiedCells.Count * 4);
        List<int> triangles = new List<int>(occupiedCells.Count * 6);
        int vIndex = 0;

        foreach (Vector2 cell in occupiedCells)
        {
            Vector3 v0 = new Vector3(cell.x - 0.5f, cell.y - 0.5f, 0f);
            Vector3 v1 = new Vector3(cell.x - 0.5f, cell.y + 0.5f, 0f);
            Vector3 v2 = new Vector3(cell.x + 0.5f, cell.y + 0.5f, 0f);
            Vector3 v3 = new Vector3(cell.x + 0.5f, cell.y - 0.5f, 0f);

            vertices.Add(v0); vertices.Add(v1); vertices.Add(v2); vertices.Add(v3);

            const float tileSize = 2f;
            uvs.Add(new Vector2(v0.x / tileSize, v0.y / tileSize));
            uvs.Add(new Vector2(v1.x / tileSize, v1.y / tileSize));
            uvs.Add(new Vector2(v2.x / tileSize, v2.y / tileSize));
            uvs.Add(new Vector2(v3.x / tileSize, v3.y / tileSize));

            colors.Add(Color.white); colors.Add(Color.white); colors.Add(Color.white); colors.Add(Color.white);

            triangles.Add(vIndex); triangles.Add(vIndex + 1); triangles.Add(vIndex + 2);
            triangles.Add(vIndex); triangles.Add(vIndex + 2); triangles.Add(vIndex + 3);
            vIndex += 4;
        }

        Mesh mesh = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.vertices = vertices.ToArray();
        mesh.uv = uvs.ToArray();
        mesh.colors = colors.ToArray();
        mesh.SetTriangles(triangles.ToArray(), 0);
        mesh.RecalculateNormals();
        runtimeMeshes.Add(mesh);
        meshFilter.sharedMesh = mesh;
    }

    private List<string> GetTextureNamesForBiome(IslandType type)
    {
        switch (type)
        {
            case IslandType.Plains:
                return new List<string> { "Plains_Background", "Plains_Background2", "Plains_Background3", "Plains_Background4", "Plains_Background5" };
            case IslandType.Desert:
                return new List<string> { "Wueste_Background", "Wueste_Background1", "Wueste_Background2", "Wueste_Background3", "Wueste_Background5" };
            case IslandType.Jungle:
                return new List<string> { "Jungle_Background", "Jungle_Background1", "Jungle_Background2", "Jungle_Background3", "Jungle_Background4", "Jungle_Background5" };
            case IslandType.Stone:
                return new List<string> { "Stone_Background", "Stone_Background2", "Stone_Background3", "Stone_Background4", "Stone_Background5" };
            default:
                return new List<string> { "Plains_Background" };
        }
    }

    private struct ResourceConfig
    {
        public ResourceType type;
        public int clusterCount;
        public int clusterRadius;
        public float spawnChance;
        public ResourceConfig(ResourceType t, int count, int radius, float chance)
        { type = t; clusterCount = count; clusterRadius = radius; spawnChance = chance; }
    }

    private void DistributeResources(HashSet<Vector2> cells, IslandType biome)
    {
        List<Vector2> cellList = new List<Vector2>(cells);
        if (cellList.Count == 0) return;

        cellList.Sort((a, b) =>
        {
            int cmpX = a.x.CompareTo(b.x);
            return cmpX != 0 ? cmpX : a.y.CompareTo(b.y);
        });

        ResourceConfig[] configs = GetResourceConfigsForBiome(biome);
        foreach (var cfg in configs)
        {
            for (int h = 0; h < cfg.clusterCount; h++)
            {
                Vector2 hubCenter = cellList[Random.Range(0, cellList.Count)];
                CreateResourceCluster(hubCenter, cfg.type, cfg.clusterRadius, cfg.spawnChance);
            }
        }
    }

    private ResourceConfig[] GetResourceConfigsForBiome(IslandType biome)
    {
        switch (biome)
        {
            case IslandType.Plains:
            case IslandType.Desert:
                return new[]
                {
                    new ResourceConfig(ResourceType.Wheat,  3, 6, 0.85f),
                    new ResourceConfig(ResourceType.Wood,   2, 4, 0.65f),
                    new ResourceConfig(ResourceType.Stone,  1, 3, 0.55f),
                    new ResourceConfig(ResourceType.Fruit,  1, 3, 0.50f),
                    new ResourceConfig(ResourceType.Animal, 1, 3, 0.50f),
                    new ResourceConfig(ResourceType.Iron,   1, 2, 0.40f),
                    new ResourceConfig(ResourceType.Gold,   1, 1, 0.30f),
                };
            case IslandType.Jungle:
                return new[]
                {
                    new ResourceConfig(ResourceType.Wood,   3, 6, 0.90f),
                    new ResourceConfig(ResourceType.Iron,   2, 4, 0.70f),
                    new ResourceConfig(ResourceType.Fruit,  2, 3, 0.55f),
                    new ResourceConfig(ResourceType.Stone,  1, 2, 0.40f),
                    new ResourceConfig(ResourceType.Animal, 1, 2, 0.40f),
                    new ResourceConfig(ResourceType.Wheat,  1, 2, 0.30f),
                    new ResourceConfig(ResourceType.Gold,   1, 1, 0.25f),
                };
            case IslandType.Stone:
                return new[]
                {
                    new ResourceConfig(ResourceType.Stone,  3, 6, 0.90f),
                    new ResourceConfig(ResourceType.Iron,   3, 5, 0.80f),
                    new ResourceConfig(ResourceType.Gold,   2, 4, 0.70f),
                    new ResourceConfig(ResourceType.Wood,   1, 2, 0.30f),
                    new ResourceConfig(ResourceType.Wheat,  1, 1, 0.25f),
                    new ResourceConfig(ResourceType.Fruit,  1, 1, 0.25f),
                    new ResourceConfig(ResourceType.Animal, 1, 1, 0.25f),
                };
            default:
                return new ResourceConfig[0];
        }
    }

    private void CreateResourceCluster(Vector2 center, ResourceType type, int radius, float spawnChance)
    {
        for (int x = -radius; x <= radius; x++)
        {
            for (int y = -radius; y <= radius; y++)
            {
                if (x * x + y * y <= radius * radius)
                {
                    Vector2 pos = new Vector2(Mathf.Round(center.x + x), Mathf.Round(center.y + y));
                    if (IsLand(pos) && !resourceNodes.ContainsKey(pos) && Random.value < spawnChance)
                    {
                        SpawnResourceNode(pos, type);
                    }
                }
            }
        }
    }

    private void SpawnResourceNode(Vector2 pos, ResourceType type)
    {
        resourceNodes[pos] = type;

        if (resourceNodesRoot == null)
        {
            GameObject rootGO = new GameObject("ResourceNodes");
            rootGO.transform.SetParent(transform);
            resourceNodesRoot = rootGO.transform;
        }

        GameObject node = new GameObject($"Node_{type}");
        node.transform.SetParent(resourceNodesRoot);
        node.transform.position = new Vector3(pos.x, pos.y, -0.18f);
        node.transform.localScale = Vector3.one;

        SpriteRenderer sr = node.AddComponent<SpriteRenderer>();
        Sprite spr = UITheme.LoadCachedSprite($"{type}_Icon");
        if (spr == null) spr = UITheme.LoadCachedSprite($"{type}_Overlay");
        sr.sprite = spr;
        sr.sortingOrder = 11;

        if (sr.sprite == null)
        {
            sr.sprite = defaultNodeSprite;
            sr.color = GetColorForResource(type);
            node.transform.localScale = new Vector3(0.85f, 0.85f, 1f);
        }
        else
        {
            // Uniform aspect-preserving fit inside 1x1 grid cell (never stretched, never bleeds!)
            Vector2 sz = sr.sprite.bounds.size;
            float maxDim = Mathf.Max(sz.x, sz.y);
            float uni = maxDim > 0.01f ? Mathf.Min(1.0f, 0.90f / maxDim) : 1f;
            node.transform.localScale = new Vector3(uni, uni, 1f);
        }

        sr.enabled = false;
        resourceNodeRenderers.Add((pos, sr));
    }

    private Color GetColorForResource(ResourceType type)
    {
        switch (type)
        {
            case ResourceType.Wood:   return new Color(0.45f, 0.28f, 0.12f);
            case ResourceType.Stone:  return new Color(0.62f, 0.64f, 0.68f);
            case ResourceType.Iron:   return new Color(0.68f, 0.74f, 0.84f);
            case ResourceType.Gold:   return new Color(0.98f, 0.84f, 0.18f);
            case ResourceType.Animal: return new Color(0.92f, 0.85f, 0.78f);
            case ResourceType.Fruit:  return new Color(0.88f, 0.32f, 0.56f);
            case ResourceType.Wheat:  return new Color(0.94f, 0.82f, 0.24f);
            default:                  return Color.clear;
        }
    }

    public Vector2 GetIslandPosition(int index)
    {
        if (islandPositions.Count == 0) return Vector2.zero;
        int safeIdx = ((index % islandPositions.Count) + islandPositions.Count) % islandPositions.Count;
        return islandPositions[safeIdx];
    }

    public IslandType GetIslandType(int index)
    {
        if (islandTypes.Count == 0) return IslandType.Plains;
        int safeIdx = ((index % islandTypes.Count) + islandTypes.Count) % islandTypes.Count;
        return islandTypes[safeIdx];
    }
}
