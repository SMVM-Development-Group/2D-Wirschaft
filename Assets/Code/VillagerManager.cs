using UnityEngine;
using System.Collections.Generic;
using Photon.Pun;

/// <summary>
/// Manages local & remote villagers, construction dispatch, food consumption, and mood simulation.
/// Fixes:
/// - Null-checks pendingBuildings safely (eliminates per-frame NRE when blueprints are cancelled)
/// - Prefers same-island workers for construction & building operation
/// - Counts ONLY local villagers in HUD, globalMood, food consumption, and alerts
/// - Spawns starting population strictly on valid unoccupied land cells
/// - Tracks bed count vs population so housing status is transparent to the player
/// </summary>
public class VillagerManager : MonoBehaviour
{
    public static VillagerManager Instance;

    public GameObject villagerPrefab;
    public float wanderRadius = 15f;
    public float globalMood = 65f;

    private readonly List<Villager> activeVillagers = new List<Villager>();
    private readonly List<BuildingInstance> pendingBuildings = new List<BuildingInstance>();
    private readonly List<Villager> workerCandidatesScratch = new List<Villager>(16);

    public IReadOnlyList<Villager> ActiveVillagers => activeVillagers;

    private float wheatConsumptionAccum;
    private float luxuryConsumptionAccum;
    private float hudRefreshTimer;
    private float alertTimer;
    private float workerAssignTimer;
    private float cachedFoodMoodEffect;

    private System.Predicate<Villager> removeDestroyed;
    private void Awake()
    {
        removeDestroyed = RemoveDestroyed;
        if (Instance == null)
        {
            Instance = this;
        }
        else
        {
            Destroy(gameObject);
            return;
        }

        if (villagerPrefab == null)
            villagerPrefab = Resources.Load<GameObject>("Villager");
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        activeVillagers.RemoveAll(removeDestroyed);

        workerAssignTimer += Time.deltaTime;
        if (workerAssignTimer >= 0.45f)
        {
            workerAssignTimer = 0f;
            TryAssignWorkers();
        }
        UpdateFoodAndMood();

        hudRefreshTimer += Time.unscaledDeltaTime;
        if (hudRefreshTimer >= 0.25f)
        {
            hudRefreshTimer = 0f;
            UpdateHUD();
            BroadcastVillagers();
        }

        alertTimer += Time.deltaTime;
        if (alertTimer >= 4f)
        {
            alertTimer = 0f;
            CheckAlerts();
        }
    }

    public Villager FindEnemyNear(Vector2 center, float radius, int attacker)
    {
        Villager best = null;
        float limit = radius * radius;
        foreach (var v in activeVillagers)
        {
            if (v == null || v.ownerActorNumber == attacker) continue;
            float distance = ((Vector2)v.transform.position - center).sqrMagnitude;
            if (distance > limit || !v.CanBeAttackedBy(attacker)) continue;
            best = v;
            limit = distance;
        }
        return best;
    }

    // Keep the four-int wire format. Even with five bytes per encoded int,
    // a full packet stays below 1 KB before the Photon headers.
    private const int SnapshotFields = 48 * 4;
    private readonly List<int> snapshot = new List<int>(SnapshotFields);
    private readonly Dictionary<int, Villager> villagersById = new();
    private readonly Dictionary<int, (Vector3Int state, bool repeat)> sentStates = new();
    private int snapshotTick;

    private bool RemoveDestroyed(Villager v)
    {
        if (v != null) return false;
        // A destroyed Unity object still has its managed netId.
        if (!ReferenceEquals(v, null)) ForgetVillager(v);
        return true;
    }

    private void ForgetVillager(Villager v)
    {
        if (!villagersById.TryGetValue(v.netId, out var current) || !ReferenceEquals(current, v)) return;
        villagersById.Remove(v.netId);
        sentStates.Remove(v.netId);
    }

    internal void RefreshVillagerSnapshots() => sentStates.Clear();

    private void FlushSnapshot(System.Action<int[]> send)
    {
        if (snapshot.Count == 0) return;
        send(snapshot.ToArray());
        snapshot.Clear();
    }

    private void BroadcastVillagers()
    {
        if (!PhotonNetwork.InRoom || PhotonNetwork.CurrentRoom.PlayerCount < 2) return;
        CollectVillagerSnapshots(data => NetEvents.RaiseUnreliable(NetEvents.VillagerState, data));
    }

