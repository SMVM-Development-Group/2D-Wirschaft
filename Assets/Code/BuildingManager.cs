using UnityEngine;
using Photon.Pun;
using Photon.Realtime;
using ExitGames.Client.Photon;
using System.Collections.Generic;
using System.Linq;

public enum PlacementRule { LandOnly, WaterOnly, Pier, Ship }

/// <summary>
/// Manages building/pier/ship instantiation, grid occupancy (with proper unregister!),
/// fast O(log N) binary-heap A* land & 8-direction diagonal water pathfinding with FindNearestWaterCell,
/// FogMemory integration for remote structures, and Photon building sync.
/// </summary>
public class BuildingManager : MonoBehaviour, IOnEventCallback
{
    public static BuildingManager Instance;

    private static readonly HashSet<Vector2Int> occupiedBuildingCells = new HashSet<Vector2Int>();
    private static readonly Dictionary<Vector2Int, BuildingInstance> walls = new Dictionary<Vector2Int, BuildingInstance>();
    private static readonly HashSet<Steg> stegs = new HashSet<Steg>();
    private static readonly Dictionary<Vector2Int, Steg> stegByGrid = new Dictionary<Vector2Int, Steg>();

    [Header("Building Prefabs (Preserved Scene Bindings)")]
    [SerializeField] private Material warehouseMaterial;
    [Header("Steg Prefab")]
    public GameObject stegPrefab;

    [Header("Ship Settings")]
    public int defaultShipLevel = 1;
    public float maxSailDistance = 140f;
    public int shipPathSearchRadius = 60;

    private static BuildingData runtimeMainWarehouseData;
    private static BuildingData runtimeColonyWarehouseData;

    public static int MapCellLimit => GridManager.Instance != null
        ? Mathf.CeilToInt(GridManager.Instance.HalfGridSize)
        : 500;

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

