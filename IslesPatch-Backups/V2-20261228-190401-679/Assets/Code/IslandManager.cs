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
    internal int VisualSeed {get; private set;}
    internal IReadOnlyList<(Vector2 pos, SpriteRenderer sr, ResourceType type)> Nodes => resourceNodeRenderers;
    internal static int ReliefVersion { get; private set; }
    static bool RaisesTerrain(ResourceType type) => type == ResourceType.Stone || type == ResourceType.Iron || type == ResourceType.Gold;
    public static IslandManager Instance;
    private static readonly Dictionary<Vector2, ResourceType> resourceNodes = new Dictionary<Vector2, ResourceType>();
    private static readonly List<Vector2> removedResourceNodes = new List<Vector2>();
    private static readonly HashSet<Vector2> hiddenResourceNodes = new HashSet<Vector2>();

    private readonly List<(Vector2 pos, SpriteRenderer sr, ResourceType type)> resourceNodeRenderers = new();

    public static ResourceType GetResourceType(Vector2 pos)
    {
        Vector2 snapped = new Vector2(Mathf.Round(pos.x), Mathf.Round(pos.y));
        if (hiddenResourceNodes.Contains(snapped)) return ResourceType.None;
        return resourceNodes.TryGetValue(snapped, out ResourceType type) ? type : ResourceType.None;
    }

    public static IReadOnlyList<Vector2> GetRemovedResourceNodes() => removedResourceNodes;

    /// <summary>
    /// Temporarily hides or restores a resource node under an unbuilt blueprint so cancelling
    /// construction before completion restores the underlying gold/iron/stone deposit cleanly.
    /// </summary>
    public static void SetResourceNodeHidden(Vector2 pos, bool hidden)
    {
        Vector2 snapped = new Vector2(Mathf.Round(pos.x), Mathf.Round(pos.y));
        bool changed = hidden ? hiddenResourceNodes.Add(snapped) : hiddenResourceNodes.Remove(snapped);
        if (changed && resourceNodes.TryGetValue(snapped, out var type) && RaisesTerrain(type)) ReliefVersion++;

        if (Instance != null)
        {
            for (int i = 0; i < Instance.resourceNodeRenderers.Count; i++)
            {
                var entry = Instance.resourceNodeRenderers[i];
                if (new Vector2(Mathf.Round(entry.pos.x), Mathf.Round(entry.pos.y)) == snapped && entry.sr != null)
                {
                    entry.sr.enabled = !hidden && FogProjector.IsExplored(entry.pos);
                }
            }
            Instance.exploredVersion = -1;
        }
    }

    /// <summary>
    /// Removes a resource node locally and optionally broadcasts removal to all other clients.
    /// </summary>
    public static void RemoveResourceNodeAt(Vector2 pos, bool broadcast = false)
    {
        Vector2 snapped = new Vector2(Mathf.Round(pos.x), Mathf.Round(pos.y));
        if (RaisesTerrain(GetResourceType(snapped))) ReliefVersion++;
        hiddenResourceNodes.Remove(snapped);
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
    // Inland features belong to the island for ownership and ship navigation.
    private static readonly HashSet<Vector2Int> lakes = new HashSet<Vector2Int>();
    public static bool IsTerrainBlocked(Vector2Int cell) => lakes.Contains(cell);
    public static bool IsLake(Vector2 pos) => lakes.Contains(new Vector2Int(Mathf.RoundToInt(pos.x), Mathf.RoundToInt(pos.y)));


    private readonly List<Texture2D> coastMaps = new List<Texture2D>();
    // Only the assigned island surface is exposed to the loading sequence.
    internal MeshRenderer LocalSurface { get; private set; }

    private readonly List<Material> runtimeMaterials = new List<Material>();
    private readonly Sprite[] canopies = new Sprite[4];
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
        lakes.Clear();
        shallowWaterCells.Clear();
        resourceNodes.Clear();
        removedResourceNodes.Clear();
        hiddenResourceNodes.Clear();
        resourceNodeRenderers.Clear();
        cellToIslandIndex.Clear();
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
        if (!Voyage.Loading) GenerateIslands();
    }

    private readonly Sprite[] depositIcons = new Sprite[(int)ResourceType.None];
    private bool showingIcons;
    private int exploredVersion = -1;
    private void Update()
    {
        bool icons = (Player_UI.Instance && Player_UI.Instance.IsSubMenuOpen) ||
                     (PlacementManager.Instance && PlacementManager.Instance.IsPlacing);
        if (icons == showingIcons && Time.unscaledTime < nextFogCheckTime) return;
        bool refresh = showingIcons != icons || exploredVersion != FogProjector.ExplorationVersion;
        exploredVersion = FogProjector.ExplorationVersion;
        showingIcons = icons;
        nextFogCheckTime = Time.unscaledTime + 0.25f;

        for (int i = 0; i < resourceNodeRenderers.Count; i++)
        {
            var entry = resourceNodeRenderers[i];
            if (entry.sr == null) continue;
            if (hiddenResourceNodes.Contains(entry.pos))
            {
                if (entry.sr.enabled) entry.sr.enabled = false;
                continue;
            }
            if (!refresh && (icons || !entry.sr.enabled || entry.type != ResourceType.Animal)) continue;
            bool explored = FogProjector.IsExplored(entry.pos);
            if (entry.sr.enabled != explored) entry.sr.enabled = explored;
            if (!explored) continue;
            var type = entry.type;
            int seed = (int)entry.pos.x * 31 + (int)entry.pos.y;
            int frame = type == ResourceType.Animal ? (int)(Time.time * 1.6f) : 0;
            if (icons && !depositIcons[(int)type])
                depositIcons[(int)type] = UITheme.LoadCachedSprite($"{type}_Overlay");
            Sprite art = icons ? depositIcons[(int)type] : null;
            if (!art) art = type == ResourceType.Wood ? GetCanopy(seed & 3) : IslandArt.Deposit(type, (seed + frame) & 3);
            if (entry.sr.sprite == art) continue;
            entry.sr.sprite = art;
            var size = art.bounds.size;
            float scale = (icons ? .86f : type == ResourceType.Wood ? 1.08f : .98f) / Mathf.Max(size.x, size.y);
            entry.sr.transform.localScale = new Vector3(scale, scale, 1);
        }
    }

    public void GenerateIslands()
    {
        var steps = GenerateSteps();
        while (steps.MoveNext()) { }
    }

    public System.Collections.IEnumerator GenerateSteps()
    {
        if (IsGenerated) yield break;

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
        VisualSeed=seed; Random.InitState(seed);

        float gridSize = GridManager.Instance != null ? GridManager.Instance.GetGridSize() : 700f;
        // Reserve room for the longest headland and a navigable channel.
        int extent = Mathf.CeilToInt(2f * Mathf.Sqrt(blocksPerIsland / Mathf.PI));
        float range = gridSize * .5f - Mathf.Max(mapMargin, extent + 4);
        float spacing = Mathf.Max(minDistanceBetweenIslands, extent * 2 + 8);
        int firstShape = Random.Range(0, 5);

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
                if (Vector2.Distance(islandPositions[i], newPos) < spacing)
                {
                    tooClose = true;
                    break;
                }
            }

            if (!tooClose)
            {
                int islandIdx = islandPositions.Count;
                int slot = (islandIdx - playerCount) % nonPlainsTypes.Length;
                if (islandIdx >= playerCount)
                {
                    int pick = Random.Range(slot, nonPlainsTypes.Length);
                    (nonPlainsTypes[slot], nonPlainsTypes[pick]) = (nonPlainsTypes[pick], nonPlainsTypes[slot]);
                }
                IslandType type = islandIdx < playerCount
                    ? IslandType.Plains
                    : nonPlainsTypes[slot];

                islandPositions.Add(newPos);
                islandTypes.Add(type);
                CreateIsland(newPos, type, islandIdx, (firstShape + islandIdx) % 5, extent);
                // Preserve the deterministic sequence across other scripts' frame updates.
                var sequence = Random.state;
                Voyage.Generation((float)islandPositions.Count / islandCount);
                yield return null;
                Random.state = sequence;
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

        IsGenerated = true;
    }

    private void OnDestroy()
    {
        for (int i = 0; i < coastMaps.Count; i++) if (coastMaps[i] != null) Destroy(coastMaps[i]);
        for (int i = 0; i < runtimeMaterials.Count; i++) if (runtimeMaterials[i] != null) Destroy(runtimeMaterials[i]);
        foreach (var canopy in canopies)
        {
            if (!canopy) continue;
            Destroy(canopy.texture);
            Destroy(canopy);
        }
        coastMaps.Clear();
        runtimeMaterials.Clear();
        if (Instance == this) Instance = null;
    }

    // Grow only from four-connected neighbours, ordered by an irregular height field.
    // The integer tie breakers keep equal scores stable across multiplayer clients.
    private void CreateIsland(Vector2 startPos, IslandType type, int islandIdx, int shape, int extent)
    {
        int count = type == IslandType.Plains ? blocksPerIsland :
            Mathf.RoundToInt(blocksPerIsland * Random.Range(.74f, 1.24f));
        float radius = Mathf.Sqrt(count / Mathf.PI);
        float angle = Random.Range(0f, 2f * Mathf.PI);
        Vector2 axis = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
        Vector2 normal = new Vector2(-axis.y, axis.x);
        float offset = Random.Range(20f, 800f);
        var occupiedCells = new HashSet<Vector2>(count);
        var seen = new HashSet<Vector2Int>(count);
        var frontier = new SortedSet<(float score, int x, int y)>();

        void Offer(int x, int y)
        {
            if (x*x + y*y > extent*extent || !seen.Add(new Vector2Int(x, y))) return;
            Vector2 p = new Vector2(x, y);
            float u = Vector2.Dot(p, axis) / radius;
            float v = Vector2.Dot(p, normal) / radius;
            float score;
            switch (shape)
            {
                case 0: // Long ridge
                    score = Mathf.Sqrt(.44f*u*u + 2.25f*v*v);
                    break;
                case 1: // Curved bay
                    v -= .68f*u*u;
                    score = Mathf.Sqrt(.68f*u*u + 1.54f*v*v);
                    break;
                case 2: // Twin hills joined by a saddle
                    score = Mathf.Sqrt(Mathf.Pow(Mathf.Abs(u) - .65f, 2) + v*v);
                    break;
                case 3: // Three capes
                    score = p.magnitude / radius * (1f + .24f * Mathf.Cos(3f * Mathf.Atan2(v, u)));
                    break;
                default: // Broad, tapered plateau
                    score = Mathf.Sqrt(u*u + v*v * (1.3f + .7f*u));
                    break;
            }
            score += .58f * Mathf.PerlinNoise(offset + x*.087f, offset + y*.087f)
                   + .16f * Mathf.PerlinNoise(offset + x*.26f, offset + y*.26f);
            frontier.Add((p.sqrMagnitude <= 25 ? -1f : score, x, y));
        }

        Offer(0, 0);
        while (occupiedCells.Count < count && frontier.Count > 0)
        {
            var next = frontier.Min;
            frontier.Remove(next);
            int x = next.x, y = next.y;
            occupiedCells.Add(startPos + new Vector2(x, y));
            Offer(x-1, y);
            Offer(x+1, y);
            Offer(x, y-1);
            Offer(x, y+1);
        }

        HashSet<Vector2Int> islandGridSet = new HashSet<Vector2Int>(occupiedCells.Count);
        foreach (Vector2 cell in occupiedCells)
        {
            allLandCells.Add(cell);
            Vector2Int g = new Vector2Int(Mathf.RoundToInt(cell.x), Mathf.RoundToInt(cell.y));
            islandGridSet.Add(g);
            if (!cellToIslandIndex.ContainsKey(g))
                cellToIslandIndex[g] = islandIdx;
        }
        islandCellSets.Add(islandGridSet);

        TryAddLake(Vector2Int.RoundToInt(startPos), type, islandGridSet);
        DistributeResources(occupiedCells, type, islandIdx, startPos);

        RenderIsland(startPos, type, islandIdx, islandGridSet);
    }

    private static void TryAddLake(Vector2Int origin, IslandType biome, HashSet<Vector2Int> land)
    {
        // A separate stream keeps decorative changes out of the multiplayer map RNG.
        var rng = new System.Random(unchecked(origin.x * 73856093 ^ origin.y * 19349663));
        bool home = biome == IslandType.Plains;
        // Preserve the random sequence for lakes on existing map seeds.
        if (!home) rng.Next();
        if (!home && rng.Next(100) >= (biome == IslandType.Desert ? 25 : 70)) return;
        int radius = home ? 3 : rng.Next(2, 5);

        // A clear ring around the lake preserves a path around it on all sides.
        int margin = radius + 1;
        for (int attempt = 0; attempt < 160; attempt++)
        {
            var center = origin + new Vector2Int(rng.Next(-21, 22), rng.Next(-21, 22));
            if ((center - origin).sqrMagnitude < (6 + radius)*(6 + radius)) continue;
            bool clear = true;
            for (int y = -margin; y <= margin && clear; y++)
            for (int x = -margin; x <= margin; x++)
            {
                var cell = center + new Vector2Int(x, y);
                if (!land.Contains(cell) || lakes.Contains(cell)) { clear = false; break; }
            }
            if (!clear) continue;

            int turns = rng.Next(4);
            for (int y = -radius; y <= radius; y++)
            for (int x = -radius; x <= radius; x++)
            {
                float v = (y + .14f*x*x) * 1.28f;
                if (x*x + v*v > radius*radius + 1) continue;
                var offset = new Vector2Int(x, y);
                for (int t = 0; t < turns; t++) offset = new Vector2Int(-offset.y, offset.x);
                lakes.Add(center + offset);
            }
            return;
        }
    }

    private void RenderIsland(Vector2 center, IslandType type, int index, HashSet<Vector2Int> land)
    {
        // One texel per grid cell. Signed distance to the nearest opposite cell
        // rounds the corners visually without changing any cell's ownership.
        Vector2Int low = Vector2Int.RoundToInt(center), high = low;
        foreach (var cell in land)
        {
            low = Vector2Int.Min(low, cell);
            high = Vector2Int.Max(high, cell);
        }
        low -= Vector2Int.one * 4;
        high += Vector2Int.one * 4;
        int w = high.x - low.x + 1, h = high.y - low.y + 1;
        var pixels = new Color32[w*h];
        var mask = new bool[w*h];
        foreach (var cell in land)
        {
            int i = cell.x-low.x + (cell.y-low.y)*w;
            if (!lakes.Contains(cell)) mask[i] = true;
            else
            {
                // Include one bank tile so the lake shader covers the waterline.
                for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++) pixels[i+dy*w+dx].g = 255;
            }
        }
        // Four empty padding cells surround the mask. Only opposite cells
        // within three steps of a shoreline can change the capped distance.
        for (int i = 0; i < pixels.Length; i++) pixels[i].r = mask[i] ? (byte)240 : (byte)16;
        var nearest = new byte[w*h];
        for (int y = 3; y < h - 3; y++)
        for (int x = 3; x < w - 3; x++)
        {
            int i = y*w+x;
            bool inside = mask[i];
            if (mask[i-1] == inside && mask[i+1] == inside &&
                mask[i-w] == inside && mask[i+w] == inside) continue;
            for (int dy = -3; dy <= 3; dy++)
            for (int dx = -3; dx <= 3; dx++)
            {
                int d = dx*dx + dy*dy;
                int j = i+dy*w+dx;
                if (d >= 16 || mask[j] == inside) continue;
                if (nearest[j] == 0 || d < nearest[j]) nearest[j] = (byte)d;
            }
        }
        for (int i = 0; i < pixels.Length; i++)
        {
            if (nearest[i] == 0) continue;
            float distance = (Mathf.Sqrt(nearest[i]) - .5f) * (mask[i] ? 1 : -1);
            pixels[i].r = (byte)Mathf.RoundToInt(127.5f + 32f * distance);
        }
        var coast = new Texture2D(w, h, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp };
        coast.SetPixelData(pixels, 0);
        coast.Apply(false, true);
        coastMaps.Add(coast);

        var names = GetTextureNamesForBiome(type);
        uint hash = unchecked((uint)(((int)center.x * 73856093) ^ ((int)center.y * 19349663)));
        var ground = Resources.Load<Texture2D>("Textures/" + names[(int)(hash % names.Count)]);
        var mat = islandMaterial ? new Material(islandMaterial) : new Material(Shader.Find("Custom/IslandShader"));
        mat.mainTexture = ground;
        mat.SetTexture("_Coast", coast);
        mat.SetFloat("_Biome", (int)type);
        mat.SetFloat("_Variation", hash % 101 / 100f);
        runtimeMaterials.Add(mat);

        var obj = new GameObject($"Island_{index}_{type}");
        obj.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
        var surface = obj.AddComponent<MeshRenderer>();
        surface.sharedMaterial = mat;
        if (Voyage.Loading && GameManager.Instance && index == GameManager.Instance.LocalIslandIndex)
            LocalSurface = surface;
        obj.transform.SetParent(transform);
        obj.transform.position = new Vector3(low.x + (w-1)*.5f, low.y + (h-1)*.5f, -.05f);
        obj.transform.localScale = new Vector3(w, h, 1);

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

    private static readonly ResourceType[] AllRequiredMaterials =
    {
        ResourceType.Wood,
        ResourceType.Stone,
        ResourceType.Iron,
        ResourceType.Gold,
        ResourceType.Animal,
        ResourceType.Fruit,
        ResourceType.Wheat
    };

    private void DistributeResources(HashSet<Vector2> cells, IslandType biome, int islandIdx, Vector2 islandCenter)
    {
        List<Vector2> cellList = new List<Vector2>(cells);
        cellList.RemoveAll(p => IsTerrainBlocked(Vector2Int.RoundToInt(p)));
        if (cellList.Count == 0) return;

        cellList.Sort((a, b) =>
        {
            int cmpX = a.x.CompareTo(b.x);
            return cmpX != 0 ? cmpX : a.y.CompareTo(b.y);
        });

        string abundance = "Normal";
        if (PhotonNetwork.InRoom && PhotonNetwork.CurrentRoom != null)
        {
            if (PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue(LobbySettingsKeys.ResourceAbundance, out object abObj) && abObj != null)
                abundance = abObj.ToString();
            else if (PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue("Abundance", out object legacyAbObj) && legacyAbObj != null)
                abundance = legacyAbObj.ToString();
        }

        float clusterMult = abundance == "Low" ? 0.65f : (abundance == "High" ? 1.50f : 1.0f);
        float chanceMult = abundance == "Low" ? 0.72f : (abundance == "High" ? 1.28f : 1.0f);
        int radiusDelta = abundance == "Low" ? -1 : (abundance == "High" ? 1 : 0);

        // Local deterministic PRNG keeps resource abundance changes isolated from global island RNG
        int seedHash = unchecked((islandIdx + 1) * 73856093 ^ Mathf.RoundToInt(cellList[0].x) * 19349663 ^ Mathf.RoundToInt(cellList[0].y) * 83492791 ^ (int)biome * 265443576);
        System.Random resRng = new System.Random(seedHash);

        ResourceConfig[] configs = GetResourceConfigsForBiome(biome);
        foreach (var cfg in configs)
        {
            int clusters = Mathf.Max(1, Mathf.RoundToInt(cfg.clusterCount * clusterMult));
            int radius = Mathf.Max(1, cfg.clusterRadius + (cfg.clusterRadius >= 2 ? radiusDelta : 0));
            float chance = Mathf.Clamp(cfg.spawnChance * chanceMult, 0.18f, 0.96f);

            for (int h = 0; h < clusters; h++)
            {
                Vector2 hubCenter = cellList[resRng.Next(0, cellList.Count)];
                CreateResourceCluster(hubCenter, cfg.type, radius, chance, resRng, islandCenter);
            }
        }

        // Guarantee at least 1 usable deposit of EVERY material on EVERY island
        // (strictly outside the central 5x5 warehouse clearance so the starting warehouse never overwrites it!)
        EnsureMinimumOneOfEachMaterial(cellList, islandCenter, resRng);
    }

    private void EnsureMinimumOneOfEachMaterial(List<Vector2> islandCells, Vector2 islandCenter, System.Random rng)
    {
        bool IsOutsideCenterWarehouse(Vector2 p) =>
            Mathf.Abs(p.x - islandCenter.x) > 2.5f || Mathf.Abs(p.y - islandCenter.y) > 2.5f;

        HashSet<ResourceType> present = new HashSet<ResourceType>();
        List<Vector2> freeCandidates = new List<Vector2>();

        for (int i = 0; i < islandCells.Count; i++)
        {
            Vector2 p = new Vector2(Mathf.Round(islandCells[i].x), Mathf.Round(islandCells[i].y));
            if (!IsOutsideCenterWarehouse(p)) continue;

            if (resourceNodes.TryGetValue(p, out ResourceType existing))
            {
                present.Add(existing);
            }
            else if (IsLand(p) && !IsTerrainBlocked(Vector2Int.RoundToInt(p)))
            {
                freeCandidates.Add(p);
            }
        }

        for (int m = 0; m < AllRequiredMaterials.Length; m++)
        {
            ResourceType req = AllRequiredMaterials[m];
            if (present.Contains(req)) continue;

            if (freeCandidates.Count > 0)
            {
                int idx = rng.Next(0, freeCandidates.Count);
                Vector2 spot = freeCandidates[idx];
                freeCandidates.RemoveAt(idx);
                SpawnResourceNode(spot, req);
                present.Add(req);
            }
            else
            {
                // Extreme fallback if island is 100% packed: replace one cell of the most abundant resource
                for (int i = 0; i < islandCells.Count; i++)
                {
                    Vector2 p = new Vector2(Mathf.Round(islandCells[i].x), Mathf.Round(islandCells[i].y));
                    if (!IsOutsideCenterWarehouse(p)) continue;
                    if (resourceNodes.TryGetValue(p, out ResourceType cur) && cur != req)
                    {
                        RemoveResourceNodeAt(p, false);
                        SpawnResourceNode(p, req);
                        present.Add(req);
                        break;
                    }
                }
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

    private void CreateResourceCluster(Vector2 center, ResourceType type, int radius, float spawnChance, System.Random rng, Vector2 islandCenter)
    {
        for (int x = -radius; x <= radius; x++)
        {
            for (int y = -radius; y <= radius; y++)
            {
                if (x * x + y * y <= radius * radius)
                {
                    Vector2 pos = new Vector2(Mathf.Round(center.x + x), Mathf.Round(center.y + y));
                    // Keep the central 5x5 Hauptlager clearing strictly free of resource deposits!
                    if (Mathf.Abs(pos.x - islandCenter.x) <= 2f && Mathf.Abs(pos.y - islandCenter.y) <= 2f)
                        continue;
                    if (IsLand(pos) && !IsTerrainBlocked(Vector2Int.RoundToInt(pos)) &&
                        !resourceNodes.ContainsKey(pos) && rng.NextDouble() < spawnChance)
                    {
                        SpawnResourceNode(pos, type);
                    }
                }
            }
        }
    }

    // Small, shared tree crowns for wood deposits. Local noise keeps the map RNG untouched.
    private Sprite GetCanopy(int variant)
    {
        if (canopies[variant]) return canopies[variant];
        const int size = 96;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
        var pixels = new Color32[size*size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            float u = (x - 44f) / 39f, v = (y - 51f) / 39f;
            float lobes = Mathf.PerlinNoise(17*variant + x*.065f, y*.065f);
            float leaves = Mathf.PerlinNoise(50 + x*.23f, variant*9 + y*.23f);
            float depth = 1 - u*u - v*v + .88f*(lobes-.5f) + .4f*(leaves-.5f);
            float shadow = 1 - (u-.16f)*(u-.16f) - (v+.18f)*(v+.18f);
            Color c = new Color(.05f,.09f,.04f, .52f*Mathf.Clamp01(shadow*4));
            if (depth > 0)
            {
                float light = .11f + .38f*depth + .23f*(v-u) + .8f*(lobes-.5f) + .66f*(leaves-.5f);
                c = Color.Lerp(new Color(.045f,.15f,.09f), new Color(.25f,.48f,.12f), light*2);
                c = Color.Lerp(c, new Color(.79f,.84f,.30f), (light-.5f)*2);
            }
            pixels[y*size+x] = c;
        }
        tex.SetPixels32(pixels);
        tex.Apply(true, true);
        return canopies[variant] = Sprite.Create(tex, new Rect(0,0,size,size), Vector2.one*.5f, size, 0, SpriteMeshType.FullRect);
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
        sr.sortingOrder = 11;
        sr.enabled = false;
        resourceNodeRenderers.Add((pos, sr, type));
        exploredVersion = -1;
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