    private void CollectVillagerSnapshots(System.Action<int[]> send)
    {
        snapshotTick = (snapshotTick + 1) & 7;
        foreach (var v in activeVillagers)
        {
            if (v == null || !v.isLocal || v.Health <= 0f) continue;
            Vector2 pos = v.transform.position;
            int hp = Mathf.Max(1, Mathf.RoundToInt(v.Health));
            var state = new Vector3Int(Mathf.RoundToInt(pos.x * 100f), Mathf.RoundToInt(pos.y * 100f),
                v.Exposed ? hp : -hp);
            // Repeat changes once. Stagger idle refreshes over eight ticks so lost
            // packets repair themselves without periodic full-population spikes.
            bool changed = !sentStates.TryGetValue(v.netId, out var last) || last.state != state;
            if (!changed && !last.repeat && (v.netId & 7) != snapshotTick) continue;
            sentStates[v.netId] = (state, changed);
            snapshot.Add(v.netId);
            snapshot.Add(state.x);
            snapshot.Add(state.y);
            snapshot.Add(state.z);
            if (snapshot.Count == SnapshotFields) FlushSnapshot(send);
        }
        FlushSnapshot(send);
    }

    public void ReceiveVillagers(int sender, int[] data)
    {
        for (int i = 0; i + 3 < data.Length; i += 4)
            if (villagersById.TryGetValue(data[i], out Villager v) && v && !v.isLocal && v.ownerActorNumber == sender)
                v.ApplySnapshot(new Vector2(data[i + 1], data[i + 2]) * 0.01f, data[i + 3]);
    }

    public Villager FindByNetId(int netId)
    {
        return netId > 0 && villagersById.TryGetValue(netId, out var v) && v ? v : null;
    }

    public int GetLocalVillagerCount()
    {
        int count = 0;
        for (int i = 0; i < activeVillagers.Count; i++)
        {
            if (activeVillagers[i] != null && activeVillagers[i].isLocal) count++;
        }
        return count;
    }

    public int GetTotalLocalBeds()
    {
        int beds = 0;
        for (int i = 0; i < BuildingInstance.AllBuildings.Count; i++)
        {
            BuildingInstance b = BuildingInstance.AllBuildings[i];
            if (b != null && b.isLocal && b.IsConstructed() && b.ProvidesSleep)
                beds += b.GetSleepCapacity();
        }
        return beds;
    }

    // Share one census across all houses. Refresh before a birth in case ownership
    // or capacity changed since another house ran earlier in this frame.
    private readonly Dictionary<int, int> freeBedsByIsland = new Dictionary<int, int>();
    private int censusFrame = -1;
    private int population;
    private int capacity;

    public bool CanGrowAt(Vector2 position, out int residents, out int beds, bool refresh = false)
    {
        if (refresh || censusFrame != Time.frameCount)
        {
            censusFrame = Time.frameCount;
            freeBedsByIsland.Clear();
            population = capacity = 0;
            foreach (var b in BuildingInstance.AllBuildings)
            {
                if (b == null || !b.isLocal || !b.IsConstructed()) continue;
                int count = b.GetSleepCapacity();
                if (count <= 0) continue;
                capacity += count;
                int island = IslandManager.GetIslandIdAt(b.transform.position);
                freeBedsByIsland.TryGetValue(island, out int available);
                freeBedsByIsland[island] = available + count;
            }
            foreach (var v in activeVillagers)
            {
                if (v == null || !v.isLocal) continue;
                population++;
                int island = ResolveEntityIslandId(v.transform.position);
                if (freeBedsByIsland.TryGetValue(island, out int available))
                    freeBedsByIsland[island] = available - 1;
            }
        }
        residents = population;
        beds = capacity;
        int target = IslandManager.GetIslandIdAt(position);
        return population < capacity && target >= 0 &&
               freeBedsByIsland.TryGetValue(target, out int free) && free > 0;
    }

    public static (int villagers, int workers) GetStartingPopulation()
    {
        int startVillagers = 10;
        int startWorkers = 2;

        if (PhotonNetwork.InRoom && PhotonNetwork.CurrentRoom != null)
        {
            var props = PhotonNetwork.CurrentRoom.CustomProperties;
            if (props.TryGetValue(LobbySettingsKeys.StartVillagers, out object vObj))
                startVillagers = Mathf.Clamp(System.Convert.ToInt32(vObj), 2, 40);
            if (props.TryGetValue(LobbySettingsKeys.StartWorkers, out object wObj))
                startWorkers = Mathf.Clamp(System.Convert.ToInt32(wObj), 1, 15);
        }

        return (startVillagers, startWorkers);
    }