        occupiedBuildingCells.Clear();
        walls.Clear();
        stegs.Clear();
        stegByGrid.Clear();
    }

    private void OnEnable()
    {
        PhotonNetwork.AddCallbackTarget(this);
    }

    private void OnDisable()
    {
        PhotonNetwork.RemoveCallbackTarget(this);
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            occupiedBuildingCells.Clear();
            walls.Clear();
            stegs.Clear();
            stegByGrid.Clear();
            Instance = null;
        }
    }

    // ── Grid Occupancy ───────────────────────────────────────────────────────

    public static Vector2Int ToGrid(Vector2 pos) => new Vector2Int(Mathf.RoundToInt(pos.x), Mathf.RoundToInt(pos.y));

    public static bool IsOccupied(Vector2 pos)
    {
        Vector2Int g = ToGrid(pos);
        return IslandManager.IsTerrainBlocked(g) || occupiedBuildingCells.Contains(g) || stegByGrid.ContainsKey(g);
    }

    public static bool IsStegAt(Vector2 pos) => stegByGrid.ContainsKey(ToGrid(pos));

    internal static bool JoinsPierDeck(Vector2Int cell) =>
        stegByGrid.ContainsKey(cell) || IslandManager.IsLand(cell);

    private static void RefreshPierDecks(Vector2Int cell)
    {
        if (stegByGrid.TryGetValue(cell, out Steg pier)) pier.UpdateDeck();
        RefreshNeighbor(cell + Vector2Int.left);
        RefreshNeighbor(cell + Vector2Int.right);
        RefreshNeighbor(cell + Vector2Int.up);
        RefreshNeighbor(cell + Vector2Int.down);

        void RefreshNeighbor(Vector2Int neighbor)
        {
            if (stegByGrid.TryGetValue(neighbor, out Steg adjacent)) adjacent.UpdateDeck();
        }
    }

    /// <summary>
    /// Land or piers ONLY — villagers and soldiers never wade into water!
    /// </summary>
    public static bool IsWalkable(Vector2 pos)
    {
        Vector2Int grid = ToGrid(pos);
        return !walls.ContainsKey(grid) && ((IslandManager.IsLand(grid) && !IslandManager.IsTerrainBlocked(grid)) || stegByGrid.ContainsKey(grid));
    }

    internal static void RegisterWall(BuildingInstance wall)
    {
        walls[ToGrid(wall.transform.position)] = wall;
    }

    internal static void UnregisterWall(BuildingInstance wall)
    {
        Vector2Int cell = ToGrid(wall.transform.position);
        if (walls.TryGetValue(cell, out var current) && current == wall) walls.Remove(cell);
    }

    // Visit every grid cell touched by the segment, including both sides of a corner.
    public static bool IsBlockedByWall(Vector2 from, Vector2 to, BuildingInstance targetWall = null)
    {
        if (walls.Count == 0) return false;
        Vector2Int cell = ToGrid(from);
        Vector2Int end = ToGrid(to);
        Vector2 delta = to - from;
        int stepX = System.Math.Sign(delta.x);
        int stepY = System.Math.Sign(delta.y);
        float strideX = stepX == 0 ? float.PositiveInfinity : 1f / Mathf.Abs(delta.x);
        float strideY = stepY == 0 ? float.PositiveInfinity : 1f / Mathf.Abs(delta.y);
        float crossingX = stepX == 0 ? float.PositiveInfinity : (cell.x + stepX * .5f - from.x) / delta.x;
        float crossingY = stepY == 0 ? float.PositiveInfinity : (cell.y + stepY * .5f - from.y) / delta.y;

        while (cell != end)
        {
            if (cell.x != end.x && cell.y != end.y && Mathf.Abs(crossingX - crossingY) < 0.00001f)
            {
                if (Blocks(cell + new Vector2Int(stepX, 0)) || Blocks(cell + new Vector2Int(0, stepY))) return true;
                cell += new Vector2Int(stepX, stepY);
                crossingX += strideX;
                crossingY += strideY;
            }
            else if (cell.y == end.y || (cell.x != end.x && crossingX < crossingY))
            {
                cell.x += stepX;
                crossingX += strideX;
            }
            else
            {
                cell.y += stepY;
                crossingY += strideY;
            }

            if (Blocks(cell)) return true;
        }

        return false;

        bool Blocks(Vector2Int candidate) =>
            walls.TryGetValue(candidate, out var wall) && wall != targetWall;
    }

    public static bool CanPlacePierAt(Vector2Int grid)
    {
        if (IslandManager.IsLand(grid)) return false;
        if (occupiedBuildingCells.Contains(grid) || stegByGrid.ContainsKey(grid)) return false;
        return HasLandAdjacency(grid) || HasPierAdjacency(grid);
    }

    public static void RegisterOccupancy(Vector2 center, int width, int height)
    {
        float startX = -(width - 1) / 2f;
        float startY = -(height - 1) / 2f;
        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                Vector2 cell = center + new Vector2(startX + x, startY + y);
                occupiedBuildingCells.Add(ToGrid(cell));
            }
        }
    }

    public static void UnregisterOccupancy(Vector2 center, int width, int height)
    {
        float startX = -(width - 1) / 2f;
        float startY = -(height - 1) / 2f;
        for (int x = 0; x < width; x++)
        {
            for (int y = 0; y < height; y++)
            {
                Vector2 cell = center + new Vector2(startX + x, startY + y);
                occupiedBuildingCells.Remove(ToGrid(cell));
            }
        }
    }

    // ── Steg / Pier Management (Compatible with dev-franzose Steg.cs!) ───────

    public static void RegisterSteg(Steg s)
    {
        if (s == null) return;
        stegs.Add(s);
        stegByGrid[s.GridPosition] = s;
        RefreshPierDecks(s.GridPosition);
    }

    public static void UnregisterSteg(Steg s)
    {
        if (s == null) return;
        stegs.Remove(s);
        if (stegByGrid.TryGetValue(s.GridPosition, out Steg existing) && existing == s)
        {
            stegByGrid.Remove(s.GridPosition);
            RefreshPierDecks(s.GridPosition);
        }
        occupiedBuildingCells.Remove(s.GridPosition);
    }

    public static void StegGridChanged(Steg s, Vector2Int oldGrid, Vector2Int newGrid)
    {
        if (s == null) return;
        if (stegByGrid.TryGetValue(oldGrid, out Steg existing) && existing == s)
        {
            stegByGrid.Remove(oldGrid);
            occupiedBuildingCells.Remove(oldGrid);
        }
        stegByGrid[newGrid] = s;
        occupiedBuildingCells.Add(newGrid);
        RefreshPierDecks(oldGrid);
        RefreshPierDecks(newGrid);
    }

    public static void RemoveStegAtGrid(Vector2Int grid, bool broadcast = true)
    {
        if (stegByGrid.TryGetValue(grid, out Steg s) && s != null)
        {
            s.Remove();
            if (broadcast && PhotonNetwork.InRoom)
            {
                NetEvents.RaiseReliable(NetEvents.PierRemove, new object[] { grid.x, grid.y });
            }
        }
    }

    public bool PlaceStegAt(Vector2 position, bool isLocal = true, bool skipValidation = false)
    {
        Vector2Int grid = ToGrid(position);

        if (!skipValidation)
        {
            if (IslandManager.IsLand(grid)) return false;
            if (IsOccupied(grid)) return false;
            if (!HasLandAdjacency(grid) && !HasPierAdjacency(grid)) return false;
        }
        else
        {
            if (IslandManager.IsLand(grid)) return false;
            if (IsStegAt(grid)) return false;
        }

        GameObject go;
        if (stegPrefab != null)
        {
            go = Instantiate(stegPrefab);
        }
        else
        {
            go = new GameObject();
        }

        go.name = $"Steg_{grid.x}_{grid.y}";
        Steg steg = UITheme.GetOrAdd<Steg>(go);

        go.transform.localScale = Vector3.one;

        steg.Initialize(new Vector3(grid.x, grid.y, -0.22f));
        occupiedBuildingCells.Add(grid);
        if (!isLocal) FogMemory.Add(go);
        else CombatVFX.SpawnPlacementBurst(new Vector3(grid.x, grid.y, 0f), isWater: true);
        return true;
    }

    public static void OnStegRemoved(Steg removed)
    {
        UnregisterSteg(removed);
        if (Instance != null) Instance.ReevaluateSupports();
    }

    private void ReevaluateSupports()
    {
        var all = stegs.Where(s => s != null).ToList();
        HashSet<Steg> supported = new HashSet<Steg>();
        Queue<Steg> q = new Queue<Steg>();

        foreach (var s in all)
        {
            if (HasLandAdjacency(s.GridPosition))
            {
                supported.Add(s);
                q.Enqueue(s);
            }
        }

        Vector2Int[] dirs = { Vector2Int.right, Vector2Int.left, Vector2Int.up, Vector2Int.down };
        while (q.Count > 0)
        {
            Steg cur = q.Dequeue();
            for (int i = 0; i < 4; i++)
            {
                if (stegByGrid.TryGetValue(cur.GridPosition + dirs[i], out Steg n) && n != null && supported.Add(n))
                {
                    q.Enqueue(n);
                }
            }
        }

        foreach (var s in all)
        {
            if (!supported.Contains(s))
            {
                UnregisterSteg(s);
                if (s != null) Destroy(s.gameObject);
            }
        }
    }

    public static bool HasLandAdjacency(Vector2Int grid)
    {
        return IslandManager.IsLand(grid + Vector2Int.right) ||
               IslandManager.IsLand(grid + Vector2Int.left) ||
               IslandManager.IsLand(grid + Vector2Int.up) ||
               IslandManager.IsLand(grid + Vector2Int.down);
    }

    public static bool HasPierAdjacency(Vector2Int grid)
    {
        return stegByGrid.ContainsKey(grid + Vector2Int.right) ||
               stegByGrid.ContainsKey(grid + Vector2Int.left) ||
               stegByGrid.ContainsKey(grid + Vector2Int.up) ||
               stegByGrid.ContainsKey(grid + Vector2Int.down);
    }

    public static int GetPierConnectedIslandId(Vector2Int startPierCell)
    {
        Vector2Int[] dirs = { Vector2Int.right, Vector2Int.left, Vector2Int.up, Vector2Int.down };
        HashSet<Vector2Int> visited = new HashSet<Vector2Int> { startPierCell };
        Queue<Vector2Int> q = new Queue<Vector2Int>();
        q.Enqueue(startPierCell);

        int safety = 0;
        while (q.Count > 0 && safety++ < 400)
        {
            Vector2Int cur = q.Dequeue();
            for (int i = 0; i < 4; i++)
            {
                Vector2Int n = cur + dirs[i];
                int islandId = IslandManager.GetIslandIdAt(n);
                if (islandId >= 0) return islandId;
                if (stegByGrid.ContainsKey(n) && visited.Add(n)) q.Enqueue(n);
            }
        }
        return -1;
    }

    public static List<Vector2Int> GetStegPositions()
    {
        List<Vector2Int> positions = new List<Vector2Int>(stegByGrid.Count);
        foreach (var kvp in stegByGrid)
            if (kvp.Value != null) positions.Add(kvp.Key);
        return positions;
    }

    // ── Photon Building Spawn Event ──────────────────────────────────────────

    public void OnEvent(EventData photonEvent)
    {
        if (photonEvent.Code == NetEvents.ConstructionPhase &&
            photonEvent.CustomData is object[] phase && phase.Length == 2 &&
            phase[0] is int id && phase[1] is bool finished)
        {
            var site = BuildingInstance.FindByNetId(id);
            if (site && site.ownerActorNumber == photonEvent.Sender && !site.isLocal)
                site.SetConstructionPhase(finished);
            return;
        }
        if (photonEvent.Code == NetEvents.BuildingSpawn && photonEvent.CustomData is object[] data && data.Length >= 2)
        {
            string buildingName = (string)data[0];
            Vector2 pos = data[1] is Vector2 v ? v : new Vector2(System.Convert.ToSingle(data[1]), System.Convert.ToSingle(data[2]));
            int rotationDegrees = data.Length > 2 && data[1] is Vector2 ? System.Convert.ToInt32(data[2]) : 0;
            int occupiedWidth = data.Length > 3 && data[1] is Vector2 ? System.Convert.ToInt32(data[3]) : -1;
            int occupiedHeight = data.Length > 4 && data[1] is Vector2 ? System.Convert.ToInt32(data[4]) : -1;
            int ownerActor = data.Length > 5 ? System.Convert.ToInt32(data[5]) : photonEvent.Sender;
            int netId = data.Length > 6 ? System.Convert.ToInt32(data[6]) : 0;

            if (netId > 0 && BuildingInstance.FindByNetId(netId) != null) return;

            BuildingData bData = GetBuildingDataByName(buildingName);
            if (bData != null)
            {
                bool isLocal = ownerActor == NetEvents.LocalActorNumber;
                var building = SpawnBuilding(bData, pos, isLocal, rotationDegrees, occupiedWidth, occupiedHeight, ownerActor, netId, false);
                if (building && !isLocal && ownerActor == photonEvent.Sender && data.Length > 7 && data[7] is true)
                    building.WaitForOwner = true;
            }
        }
    }

    public BuildingData GetBuildingDataByName(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (name == "Lagerhaus") return GetOrCreateColonyWarehouseData();
        if (name == "Hauptlager") return GetOrCreateMainWarehouseData();

        // Always prefer canonical Resources/BuildingData assets FIRST (prevents legacy ship prefab desync!)
        BuildingData[] resourceData = Resources.LoadAll<BuildingData>("BuildingData");
        foreach (var d in resourceData)
            if (d != null && d.buildingName == name) return d;

        BuildingData[] allData = Resources.FindObjectsOfTypeAll<BuildingData>();
        foreach (var d in allData)
            if (d != null && d.buildingName == name) return d;

        return null;
    }

    public static BuildingData GetOrCreateMainWarehouseData()
    {
        if (runtimeMainWarehouseData == null)
        {
            runtimeMainWarehouseData = ScriptableObject.CreateInstance<BuildingData>();
            runtimeMainWarehouseData.buildingName = "Hauptlager";
            runtimeMainWarehouseData.placementRule = PlacementRule.LandOnly;
            runtimeMainWarehouseData.width = 3;
            runtimeMainWarehouseData.height = 3;
            runtimeMainWarehouseData.buildTime = 1f;
            runtimeMainWarehouseData.sleepCapacity = 10;
            runtimeMainWarehouseData.maxHP = 2000;
            runtimeMainWarehouseData.isWarehouseType = true;
            runtimeMainWarehouseData.fogRevealRadius = 16f;
        }
        return runtimeMainWarehouseData;
    }

    public static BuildingData GetOrCreateColonyWarehouseData()
    {
        if (runtimeColonyWarehouseData == null)
        {
            runtimeColonyWarehouseData = ScriptableObject.CreateInstance<BuildingData>();
            runtimeColonyWarehouseData.buildingName = "Lagerhaus";
            runtimeColonyWarehouseData.placementRule = PlacementRule.LandOnly;
            runtimeColonyWarehouseData.requiredResourceType = ResourceType.None;
            runtimeColonyWarehouseData.width = 3;
            runtimeColonyWarehouseData.height = 3;
            runtimeColonyWarehouseData.woodCost = 20;
            runtimeColonyWarehouseData.stoneCost = 10;
            runtimeColonyWarehouseData.buildTime = 8f;
            runtimeColonyWarehouseData.requiredWorkers = 2;
            runtimeColonyWarehouseData.sleepCapacity = 4;
            runtimeColonyWarehouseData.maxHP = 1200;
            runtimeColonyWarehouseData.isWarehouseType = true;
            runtimeColonyWarehouseData.canBuildOnOtherIslands = true;
            runtimeColonyWarehouseData.fogRevealRadius = 15f;
        }
        return runtimeColonyWarehouseData;
    }

    // ── Building Spawning ────────────────────────────────────────────────────

    public BuildingInstance SpawnBuilding(
        BuildingData data,
        Vector2 position,
        bool isLocal = true,
        int rotationDegrees = 0,
        int occupiedWidthOverride = -1,
        int occupiedHeightOverride = -1,
        int ownerActor = -1,
        int netIdOverride = 0,
        bool startConstructed = false)
    {
        if (data == null) return null;
        if (data.prefab == null && !data.isWarehouseType && data.fortificationType == FortificationType.None) return null;

        int resolvedOwner = ownerActor > 0 ? ownerActor : (isLocal ? NetEvents.LocalActorNumber : 99);
        bool resolvedLocal = resolvedOwner == NetEvents.LocalActorNumber;
        int resolvedNetId = netIdOverride > 0 ? netIdOverride : NetEvents.AllocateNetId();

        Vector3 worldPosition = new Vector3(position.x, position.y, -0.25f);
        GameObject building;
        if (data.prefab != null)
        {
            building = Instantiate(data.prefab, worldPosition, Quaternion.identity);
        }
        else if (data.fortificationType != FortificationType.None)
        {
            building = new GameObject();
            building.transform.position = worldPosition;
            building.AddComponent<SpriteRenderer>();
        }
        else
        {
            building = CreateWarehouseSpriteObject(position, occupiedWidthOverride > 0 ? occupiedWidthOverride : data.width, occupiedHeightOverride > 0 ? occupiedHeightOverride : data.height);
        }

        building.name = $"{data.buildingName}_{resolvedNetId}";
        int occupiedWidth = occupiedWidthOverride > 0 ? occupiedWidthOverride : data.width;
        int occupiedHeight = occupiedHeightOverride > 0 ? occupiedHeightOverride : data.height;

        // Guarantee vertical ship sprites ALWAYS align their long axis with the placed footprint!
        int rot = Mathf.RoundToInt(Mathf.Repeat(rotationDegrees, 360f));
        if (data.placementRule == PlacementRule.Ship)
        {
            if (occupiedWidth > occupiedHeight && (rot == 0 || rot == 180))
                rot = 90;
            else if (occupiedHeight > occupiedWidth && (rot == 90 || rot == 270))
                rot = 0;
        }
        building.transform.rotation = Quaternion.Euler(0f, 0f, rot);

        building.transform.localScale = Vector3.one;
        float naturalW = 1f, naturalH = 1f;

        SpriteRenderer buildingSR = building.GetComponentInChildren<SpriteRenderer>();
        Sprite art = SettlementArt.For(data);
        if (buildingSR && art) buildingSR.sprite = art;
        if (buildingSR != null && buildingSR.sprite != null)
        {
            naturalW = buildingSR.sprite.bounds.size.x;
            naturalH = buildingSR.sprite.bounds.size.y;
            buildingSR.sortingOrder = Mathf.Max(buildingSR.sortingOrder, 16);
        }
        else
        {
            Renderer buildingRend = building.GetComponentInChildren<Renderer>();
            if (buildingRend != null)
            {
                naturalW = buildingRend.bounds.size.x;
                naturalH = buildingRend.bounds.size.y;
            }
        }

        if (naturalW <= 0.01f) naturalW = 1f;
        if (naturalH <= 0.01f) naturalH = 1f;

        float targetW = (rot == 90 || rot == 270) ? occupiedHeight : occupiedWidth;
        float targetH = (rot == 90 || rot == 270) ? occupiedWidth : occupiedHeight;

        // Uniform aspect-preserving scale (eliminates stretched/distorted sprites!)
        float uniformScale = Mathf.Min(targetW / naturalW, targetH / naturalH);
        building.transform.localScale = new Vector3(uniformScale, uniformScale, 1f);

        // Remove any 3D Collider immediately so AddComponent<BoxCollider2D>() never fails!
        Collider existing3D = building.GetComponent<Collider>();
        if (existing3D != null) DestroyImmediate(existing3D);

        BoxCollider2D box = UITheme.GetOrAdd<BoxCollider2D>(building);
        if (box != null)
        {
            // Keep collider matching the exact grid footprint regardless of uniform visual aspect!
            float invU = uniformScale > 0.001f ? (1f / uniformScale) : 1f;
            box.size = new Vector2(targetW * invU, targetH * invU);
        }

        BuildingInstance instance = building.AddComponent<BuildingInstance>();
        instance.data = data;
        instance.AssignNetId(resolvedNetId);
        instance.ownerActorNumber = resolvedOwner;
        instance.isLocal = resolvedLocal;
        instance.footprintWidthOverride = occupiedWidth;
        instance.footprintHeightOverride = occupiedHeight;
        instance.startPreConstructed = startConstructed;
        instance.InitializeStatsImmediate();

        if (data.isWarehouseType)
        {
            Warehouse warehouse = UITheme.GetOrAdd<Warehouse>(building);
            warehouse.ownerActorNumber = resolvedOwner;
            warehouse.isLocal = resolvedLocal;
            warehouse.isMainWarehouse = false;
            warehouse.maxHealth = data.maxHP > 0 ? data.maxHP : 1200;
            warehouse.currentHealth = warehouse.maxHealth;
            warehouse.storageCapacity = 100;
            // Only register colony warehouse ownership once constructed (prevents 0% blueprint exploit!)
            if (startConstructed)
                WarehouseManager.Instance?.RegisterWarehouse(warehouse);
        }

        if (data.placementRule == PlacementRule.Pier)
        {
            Steg steg = UITheme.GetOrAdd<Steg>(building);
            steg.Initialize(new Vector3(position.x, position.y, -0.22f));
        }

        if (data.placementRule == PlacementRule.Ship)
        {
            Ship ship = UITheme.GetOrAdd<Ship>(building);
            ship.netId = resolvedNetId;
            ship.ownerActorNumber = resolvedOwner;
            ship.isLocal = resolvedLocal;
            ship.spawnOrigin = ToGrid(position);
            if (data.shipData != null) ship.shipData = data.shipData;
            string bn = (data.buildingName ?? "").ToLowerInvariant();
            if (bn.Contains("small") || bn.Contains("klein")) ship.shipLevel = 1;
            else if (bn.Contains("medium") || bn.Contains("normal") || bn.Contains("mittel")) ship.shipLevel = 2;
            else if (bn.Contains("large") || bn.Contains("big") || bn.Contains("groß") || bn.Contains("gross") || bn.Contains("krieg")) ship.shipLevel = 3;
            ship.SyncFromData();
        }

        if (data.isDefenseTower)
        {
            UITheme.GetOrAdd<DefenseTower>(building);
        }

        float revealRad;
        if (data.placementRule == PlacementRule.Ship)
        {
            Ship shComp = building.GetComponent<Ship>();
            int lvl = shComp != null ? shComp.shipLevel : 1;
            revealRad = lvl >= 3 ? 12f : (lvl == 2 ? 10f : 9f);
        }
        else if (data.isDefenseTower) revealRad = data.fogRevealRadius > 0f ? data.fogRevealRadius : 20f;
        else if (data.isWarehouseType) revealRad = data.fogRevealRadius > 0f ? data.fogRevealRadius : 15f;
        else revealRad = Mathf.Clamp(data.fogRevealRadius > 0f ? data.fogRevealRadius : 7f, 5f, 12f);

        FogRevealer revealer = UITheme.GetOrAdd<FogRevealer>(building);
        // Disable BEFORE Configure on unbuilt blueprints so 0% blueprints NEVER scout Fog of War!
        if (!startConstructed)
        {
            revealer.enabled = false;
            revealer.radius = revealRad;
            revealer.isLocalPlayer = resolvedLocal;
        }
        else
        {
            revealer.Configure(resolvedLocal, revealRad);
        }

        if (!resolvedLocal)
        {
            FogMemory.Add(building);
        }

        instance.ApplyOwnerVisualTint();
        instance.PlayPlacementBounce();
        if (resolvedLocal)
        {
            CombatVFX.SpawnPlacementBurst(position, data.placementRule == PlacementRule.Ship || data.placementRule == PlacementRule.WaterOnly);
        }
        RegisterOccupancy(position, occupiedWidth, occupiedHeight);
        if (startConstructed && data.fortificationType == FortificationType.Wall) RegisterWall(instance);
        return instance;
    }

    public BuildingInstance SpawnMainWarehouse(Vector2 position, bool isLocal = true, int ownerActor = -1)
    {
        int resolvedOwner = ownerActor > 0 ? ownerActor : (isLocal ? NetEvents.LocalActorNumber : 99);
        bool resolvedLocal = resolvedOwner == NetEvents.LocalActorNumber;
        int deterministicNetId = resolvedOwner * 100000 + 99999;

        BuildingInstance existing = BuildingInstance.FindByNetId(deterministicNetId);
        if (existing != null) return existing;

        BuildingData mainData = GetOrCreateMainWarehouseData();
        GameObject warehouse = CreateWarehouseSpriteObject(position, 3, 3);
        warehouse.name = resolvedLocal ? $"MyWarehouse_{resolvedOwner}" : $"EnemyWarehouse_{resolvedOwner}";

        // Exact 3x3 world-space collider regardless of uniform visual sprite scale
        BoxCollider2D box = UITheme.GetOrAdd<BoxCollider2D>(warehouse);
        if (box != null)
        {
            float invX = Mathf.Abs(warehouse.transform.localScale.x) > 0.001f ? 1f / warehouse.transform.localScale.x : 1f;
            float invY = Mathf.Abs(warehouse.transform.localScale.y) > 0.001f ? 1f / warehouse.transform.localScale.y : 1f;
            box.size = new Vector2(3f * invX, 3f * invY);
        }

        FogRevealer revealer = warehouse.AddComponent<FogRevealer>();
        revealer.Configure(resolvedLocal, 16f);

        Warehouse wh = warehouse.AddComponent<Warehouse>();
        wh.ownerActorNumber = resolvedOwner;
        wh.isLocal = resolvedLocal;
        wh.isMainWarehouse = true;
        wh.maxHealth = mainData.maxHP;
        wh.currentHealth = mainData.maxHP;
        wh.storageCapacity = 200;

        BuildingInstance lodging = warehouse.AddComponent<BuildingInstance>();
        lodging.data = mainData;
        lodging.netId = deterministicNetId;
        lodging.ownerActorNumber = resolvedOwner;
        lodging.isLocal = resolvedLocal;
        lodging.isPreBuiltLodging = true;
        lodging.startPreConstructed = true;
        lodging.displayNameOverride = "Hauptlager";
        lodging.sleepCapacityOverride = mainData.sleepCapacity;
        lodging.footprintWidthOverride = 3;
        lodging.footprintHeightOverride = 3;
        lodging.InitializeStatsImmediate();
        lodging.ApplyOwnerVisualTint();

        if (!resolvedLocal)
        {
            FogMemory.Add(warehouse);
        }

        RegisterOccupancy(position, 3, 3);
        WarehouseManager.Instance?.RegisterWarehouse(wh);
        return lodging;
    }

    /// <summary>
    /// Creates a crisp, bright, aspect-preserving 2D SpriteRenderer warehouse (never invisible/black under URP Lit!).
    /// </summary>
    private GameObject CreateWarehouseSpriteObject(Vector2 position, float targetWidth, float targetHeight)
    {
        GameObject go = new GameObject("WarehouseVisual");
        go.transform.position = new Vector3(position.x, position.y, -0.25f);

        SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
        sr.sortingOrder = 18;

        Sprite whSprite = SettlementArt.Get(SettlementArt.Tile.Hall);
        if (!whSprite) whSprite = UITheme.LoadCachedSprite("warehouse_texture");
        if (whSprite == null) whSprite = UITheme.LoadCachedSprite("Textures/warehouse_texture");

        if (whSprite != null)
        {
            sr.sprite = whSprite;
            Vector2 sz = whSprite.bounds.size;
            float uni = Mathf.Min(
                sz.x > 0.01f ? targetWidth / sz.x : 1f,
                sz.y > 0.01f ? targetHeight / sz.y : 1f);
            go.transform.localScale = new Vector3(uni, uni, 1f);
        }
        else
        {
            sr.sprite = UITheme.RoundedPanelSprite;
            sr.color = new Color(0.76f, 0.58f, 0.34f, 1f);
            go.transform.localScale = new Vector3(targetWidth, targetHeight, 1f);
        }

        return go;
    }

    // ── Fast Binary-Heap A* Pathfinding (Land & 8-Dir Diagonal Water!) ───────

    public static List<Vector2> FindPath(Vector2 start, Vector2 destination, int maxIterations = 8000) =>
        FindLandPath(start, destination, maxIterations, null, null);

    internal static List<Vector2> FindSiegePath(Vector2 start, Vector2 destination, int ownerActor,
        out BuildingInstance breach, int maxIterations = 8000, BuildingInstance targetWall = null)
    {
        breach = null;
        var path = FindLandPath(start, destination, maxIterations, null, targetWall);
        if (path.Count > 0 || walls.Count == 0) return path;

        path = FindLandPath(start, destination, maxIterations, ownerActor, targetWall);
        for (int i = 0; i < path.Count; i++)
        {
            if (!walls.TryGetValue(ToGrid(path[i]), out breach)) continue;
            path.RemoveRange(i, path.Count - i);
            break;
        }
        return path;
    }

    private static List<Vector2> FindLandPath(Vector2 start, Vector2 destination, int maxIterations,
        int? breachingActor, BuildingInstance targetWall)
    {
        List<Vector2> empty = new List<Vector2>();
        Vector2Int startGrid = ToGrid(start);
        Vector2Int destGrid = ToGrid(destination);

        // A unit can leave the tile it stood on when a wall finished building.
        if (!IsWalkable(startGrid) && !walls.ContainsKey(startGrid)) startGrid = FindNearestWalkableCell(startGrid, 2);
        if (targetWall == null && !IsWalkable(destGrid)) destGrid = FindNearestWalkableCell(destGrid, 2);

        if ((!IsWalkable(startGrid) && !walls.ContainsKey(startGrid)) || (targetWall == null && !IsWalkable(destGrid))) return empty;
        if (IsGoal(startGrid)) { empty.Add(startGrid); return empty; }

        MinHeap frontier = new MinHeap();
        frontier.Push(startGrid, 0f);

        Dictionary<Vector2Int, Vector2Int> cameFrom = new Dictionary<Vector2Int, Vector2Int>();
        Dictionary<Vector2Int, float> costSoFar = new Dictionary<Vector2Int, float> { [startGrid] = 0f };
        HashSet<Vector2Int> closed = new HashSet<Vector2Int>();
        Vector2Int[] dirs = { Vector2Int.up, Vector2Int.down, Vector2Int.left, Vector2Int.right };

        int iterations = 0;
        while (frontier.Count > 0 && iterations++ < maxIterations)
        {
            Vector2Int current = frontier.Pop();
            if (IsGoal(current)) return ReconstructPath(cameFrom, current);
            if (!closed.Add(current)) continue;

            float currentCost = costSoFar[current];
            for (int i = 0; i < 4; i++)
            {
                Vector2Int next = current + dirs[i];
                float newCost = currentCost + 1f;
                if (!IsWalkable(next))
                {
                    if (!breachingActor.HasValue || !walls.TryGetValue(next, out var wall) ||
                        wall.ownerActorNumber == breachingActor.Value) continue;
                    newCost += 25f;
                }
                if (costSoFar.TryGetValue(next, out float existing) && newCost >= existing) continue;

                costSoFar[next] = newCost;
                cameFrom[next] = current;
                frontier.Push(next, newCost + Manhattan(next, destGrid) * 1.001f);
            }
        }

        return empty;

        bool IsGoal(Vector2Int cell) => targetWall == null ? cell == destGrid : Manhattan(cell, destGrid) <= 1f;
    }

    /// <summary>
    /// Open navigable water for ships: neither land NOR piers (Stege)!
    /// </summary>
    public static bool IsNavigableWater(Vector2Int grid)
    {
        return !IslandManager.IsLand(grid) && !stegByGrid.ContainsKey(grid);
    }

    public static bool IsNavigableWater(Vector2 pos) => IsNavigableWater(ToGrid(pos));

    public static Vector2Int FindNearestWalkableCell(Vector2Int from, int maxRadius = 4)
    {
        if (IsWalkable(from)) return from;
        for (int r = 1; r <= maxRadius; r++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    if (Mathf.Abs(dx) != r && Mathf.Abs(dy) != r) continue;
                    Vector2Int n = new Vector2Int(from.x + dx, from.y + dy);
                    if (IsWalkable(n)) return n;
                }
            }
        }
        return from;
    }

    /// <summary>
    /// BFS to snap a land or pier coordinate to the nearest reachable open water cell!
    /// </summary>
    public static Vector2Int FindNearestWaterCell(Vector2Int from, int maxRadius = 150)
    {
        if (IsNavigableWater(from)) return from;

        Queue<Vector2Int> queue = new Queue<Vector2Int>();
        HashSet<Vector2Int> visited = new HashSet<Vector2Int>();
        queue.Enqueue(from);
        visited.Add(from);

        Vector2Int[] dirs =
        {
            new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1),
            new Vector2Int(1, 1), new Vector2Int(-1, 1), new Vector2Int(1, -1), new Vector2Int(-1, -1)
        };

        while (queue.Count > 0)
        {
            Vector2Int curr = queue.Dequeue();
            if (Mathf.Abs(curr.x - from.x) > maxRadius || Mathf.Abs(curr.y - from.y) > maxRadius) continue;

            for (int i = 0; i < dirs.Length; i++)
            {
                Vector2Int n = curr + dirs[i];
                if (visited.Add(n))
                {
                    if (IsNavigableWater(n)) return n;
                    queue.Enqueue(n);
                }
            }
        }
        return from;
    }

    /// <summary>
    /// 8-Direction Octile A* water pathfinding avoiding BOTH land AND piers (Stege),
    /// with corner-cutting prevention & automatic pier/shore snapping!
    /// </summary>
    public static List<Vector2> FindWaterPath(Vector2 start, Vector2 destination, int maxIterations = 60000)
    {
        Vector2Int startGrid = ToGrid(start);
        Vector2Int destGrid = ToGrid(destination);
        List<Vector2> empty = new List<Vector2>();

        if (!IsNavigableWater(startGrid)) startGrid = FindNearestWaterCell(startGrid);
        if (!IsNavigableWater(destGrid)) destGrid = FindNearestWaterCell(destGrid);

        if (startGrid == destGrid)
        {
            empty.Add(new Vector2(destGrid.x, destGrid.y));
            return empty;
        }

        int bound = MapCellLimit;
        MinHeap frontier = new MinHeap();
        frontier.Push(startGrid, 0f);

        Dictionary<Vector2Int, Vector2Int> cameFrom = new Dictionary<Vector2Int, Vector2Int>();
        Dictionary<Vector2Int, float> costSoFar = new Dictionary<Vector2Int, float> { [startGrid] = 0f };
        HashSet<Vector2Int> closed = new HashSet<Vector2Int>();

        Vector2Int[] dirs =
        {
            new Vector2Int(1, 0), new Vector2Int(-1, 0), new Vector2Int(0, 1), new Vector2Int(0, -1),
            new Vector2Int(1, 1), new Vector2Int(-1, 1), new Vector2Int(1, -1), new Vector2Int(-1, -1)
        };
        float[] stepCosts = { 1f, 1f, 1f, 1f, 1.4142f, 1.4142f, 1.4142f, 1.4142f };

        int iterations = 0;
        while (frontier.Count > 0 && iterations++ < maxIterations)
        {
            Vector2Int current = frontier.Pop();
            if (current == destGrid) return ReconstructPath(cameFrom, destGrid);
            if (!closed.Add(current)) continue;

            float currentCost = costSoFar[current];
            for (int i = 0; i < dirs.Length; i++)
            {
                Vector2Int next = current + dirs[i];
                if (next.x < -bound || next.x > bound || next.y < -bound || next.y > bound) continue;
                if (!IsNavigableWater(next)) continue;

                // Prevent cutting diagonally across land OR pier corners!
                if (i >= 4)
                {
                    if (!IsNavigableWater(new Vector2Int(current.x + dirs[i].x, current.y)) ||
                        !IsNavigableWater(new Vector2Int(current.x, current.y + dirs[i].y)))
                    {
                        continue;
                    }
                }

                float newCost = currentCost + stepCosts[i];
                if (costSoFar.TryGetValue(next, out float existing) && newCost >= existing) continue;

                costSoFar[next] = newCost;
                cameFrom[next] = current;
                frontier.Push(next, newCost + OctileDistance(next, destGrid) * 1.001f);
            }
        }

        return empty;
    }

    private static List<Vector2> ReconstructPath(Dictionary<Vector2Int, Vector2Int> cameFrom, Vector2Int destination)
    {
        List<Vector2> path = new List<Vector2> { new Vector2(destination.x, destination.y) };
        Vector2Int current = destination;
        while (cameFrom.TryGetValue(current, out Vector2Int prev))
        {
            current = prev;
            path.Add(new Vector2(current.x, current.y));
        }
        path.Reverse();
        if (path.Count > 0) path.RemoveAt(0);
        return path;
    }

    private static float Manhattan(Vector2Int a, Vector2Int b) => Mathf.Abs(a.x - b.x) + Mathf.Abs(a.y - b.y);

    private static float OctileDistance(Vector2Int a, Vector2Int b)
    {
        int dx = Mathf.Abs(a.x - b.x);
        int dy = Mathf.Abs(a.y - b.y);
        return (dx + dy) + (1.4142f - 2f) * Mathf.Min(dx, dy);
    }

    public static HashSet<Vector2Int> FloodFillIsland(Vector2Int start, int maxCells = 10000)
    {
        var island = new HashSet<Vector2Int>();
        if (!IslandManager.IsLand(start)) return island;

        var queue = new Queue<Vector2Int>();
        queue.Enqueue(start);
        island.Add(start);
        Vector2Int[] dirs = { Vector2Int.right, Vector2Int.left, Vector2Int.up, Vector2Int.down };

        while (queue.Count > 0 && island.Count < maxCells)
        {
            Vector2Int current = queue.Dequeue();
            for (int i = 0; i < 4; i++)
            {
                Vector2Int next = current + dirs[i];
                if (!island.Contains(next) && IslandManager.IsLand(next))
                {
                    island.Add(next);
                    queue.Enqueue(next);
                }
            }
        }
        return island;
    }

    private sealed class MinHeap
    {
        private readonly List<(Vector2Int node, float priority)> heap = new List<(Vector2Int, float)>(128);
        public int Count => heap.Count;

        public void Push(Vector2Int node, float priority)
        {
            heap.Add((node, priority));
            int i = heap.Count - 1;
            while (i > 0)
            {
                int parent = (i - 1) >> 1;
                if (heap[parent].priority <= heap[i].priority) break;
                var tmp = heap[parent]; heap[parent] = heap[i]; heap[i] = tmp;
                i = parent;
            }
        }

        public Vector2Int Pop()
        {
            Vector2Int result = heap[0].node;
            int last = heap.Count - 1;
            heap[0] = heap[last];
            heap.RemoveAt(last);

            int i = 0;
            while (true)
            {
                int left = (i << 1) + 1;
                int right = left + 1;
                int smallest = i;
                if (left < heap.Count && heap[left].priority < heap[smallest].priority) smallest = left;
                if (right < heap.Count && heap[right].priority < heap[smallest].priority) smallest = right;
                if (smallest == i) break;
                var tmp = heap[i]; heap[i] = heap[smallest]; heap[smallest] = tmp;
                i = smallest;
            }
            return result;
        }
    }
}