    public void SpawnStartingPopulation(int islandIndex)
    {
        var (startVillagers, startWorkers) = GetStartingPopulation();
        Vector2 islandCenter = IslandManager.Instance != null
            ? IslandManager.Instance.GetIslandPosition(islandIndex)
            : Vector2.zero;

        for (int i = 0; i < startWorkers; i++)
        {
            Vector2 pos = FindSafeLandAround(islandCenter, 3f, 8f);
            SpawnVillagerAt(pos, Villager.Role.Worker, true);
        }

        for (int i = 0; i < startVillagers; i++)
        {
            Vector2 pos = FindSafeLandAround(islandCenter, 3f, 10f);
            SpawnVillagerAt(pos, Villager.Role.Villager, true);
        }

        UpdateHUD();
    }

    private Vector2 FindSafeLandAround(Vector2 center, float minR, float maxR)
    {
        for (int attempt = 0; attempt < 30; attempt++)
        {
            float angle = Random.Range(0f, Mathf.PI * 2f);
            float dist = Random.Range(minR, maxR);
            Vector2 c = new Vector2(Mathf.Round(center.x + Mathf.Cos(angle) * dist), Mathf.Round(center.y + Mathf.Sin(angle) * dist));
            if (IslandManager.IsLand(c) && !BuildingManager.IsOccupied(c))
            {
                return c;
            }
        }
        // Deterministic concentric ring fallback (never spawns villagers in lakes or water!)
        Vector2Int origin = BuildingManager.ToGrid(center);
        for (int r = 1; r <= 12; r++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    if (Mathf.Abs(dx) != r && Mathf.Abs(dy) != r) continue;
                    Vector2Int cell = new Vector2Int(origin.x + dx, origin.y + dy);
                    if (IslandManager.IsLand(cell) && !BuildingManager.IsOccupied(cell))
                        return new Vector2(cell.x, cell.y);
                }
            }
        }
        return center + new Vector2(2f, -2f);
    }

    public Villager SpawnVillagerAt(Vector2 position, Villager.Role role, bool isLocal = true, int ownerActor = -1, int netIdOverride = 0)
    {
        GameObject go;
        if (villagerPrefab != null)
        {
            go = Instantiate(villagerPrefab, new Vector3(position.x, position.y, -0.22f), Quaternion.identity);
        }
        else
        {
            go = new GameObject($"Villager_{role}");
            go.transform.position = new Vector3(position.x, position.y, -0.22f);
            SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
            sr.sortingOrder = 20;
        }

        Villager v = UITheme.GetOrAdd<Villager>(go);
        v.role = role;
        v.ownerActorNumber = ownerActor > 0 ? ownerActor : (isLocal ? NetEvents.LocalActorNumber : 99);
        v.isLocal = v.ownerActorNumber == NetEvents.LocalActorNumber;
        v.netId = netIdOverride > 0 ? netIdOverride : NetEvents.AllocateNetId();
        v.ApplyRoleVisual();

        if (!v.isLocal)
        {
            FogMemory.Add(go);
        }

        activeVillagers.Add(v);
        villagersById[v.netId] = v;
        if (v.isLocal) censusFrame = -1;
        return v;
    }

    public void RequestConstruction(BuildingInstance building)
    {
        if (building != null && !pendingBuildings.Contains(building))
        {
            pendingBuildings.Add(building);
        }
    }

    private void TryAssignWorkers()
    {
        for (int i = pendingBuildings.Count - 1; i >= 0; i--)
        {
            BuildingInstance b = pendingBuildings[i];
            if (b == null || b.IsConstructed())
            {
                pendingBuildings.RemoveAt(i);
                continue;
            }

            if (!b.NeedsMoreWorkers()) continue;

            // A ship can touch several pier networks. Let the actual path decide eligibility.
            bool ship = b.data.placementRule == PlacementRule.Ship;
            int targetIsland = ship ? -1 : ResolveBuildingIslandId(b);
            Vector2 accessPos = ship ? (Vector2)b.transform.position : b.GetNearestWalkableAccessPoint(b.transform.position);

            // Gather all free local workers on the same island (including workers standing on piers!)
            workerCandidatesScratch.Clear();
            for (int w = 0; w < activeVillagers.Count; w++)
            {
                Villager v = activeVillagers[w];
                if (v == null || !v.isLocal || v.role != Villager.Role.Worker || v.IsBusy()) continue;
                if (targetIsland >= 0 && ResolveEntityIslandId(v.transform.position) != targetIsland) continue;
                workerCandidatesScratch.Add(v);
            }

            workerCandidatesScratch.Sort((a, c) =>
                Vector2.SqrMagnitude((Vector2)a.transform.position - accessPos)
                    .CompareTo(Vector2.SqrMagnitude((Vector2)c.transform.position - accessPos)));

            for (int cIdx = 0; cIdx < workerCandidatesScratch.Count && b.NeedsMoreWorkers(); cIdx++)
            {
                workerCandidatesScratch[cIdx].AssignToBuild(b);
            }
        }
    }

    private static int ResolveEntityIslandId(Vector2 pos)
    {
        int direct = IslandManager.GetIslandIdAt(pos);
        if (direct >= 0) return direct;
        return BuildingManager.GetPierConnectedIslandId(BuildingManager.ToGrid(pos));
    }

    private static int ResolveBuildingIslandId(BuildingInstance b)
    {
        if (b == null) return -1;
        int direct = IslandManager.GetIslandIdAt(b.transform.position);
        if (direct >= 0) return direct;

        // Ships / water structures: find which island their adjacent pier connects to!
        Vector2 access = b.GetNearestWalkableAccessPoint(b.transform.position);
        int accessIsland = IslandManager.GetIslandIdAt(access);
        if (accessIsland >= 0) return accessIsland;

        return BuildingManager.GetPierConnectedIslandId(BuildingManager.ToGrid(access));
    }

    public Villager GetAvailableVillager() => GetAvailableVillager(Vector2.zero, false);

    public Villager GetAvailableVillager(Vector2 nearPos, bool preferSameIsland = true)
    {
        int targetIsland = preferSameIsland ? ResolveEntityIslandId(nearPos) : -1;
        bool useDist = nearPos != Vector2.zero;
        Villager best = null;
        float bestDist = float.MaxValue;

        for (int i = 0; i < activeVillagers.Count; i++)
        {
            Villager v = activeVillagers[i];
            if (v == null || !v.isLocal || v.role != Villager.Role.Villager || v.IsBusy()) continue;
            if (targetIsland >= 0 && ResolveEntityIslandId(v.transform.position) != targetIsland) continue;

            float d = useDist ? Vector2.Distance(v.transform.position, nearPos) : 0f;
            if (d < bestDist)
            {
                bestDist = d;
                best = v;
            }
        }
        return best;
    }

    public Villager GetAvailableWorker() => GetAvailableWorker(Vector2.zero, false);

    public Villager GetAvailableWorker(Vector2 nearPos, bool preferSameIsland = true)
    {
        int targetIsland = preferSameIsland ? ResolveEntityIslandId(nearPos) : -1;
        bool useDist = nearPos != Vector2.zero;
        Villager best = null;
        float bestDist = float.MaxValue;

        for (int i = 0; i < activeVillagers.Count; i++)
        {
            Villager v = activeVillagers[i];
            if (v == null || !v.isLocal || v.role != Villager.Role.Worker || v.IsBusy()) continue;
            if (targetIsland >= 0 && ResolveEntityIslandId(v.transform.position) != targetIsland) continue;

            float d = useDist ? Vector2.Distance(v.transform.position, nearPos) : 0f;
            if (d < bestDist)
            {
                bestDist = d;
                best = v;
            }
        }
        return best;
    }

    public void NotifyVillagerConverted(Villager v)
    {
        if (v != null && activeVillagers.Remove(v)) ForgetVillager(v);
    }

    private void UpdateFoodAndMood()
    {
        int localPop = 0;
        float moodSum = 0f;
        for (int i = 0; i < activeVillagers.Count; i++)
        {
            Villager v = activeVillagers[i];
            if (v == null || !v.isLocal) continue;
            localPop++;
            moodSum += v.mood;
        }

        globalMood = localPop > 0 ? (moodSum / localPop) : 65f;
        if (localPop <= 0 || Player_UI.Instance == null || ResourceManager.Instance == null)
        {
            cachedFoodMoodEffect = 0f;
            return;
        }

        // Basic food: Wheat (0.18 per person per minute)
        float wheatPerSec = (localPop * 0.18f) / 60f;
        wheatConsumptionAccum += wheatPerSec * Time.deltaTime;
        if (wheatConsumptionAccum >= 1f)
        {
            int toSpend = Mathf.FloorToInt(wheatConsumptionAccum);
            wheatConsumptionAccum -= toSpend;
            int avail = Player_UI.Instance.GetResource("weizen");
            if (avail >= toSpend) ResourceManager.Instance.SpendResource("weizen", toSpend);
            else if (avail > 0) ResourceManager.Instance.SpendResource("weizen", avail);
        }

        int curWheat = Player_UI.Instance.GetResource("weizen");
        int curMeat = Player_UI.Instance.GetResource("fleisch");
        int curFruit = Player_UI.Instance.GetResource("wüstenfrucht");
        bool hadMeat = curMeat > 0;
        bool hadFruit = curFruit > 0;

        // Luxury food consumption (Meat / Fruit) boosts mood!
        float luxuryPerSec = (localPop * 0.10f) / 60f;
        if (hadMeat || hadFruit)
        {
            luxuryConsumptionAccum += luxuryPerSec * Time.deltaTime;
            if (luxuryConsumptionAccum >= 1f)
            {
                int toSpend = Mathf.FloorToInt(luxuryConsumptionAccum);
                luxuryConsumptionAccum -= toSpend;
                if (curMeat >= curFruit && curMeat > 0) ResourceManager.Instance.SpendResource("fleisch", Mathf.Min(toSpend, curMeat));
                else if (curFruit > 0) ResourceManager.Instance.SpendResource("wüstenfrucht", Mathf.Min(toSpend, curFruit));
            }
        }

        float foodEffect = 0f;
        if (curWheat <= 0) foodEffect -= 0.12f;
        else if (curWheat >= localPop) foodEffect += 0.04f;

        if (hadMeat) foodEffect += 0.04f;
        if (hadFruit) foodEffect += 0.03f;

        cachedFoodMoodEffect = foodEffect;
    }

    public float GetFoodMoodEffect() => cachedFoodMoodEffect;

    public void AppendMoodTooltipBreakdown(List<string> lines)
    {
        if (lines == null) return;
        int localPop = GetLocalVillagerCount();
        int totalBeds = GetTotalLocalBeds();

        lines.Add($"Bewohner: {localPop}   |   Schlafplätze: {totalBeds}");
        if (totalBeds < localPop)
            lines.Add($"<color=#F56B6B>Wohnungsmangel! {localPop - totalBeds} Bewohner ohne Bett (-Stimmung nachts)</color>");
        else
            lines.Add("<color=#6FE38B>Alle Bewohner haben einen Schlafplatz</color>");

        if (cachedFoodMoodEffect > 0.005f)
            lines.Add($"<color=#6FE38B>Nahrungsversorgung: +{(cachedFoodMoodEffect * 60f):0.0}/Min</color>");
        else if (cachedFoodMoodEffect < -0.005f)
            lines.Add($"<color=#F56B6B>Nahrungsmangel (Weizen leer!): {(cachedFoodMoodEffect * 60f):0.0}/Min</color>");
    }

    private void UpdateHUD()
    {
        if (Player_UI.Instance == null) return;

        int freeVillagers = 0;
        int freeWorkers = 0;
        int totalLocal = 0;

        for (int i = 0; i < activeVillagers.Count; i++)
        {
            Villager v = activeVillagers[i];
            if (v == null || !v.isLocal) continue;
            totalLocal++;
            if (!v.IsBusy())
            {
                if (v.role == Villager.Role.Worker) freeWorkers++;
                else freeVillagers++;
            }
        }

        Player_UI.Instance.SetResource("dorfbewohner", freeVillagers);
        Player_UI.Instance.SetResource("arbeiter", freeWorkers);
        Player_UI.Instance.SetResource("bevolkerung", totalLocal);
        Player_UI.Instance.SetResource("stimmung", Mathf.RoundToInt(globalMood));
    }

    private void CheckAlerts()
    {
        if (Player_UI.Instance == null || NotificationManager.Instance == null) return;
        int localPop = GetLocalVillagerCount();
        if (localPop <= 0) return;

        int wheat = Player_UI.Instance.GetResource("weizen");
        if (wheat <= 0)
        {
            NotificationManager.Instance.Notify("no_wheat", "Kein Weizen mehr! Baue eine Farm, sonst sinkt die Stimmung.", 20f, NotificationType.Warning);
        }

        int beds = GetTotalLocalBeds();
        if (beds < localPop)
        {
            NotificationManager.Instance.Notify("no_beds", $"Zu wenig Wohnraum ({beds} Betten für {localPop} Bewohner). Baue oder verbessere Häuser!", 25f, NotificationType.Warning);
        }

        if (globalMood < 35f)
        {
            NotificationManager.Instance.Notify("low_mood", $"Stimmung kritisch niedrig ({Mathf.RoundToInt(globalMood)}%)!", 20f, NotificationType.Warning);
        }
    }
}
