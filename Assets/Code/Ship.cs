using UnityEngine;
using System.Collections.Generic;
using Photon.Pun;

/// <summary>
/// Overhauled Trade & Military Ship system.
/// Fixes & Improvements:
/// - Global ActiveShips registry + collision-free netId sync (no spawnOrigin collisions!)
/// - Blocks selecting/loading/sailing until BuildingInstance construction completes
/// - Frees pier occupancy as soon as the ship leaves dock
/// - Unified HP with BuildingInstance (single HP pool, synced damage & sinking!)
/// - Remote ships NEVER steal local villagers as crew
/// - Smart docking/proximity checks when loading and verified land-tile disembarking (never dumps troops in deep ocean!)
/// - Properly cleans up embarked units on sink & reactivates builders on RemoveSlotItem
/// - Military ships (LargeShip / ShipType.Military) fire naval cannons automatically at hostile ships, buildings & shoreline troops!
/// </summary>
public class Ship : MonoBehaviour
{
    public static readonly List<Ship> ActiveShips = new List<Ship>();
    private static readonly Dictionary<int, Ship> shipByNetId = new Dictionary<int, Ship>();

    public static Ship FindByNetId(int id)
    {
        if (id <= 0) return null;
        return shipByNetId.TryGetValue(id, out Ship s) && s != null ? s : null;
    }

    public int netId;
    public int ownerActorNumber = 1;
    public ShipData shipData;
    public int shipLevel = 1;
    public bool isLocal = true;
    public List<ShipSlot> slots = new List<ShipSlot>();

    public float moveSpeed = 2.6f;
    public float rotationSpeed = 160f;
    public int maxHP = 250;
    public int currentHP = 250;

    public Villager assignedCrew;
    public Vector2Int spawnOrigin;
    public Color selectedColor = new Color(0.95f, 0.85f, 0.35f, 1f);
    public bool HasLeftDock { get; private set; }
    public bool autoBoardNearbySoldiers = false;

    public System.Action<Ship> OnShipClicked;
    public System.Action OnCargoChanged;

    private float autoBoardTimer;
    private const float AutoBoardRadius = 7.5f;

    private BuildingInstance buildingInstance;
    private SpriteRenderer spriteRenderer;
    private readonly List<Vector2> currentPath = new List<Vector2>();
    private int currentWaypointIndex;
    private bool isMoving;
    private Vector3 targetPosition;
    private bool isSelected;
    private bool isSinking;

    // Network sync & remote smoothing
    private bool pendingStopSync;
    private Vector2 netTargetPos;
    private float netTargetRot;
    private bool hasNetTransform;

    // Naval combat (for Military ships)
    private float lastCannonFireTime = -10f;
    private const float CannonRange = 16f;
    private const int CannonDamage = 28;
    private const float CannonCooldown = 2.3f;

    // Throttled exploration while sailing
    private Vector2 lastExploredPos;

    private void Awake()
    {
        buildingInstance = GetComponent<BuildingInstance>();
        spriteRenderer = GetComponentInChildren<SpriteRenderer>();
        if (spriteRenderer != null) spriteRenderer.sortingOrder = 22;
    }

    private void OnEnable()
    {
        if (!ActiveShips.Contains(this)) ActiveShips.Add(this);
        if (netId > 0) shipByNetId[netId] = this;
    }

    private void OnDisable()
    {
        ActiveShips.Remove(this);
        if (netId > 0 && shipByNetId.TryGetValue(netId, out Ship cur) && cur == this)
            shipByNetId.Remove(netId);
    }

    private void Start()
    {
        if (buildingInstance == null) buildingInstance = GetComponent<BuildingInstance>();
        if (netId <= 0) netId = buildingInstance != null && buildingInstance.netId > 0 ? buildingInstance.netId : NetEvents.AllocateNetId();
        shipByNetId[netId] = this;

        if (buildingInstance != null)
        {
            ownerActorNumber = buildingInstance.ownerActorNumber;
            isLocal = buildingInstance.isLocal;
            maxHP = buildingInstance.maxHP;
            currentHP = buildingInstance.currentHP;
        }

        if (slots.Count == 0) SyncFromData();
        lastExploredPos = transform.position;
        netTargetPos = transform.position;
        netTargetRot = transform.rotation.eulerAngles.z;

        // ONLY assign local crew to local ships (fixes remote ships stealing local villagers!)
        if (isLocal && assignedCrew == null)
        {
            AssignFirstAvailableVillager();
        }
    }

    private void OnDestroy()
    {
        ReleaseCrew();
        CleanupEmbarkedUnitsOnDestroy();
        if (ShipCargoUI.Instance != null) ShipCargoUI.Instance.NotifyShipDestroyed(this);
    }

    public bool IsConstructed() => buildingInstance == null || buildingInstance.IsConstructed();

    public void SyncFromData()
    {
        if (shipData != null)
        {
            shipLevel = shipData.level;
            moveSpeed = Mathf.Max(1.8f, shipData.moveSpeed);
            rotationSpeed = Mathf.Max(90f, shipData.rotationSpeed);
        }

        if (buildingInstance != null && buildingInstance.data != null && buildingInstance.data.maxHP > 0)
        {
            maxHP = buildingInstance.data.maxHP;
            currentHP = Mathf.Clamp(currentHP <= 0 ? maxHP : currentHP, 1, maxHP);
        }

        int desiredSlots = shipData != null ? shipData.GetSlotCount() : (shipLevel == 1 ? 8 : shipLevel == 2 ? 16 : 30);
        while (slots.Count < desiredSlots) slots.Add(new ShipSlot());
        while (slots.Count > desiredSlots) slots.RemoveAt(slots.Count - 1);
    }

    private void Update()
    {
        if (isSinking) return;

        // Keep HP mirrored with BuildingInstance
        if (buildingInstance != null)
        {
            maxHP = buildingInstance.maxHP;
            currentHP = buildingInstance.currentHP;
        }

        if (!isLocal)
        {
            if (hasNetTransform)
            {
                Vector3 cur = transform.position;
                Vector2 next = Vector2.Lerp(cur, netTargetPos, Mathf.Min(1f, Time.deltaTime * 10f));
                transform.position = new Vector3(next.x, next.y, cur.z);
                float nextRot = Mathf.LerpAngle(transform.rotation.eulerAngles.z, netTargetRot, Mathf.Min(1f, Time.deltaTime * 10f));
                transform.rotation = Quaternion.Euler(0f, 0f, nextRot);
            }
            return;
        }

        if (!IsConstructed()) return;

        if (assignedCrew == null) AssignFirstAvailableVillager();

        if (isMoving)
        {
            UpdateSailingMovement();
        }
        else if (autoBoardNearbySoldiers && HasFreeSlot())
        {
            autoBoardTimer -= Time.deltaTime;
            if (autoBoardTimer <= 0f)
            {
                autoBoardTimer = 0.35f;
                AutoBoardNearbySoldiersTick();
            }
        }

        if (IsMilitaryShip())
        {
            UpdateNavalCombat();
        }
    }

    // ── Sailing & Full-Map Water Pathfinding ─────────────────────────────────

    public void MoveTo(Vector3 destination)
    {
        if (!isLocal || !IsConstructed())
        {
            NotificationManager.Instance?.Notify("ship_not_ready", "Schiff ist noch im Bau!", 2.5f, NotificationType.Warning);
            return;
        }

        if (!HasCrew())
        {
            AssignFirstAvailableVillager();
            if (!HasCrew())
            {
                NotificationManager.Instance?.Notify("ship_no_crew", "Kein freier Bewohner als Besatzung verfügbar!", 3f, NotificationType.Warning);
                return;
            }
        }

        Vector2Int destGrid = BuildingManager.ToGrid(destination);
        if (IslandManager.IsLand(destGrid))
        {
            destGrid = BuildingManager.FindNearestWaterCell(destGrid, 40);
            destination = new Vector3(destGrid.x, destGrid.y, destination.z);
        }

        List<Vector2> path = BuildingManager.FindWaterPath(transform.position, destination, 60000);
        if (path == null || path.Count == 0)
        {
            NotificationManager.Instance?.Notify("ship_no_path", "Kein freier Seeweg zu diesem Ziel gefunden.", 3f, NotificationType.Warning);
            return;
        }

        // Free initial dock footprint on first sail!
        if (!HasLeftDock && buildingInstance != null)
        {
            HasLeftDock = true;
            BuildingManager.UnregisterOccupancy(transform.position, buildingInstance.FootprintWidth, buildingInstance.FootprintHeight);
        }

        currentPath.Clear();
        currentPath.AddRange(path);
        currentWaypointIndex = 0;
        targetPosition = new Vector3(destination.x, destination.y, transform.position.z);
        isMoving = true;
    }

    public void StopMovementCommand()
    {
        isMoving = false;
        currentPath.Clear();
        pendingStopSync = true;
    }

    private void UpdateSailingMovement()
    {
        if (currentPath.Count == 0 || currentWaypointIndex >= currentPath.Count)
        {
            StopMovementCommand();
            return;
        }

        Vector2 wp = currentPath[currentWaypointIndex];
        Vector2 pos = transform.position;

        // If a pier (Steg) was newly built right across our path, reroute cleanly around it!
        if (!BuildingManager.IsNavigableWater(wp))
        {
            List<Vector2> reroute = BuildingManager.FindWaterPath(pos, targetPosition);
            if (reroute != null && reroute.Count > 0)
            {
                currentPath.Clear();
                currentPath.AddRange(reroute);
                currentWaypointIndex = 0;
                wp = currentPath[0];
            }
            else
            {
                StopMovementCommand();
                return;
            }
        }

        Vector2 dir = wp - pos;
        float dist = dir.magnitude;

        if (dist <= 0.2f)
        {
            currentWaypointIndex++;
            if (currentWaypointIndex >= currentPath.Count)
            {
                StopMovementCommand();
            }
            return;
        }

        float desiredAngle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f;
        float curAngle = transform.rotation.eulerAngles.z;
        float newAngle = Mathf.MoveTowardsAngle(curAngle, desiredAngle, rotationSpeed * Time.deltaTime);
        transform.rotation = Quaternion.Euler(0f, 0f, newAngle);

        Vector2 nextPos = Vector2.MoveTowards(pos, wp, moveSpeed * Time.deltaTime);
        transform.position = new Vector3(nextPos.x, nextPos.y, transform.position.z);

        // Throttled exploration while sailing (every 3 units moved -> zero per-frame Fog rebuild lag!)
        if (Vector2.Distance(nextPos, lastExploredPos) >= 3.0f)
        {
            lastExploredPos = nextPos;
            FogProjector.RegisterExploration(nextPos, 16f);
        }
    }

    internal void CollectMovement(MovementBatch moving, MovementBatch stopped)
    {
        if (!isLocal || isSinking || netId <= 0 || (!isMoving && !pendingStopSync)) return;
        MovementBatch batch = isMoving ? moving : stopped;
        batch.Add(netId, transform.position, transform.rotation.eulerAngles.z);
        pendingStopSync = false;
    }

    public void ApplyNetworkTransform(Vector2 pos, float rotZ)
    {
        netTargetPos = pos;
        netTargetRot = rotZ;
        hasNetTransform = true;
    }

    // ── Naval Combat (Military Ships) ────────────────────────────────────────

    private void UpdateNavalCombat()
    {
        if (Time.time < lastCannonFireTime + CannonCooldown) return;

        // 1. Hostile Ships
        Ship bestShip = null;
        float bestDist = float.MaxValue;
        for (int i = 0; i < ActiveShips.Count; i++)
        {
            Ship other = ActiveShips[i];
            if (other == null || other == this || other.ownerActorNumber == ownerActorNumber || other.currentHP <= 0) continue;
            float d = Vector2.Distance(transform.position, other.transform.position);
            if (d <= CannonRange && d < bestDist) { bestDist = d; bestShip = other; }
        }

        if (bestShip != null)
        {
            lastCannonFireTime = Time.time;
            FireCannonAt(bestShip.transform.position, bestShip.transform, () =>
            {
                if (bestShip != null && bestShip.currentHP > 0) bestShip.TakeDamage(CannonDamage, ownerActorNumber);
            });
            return;
        }

        // 2. Hostile Shoreline Soldiers
        Soldier bestSol = null;
        bestDist = float.MaxValue;
        for (int i = 0; i < Soldier.ActiveSoldiers.Count; i++)
        {
            Soldier s = Soldier.ActiveSoldiers[i];
            if (s == null || s.IsDead || s.ownerActorNumber == ownerActorNumber) continue;
            float d = Vector2.Distance(transform.position, s.Position2D);
            if (d <= CannonRange && d < bestDist) { bestDist = d; bestSol = s; }
        }

        if (bestSol != null)
        {
            lastCannonFireTime = Time.time;
            FireCannonAt(bestSol.transform.position, bestSol.transform, () =>
            {
                if (bestSol != null && !bestSol.IsDead) bestSol.TakeDamage(CannonDamage, ownerActorNumber);
            });
            return;
        }

        // 3. Hostile Coastal Buildings
        BuildingInstance bestBld = null;
        bestDist = float.MaxValue;
        for (int i = 0; i < BuildingInstance.AllBuildings.Count; i++)
        {
            BuildingInstance b = BuildingInstance.AllBuildings[i];
            if (b == null || b.ownerActorNumber == ownerActorNumber || b.currentHP <= 0 || b.GetComponent<Ship>() != null) continue;
            float d = b.DistanceToFootprint(transform.position);
            if (d <= CannonRange && d < bestDist) { bestDist = d; bestBld = b; }
        }

        if (bestBld != null)
        {
            lastCannonFireTime = Time.time;
            Vector2 edge = bestBld.GetClosestPointOnFootprint(transform.position);
            FireCannonAt(edge, null, () =>
            {
                if (bestBld != null && bestBld.currentHP > 0) bestBld.TakeDamage(CannonDamage, ownerActorNumber);
            });
        }
    }

    private void FireCannonAt(Vector3 targetPos, Transform tracked, System.Action onHit)
    {
        Vector3 from = transform.position;
        ArrowProjectile.SpawnWithImpact(from, targetPos, tracked, onHit, isCannon: true);
        AudioManager.Instance?.PlayCannonSound(from);

        if (PhotonNetwork.InRoom)
        {
            NetEvents.RaiseUnreliable(NetEvents.ShipAttackVfx, new object[] { from.x, from.y, targetPos.x, targetPos.y, true });
        }
    }

    // ── Crew & Cargo Management ──────────────────────────────────────────────

    public void AssignFirstAvailableVillager()
    {
        if (!isLocal || assignedCrew != null || VillagerManager.Instance == null) return;
        Villager v = VillagerManager.Instance.GetAvailableVillager(transform.position, false);
        if (v != null) AssignCrew(v);
    }

    public bool HasCrew() => assignedCrew != null;

    public void AssignCrew(Villager v)
    {
        if (v == null) return;
        assignedCrew = v;
        v.AssignToShip(this);
        v.gameObject.SetActive(false); // Crew boards the ship safely!
    }

    public void ReleaseCrew()
    {
        if (assignedCrew == null) return;
        Villager v = assignedCrew;
        assignedCrew = null;
        v.ReleaseFromShip();
        if (v != null && v.gameObject != null)
        {
            Vector2 dropPos = FindNearestLandTile(14);
            if (!IslandManager.IsLand(dropPos))
            {
                // Ship sank in deep ocean -> return rescued crew to nearest local warehouse (never strand in water!)
                Warehouse homeWh = WarehouseManager.Instance != null
                    ? WarehouseManager.Instance.GetNearestLocalWarehouse(transform.position)
                    : null;
                if (homeWh != null)
                {
                    dropPos = (Vector2)homeWh.transform.position + new Vector2(2f, -2f);
                }
                else
                {
                    if (isLocal && PhotonNetwork.InRoom)
                        NetEvents.RaiseReliable(NetEvents.VillagerDestroy, new object[] { v.netId });
                    Destroy(v.gameObject);
                    return;
                }
            }
            v.transform.position = new Vector3(dropPos.x, dropPos.y, -0.22f);
            v.gameObject.SetActive(true);
        }
    }

    public int GetSlotCount() => slots.Count;
    public int GetUsedSlotCount() { int c = 0; foreach (var s in slots) if (!s.IsEmpty) c++; return c; }
    public int GetFreeSlotCount() => Mathf.Max(0, slots.Count - GetUsedSlotCount());
    public bool HasFreeSlot() => GetFreeSlotCount() > 0;
    public int GetCargoCount() { int t = 0; foreach (var s in slots) if (!s.IsEmpty) t += s.content == ShipSlot.SlotContent.Material ? s.amount : 1; return t; }
    public int GetCargoCapacity() => slots.Count * 16;
    public int GetFreeCargoSpace() => GetFreeSlotCount() * 16;

    /// <summary>
    /// Counts BOTH empty slots AND remaining room inside partial stacks of the same material!
    /// </summary>
    public int GetFreeCargoSpaceFor(string resourceId)
    {
        int space = GetFreeSlotCount() * 16;
        if (!string.IsNullOrEmpty(resourceId))
        {
            for (int i = 0; i < slots.Count; i++)
            {
                ShipSlot s = slots[i];
                if (s.content == ShipSlot.SlotContent.Material && s.resourceId == resourceId && s.amount < 16)
                    space += (16 - s.amount);
            }
        }
        return space;
    }

    public bool CanAddCargo() => HasFreeSlot();
    public List<ShipSlot> GetAllSlots() => slots;

    public Dictionary<string, int> GetAllCargoGrouped()
    {
        var dict = new Dictionary<string, int>();
        foreach (var s in slots)
        {
            if (s.content == ShipSlot.SlotContent.Material && !string.IsNullOrEmpty(s.resourceId))
            {
                dict[s.resourceId] = dict.TryGetValue(s.resourceId, out int cur) ? cur + s.amount : s.amount;
            }
        }
        return dict;
    }

    public Dictionary<string, int> GetAllCargo() => GetAllCargoGrouped();

    public bool TryLoadMaterial(string resourceId, int amount) => LoadMaterialUpTo(resourceId, amount) > 0;

    public int LoadMaterialUpTo(string resourceId, int amount)
    {
        if (!isLocal || !IsConstructed() || string.IsNullOrEmpty(resourceId) || amount <= 0) return 0;

        int remaining = amount;
        foreach (var s in slots)
        {
            if (remaining <= 0) break;
            if (s.content == ShipSlot.SlotContent.Material && s.resourceId == resourceId && s.amount < 16)
            {
                int add = Mathf.Min(remaining, 16 - s.amount);
                s.amount += add;
                remaining -= add;
            }
        }

        foreach (var s in slots)
        {
            if (remaining <= 0) break;
            if (s.IsEmpty)
            {
                int add = Mathf.Min(remaining, 16);
                s.content = ShipSlot.SlotContent.Material;
                s.resourceId = resourceId;
                s.amount = add;
                remaining -= add;
            }
        }

        int loaded = amount - remaining;
        if (loaded > 0)
        {
            AudioManager.Instance?.PlayCargoSound(transform.position);
            OnCargoChanged?.Invoke();
        }
        return loaded;
    }

    public bool TryLoadBuilder()
    {
        if (!isLocal || !IsConstructed() || !HasFreeSlot() || VillagerManager.Instance == null) return false;
        if (!IsNearFriendlyCoastOrPier())
        {
            NotificationManager.Instance?.Notify("ship_dock", "Schiff muss nahe einer eigenen Küste/Steg liegen, um Einheiten zu laden!", 3f, NotificationType.Warning);
            return false;
        }

        Villager worker = VillagerManager.Instance.GetAvailableWorker(transform.position, false);
        if (worker == null || Vector2.Distance(worker.transform.position, transform.position) > 35f)
        {
            NotificationManager.Instance?.Notify("ship_no_worker", "Kein freier Bauarbeiter in der Nähe!", 3f, NotificationType.Warning);
            return false;
        }

        ShipSlot slot = slots.Find(s => s.IsEmpty);
        if (slot == null) return false;

        worker.AssignToShip(this);
        worker.gameObject.SetActive(false);

        slot.content = ShipSlot.SlotContent.Builder;
        slot.villager = worker;
        slot.amount = 1;
        AudioManager.Instance?.PlayCargoSound(transform.position);
        OnCargoChanged?.Invoke();
        return true;
    }

    public bool TryLoadSoldier(SoldierType type)
    {
        if (!isLocal || !IsConstructed() || !HasFreeSlot()) return false;
        if (!IsNearFriendlyCoastOrPier())
        {
            NotificationManager.Instance?.Notify("ship_dock", "Schiff muss nahe einer Küste/Steg liegen, um Soldaten zu laden!", 3f, NotificationType.Warning);
            return false;
        }

        Soldier best = null;
        float bestDist = 35f;
        for (int i = 0; i < Soldier.ActiveSoldiers.Count; i++)
        {
            Soldier s = Soldier.ActiveSoldiers[i];
            if (s == null || s.IsDead || !s.IsOwnedByLocalPlayer || s.soldierType != type || !s.gameObject.activeInHierarchy) continue;
            float d = Vector2.Distance(s.Position2D, transform.position);
            if (d < bestDist) { bestDist = d; best = s; }
        }

        if (best == null)
        {
            NotificationManager.Instance?.Notify("ship_no_sol", $"Kein {Soldier.GetGermanTypeName(type)} in Reichweite des Schiffs!", 3f, NotificationType.Warning);
            return false;
        }

        return TryBoardSpecificSoldier(best);
    }

    /// <summary>
    /// Boards one specific friendly alive soldier into the first free cargo slot.
    /// </summary>
    public bool TryBoardSpecificSoldier(Soldier soldier)
    {
        if (!isLocal || !IsConstructed() || !HasFreeSlot()) return false;
        if (soldier == null || soldier.IsDead || !soldier.IsOwnedByLocalPlayer || !soldier.gameObject.activeInHierarchy) return false;

        ShipSlot slot = slots.Find(s => s.IsEmpty);
        if (slot == null) return false;

        SelectionManager.Instance?.NotifySoldierDestroyed(soldier);
        soldier.StopOrders();
        soldier.gameObject.SetActive(false);

        if (PhotonNetwork.InRoom)
        {
            NetEvents.RaiseReliable(NetEvents.SoldierEmbarked, new object[] { soldier.netId, true });
        }

        slot.content = ShipSlot.SlotContent.Soldier;
        slot.soldierType = soldier.soldierType;
        slot.loadedSoldierRef = soldier;
        slot.amount = 1;
        AudioManager.Instance?.PlayCargoSound(transform.position);
        OnCargoChanged?.Invoke();
        return true;
    }

    /// <summary>
    /// Immediately loads ALL nearby friendly soldiers within maxRadius into free cargo slots!
    /// </summary>
    public int LoadAllNearbySoldiers(float maxRadius = 26f, bool silentIfEmpty = false)
    {
        if (!isLocal || !IsConstructed() || !HasFreeSlot()) return 0;
        if (!IsNearFriendlyCoastOrPier())
        {
            if (!silentIfEmpty)
                NotificationManager.Instance?.Notify("ship_dock", "Schiff muss nahe einer Küste/Steg liegen, um Soldaten zu laden!", 3f, NotificationType.Warning);
            return 0;
        }

        List<Soldier> nearby = new List<Soldier>();
        for (int i = 0; i < Soldier.ActiveSoldiers.Count; i++)
        {
            Soldier s = Soldier.ActiveSoldiers[i];
            if (s == null || s.IsDead || !s.IsOwnedByLocalPlayer || !s.gameObject.activeInHierarchy) continue;
            if (Vector2.Distance(s.Position2D, transform.position) <= maxRadius)
            {
                nearby.Add(s);
            }
        }

        Vector2 shipPos = transform.position;
        nearby.Sort((a, b) =>
            Vector2.SqrMagnitude(a.Position2D - shipPos).CompareTo(Vector2.SqrMagnitude(b.Position2D - shipPos)));

        int loaded = 0;
        for (int i = 0; i < nearby.Count && HasFreeSlot(); i++)
        {
            if (TryBoardSpecificSoldier(nearby[i])) loaded++;
        }

        if (loaded > 0)
        {
            FloatingCombatText.Spawn(transform.position + Vector3.up * 0.9f, $"+{loaded} An Bord!", UITheme.TextGold);
            if (!silentIfEmpty)
                NotificationManager.Instance?.Notify("ship_auto_load", $"{loaded} Soldat(en) eingeschifft!", 2.5f, NotificationType.Success);
        }
        else if (!silentIfEmpty)
        {
            NotificationManager.Instance?.Notify("ship_no_sol", "Keine eigenen Soldaten in der Nähe des Schiffs!", 2.5f, NotificationType.Warning);
        }

        return loaded;
    }

    private void AutoBoardNearbySoldiersTick()
    {
        if (!IsNearFriendlyCoastOrPier()) return;

        int loaded = 0;
        for (int i = Soldier.ActiveSoldiers.Count - 1; i >= 0 && HasFreeSlot(); i--)
        {
            Soldier s = Soldier.ActiveSoldiers[i];
            if (s == null || s.IsDead || !s.IsOwnedByLocalPlayer || !s.gameObject.activeInHierarchy) continue;
            if (Vector2.Distance(s.Position2D, transform.position) <= AutoBoardRadius)
            {
                if (TryBoardSpecificSoldier(s)) loaded++;
            }
        }

        if (loaded > 0)
        {
            FloatingCombatText.Spawn(transform.position + Vector3.up * 0.9f, $"+{loaded} An Bord!", UITheme.TextGold);
        }
    }

    public void UnloadAllToIsland()
    {
        if (!isLocal) return;

        Vector2 landPos = FindNearestLandTile(12);
        if (!IslandManager.IsLand(landPos))
        {
            NotificationManager.Instance?.Notify("ship_no_land", "Kein Land in Reichweite zum Ausladen! Fahre näher an eine Küste.", 3f, NotificationType.Warning);
            AudioManager.Instance?.PlayErrorSound();
            return;
        }

        int unloadedItems = 0;
        for (int i = 0; i < slots.Count; i++)
        {
            ShipSlot slot = slots[i];
            if (slot.IsEmpty) continue;

            if (slot.content == ShipSlot.SlotContent.Material)
            {
                ResourceManager.Instance?.AddResource(slot.resourceId, slot.amount);
                unloadedItems++;
            }
            else if (slot.content == ShipSlot.SlotContent.Builder)
            {
                Vector2 spawnP = FindSafeLandAround(landPos, 3);
                if (slot.villager != null)
                {
                    slot.villager.ReleaseFromShip();
                    slot.villager.transform.position = new Vector3(spawnP.x, spawnP.y, -0.22f);
                    slot.villager.gameObject.SetActive(true);
                }
                else
                {
                    VillagerManager.Instance?.SpawnVillagerAt(spawnP, Villager.Role.Worker, true);
                }
                unloadedItems++;
            }
            else if (slot.content == ShipSlot.SlotContent.Soldier)
            {
                Vector2 spawnP = FindSafeLandAround(landPos, 4);
                if (slot.loadedSoldierRef != null)
                {
                    slot.loadedSoldierRef.transform.position = new Vector3(spawnP.x, spawnP.y, -0.24f);
                    slot.loadedSoldierRef.gameObject.SetActive(true);
                    if (PhotonNetwork.InRoom)
                    {
                        NetEvents.RaiseReliable(NetEvents.SoldierEmbarked, new object[] { slot.loadedSoldierRef.netId, false });
                        NetEvents.RaiseReliable(NetEvents.SoldierMove, new object[] { slot.loadedSoldierRef.netId, spawnP.x, spawnP.y });
                    }
                }
                else if (GameManager.Instance != null)
                {
                    int newId = NetEvents.AllocateNetId();
                    GameManager.Instance.SpawnSoldierFromNetwork(newId, slot.soldierType, WeaponMaterial.Stone, ownerActorNumber, new Vector3(spawnP.x, spawnP.y, 0f));
                    if (PhotonNetwork.InRoom)
                    {
                        NetEvents.RaiseReliable(NetEvents.SoldierSpawn, new object[] { newId, (int)slot.soldierType, (int)WeaponMaterial.Stone, ownerActorNumber, spawnP.x, spawnP.y });
                    }
                }
                unloadedItems++;
            }

            slot.Clear();
        }

        if (unloadedItems > 0)
        {
            NotificationManager.Instance?.Notify("ship_unloaded", $"Ladung sicher an Land gebracht ({unloadedItems} Slots).", 3f, NotificationType.Success);
            AudioManager.Instance?.PlayCargoSound(transform.position);
            OnCargoChanged?.Invoke();
        }
    }

    public bool RemoveSlotItem(int slotIndex)
    {
        if (!isLocal || slotIndex < 0 || slotIndex >= slots.Count) return false;
        ShipSlot slot = slots[slotIndex];
        if (slot.IsEmpty) return false;

        if (slot.content == ShipSlot.SlotContent.Material)
        {
            ResourceManager.Instance?.AddResource(slot.resourceId, slot.amount);
        }
        else if (slot.content == ShipSlot.SlotContent.Builder)
        {
            Vector2 landPos = FindNearestLandTile(14);
            if (!IslandManager.IsLand(landPos)) return false;
            if (slot.villager != null)
            {
                slot.villager.ReleaseFromShip();
                slot.villager.transform.position = new Vector3(landPos.x, landPos.y, -0.22f);
                slot.villager.gameObject.SetActive(true);
            }
        }
        else if (slot.content == ShipSlot.SlotContent.Soldier)
        {
            Vector2 landPos = FindNearestLandTile(14);
            if (!IslandManager.IsLand(landPos)) return false;
            if (slot.loadedSoldierRef != null)
            {
                slot.loadedSoldierRef.transform.position = new Vector3(landPos.x, landPos.y, -0.24f);
                slot.loadedSoldierRef.gameObject.SetActive(true);
                if (PhotonNetwork.InRoom)
                {
                    NetEvents.RaiseReliable(NetEvents.SoldierEmbarked, new object[] { slot.loadedSoldierRef.netId, false });
                    NetEvents.RaiseReliable(NetEvents.SoldierMove, new object[] { slot.loadedSoldierRef.netId, landPos.x, landPos.y });
                }
            }
        }

        slot.Clear();
        AudioManager.Instance?.PlayCargoSound(transform.position);
        OnCargoChanged?.Invoke();
        return true;
    }

    public void UnloadToWarehouse(Warehouse wh) => UnloadAllToIsland();

    public bool LoadFromWarehouse(Warehouse wh, string resourceId, int amount)
    {
        if (wh == null || !wh.isLocal) return false;
        return wh.LoadShip(this, resourceId, amount);
    }

    public void ClearCargo()
    {
        foreach (var s in slots) s.Clear();
        OnCargoChanged?.Invoke();
    }

    private void CleanupEmbarkedUnitsOnDestroy()
    {
        for (int i = 0; i < slots.Count; i++)
        {
            ShipSlot s = slots[i];
            if (s == null || s.IsEmpty) continue;
            if (s.content == ShipSlot.SlotContent.Builder && s.villager != null)
            {
                if (isLocal && PhotonNetwork.InRoom)
                    NetEvents.RaiseReliable(NetEvents.VillagerDestroy, new object[] { s.villager.netId });
                Destroy(s.villager.gameObject);
            }
            else if (s.content == ShipSlot.SlotContent.Soldier && s.loadedSoldierRef != null)
            {
                if (isLocal)
                {
                    Player_UI.Instance?.AddResource("soldaten", -1);
                    if (PhotonNetwork.InRoom)
                        NetEvents.RaiseReliable(NetEvents.SoldierDeath, new object[] { s.loadedSoldierRef.netId });
                }
                Destroy(s.loadedSoldierRef.gameObject);
            }
            s.Clear();
        }
    }

    private bool IsNearFriendlyCoastOrPier()
    {
        Vector2Int center = BuildingManager.ToGrid(transform.position);
        for (int r = 1; r <= 12; r++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    if (Mathf.Abs(dx) != r && Mathf.Abs(dy) != r) continue;
                    Vector2Int g = center + new Vector2Int(dx, dy);
                    if (BuildingManager.IsStegAt(g) || IslandManager.IsLand(g)) return true;
                }
            }
        }
        return false;
    }

    private Vector2 FindNearestLandTile(int maxRadius)
    {
        Vector2Int center = BuildingManager.ToGrid(transform.position);
        for (int r = 1; r <= maxRadius; r++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    if (Mathf.Abs(dx) != r && Mathf.Abs(dy) != r) continue;
                    Vector2Int g = center + new Vector2Int(dx, dy);
                    if (IslandManager.IsLand(g) && !BuildingManager.IsOccupied(g)) return g;
                }
            }
        }
        return transform.position;
    }

    private Vector2 FindSafeLandAround(Vector2 origin, int radius)
    {
        Vector2Int c = BuildingManager.ToGrid(origin);
        for (int r = 0; r <= radius; r++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    Vector2Int g = c + new Vector2Int(dx, dy);
                    if (IslandManager.IsLand(g) && !BuildingManager.IsOccupied(g)) return g;
                }
            }
        }
        return origin;
    }

    // ── Damage & Destruction (Unified with BuildingInstance + Photon Sync) ───

    public void TakeDamage(int damage) => TakeDamage(damage, -1);

    public void TakeDamage(int damage, int attackerActor)
    {
        if (isSinking || damage <= 0) return;

        currentHP = Mathf.Max(0, currentHP - damage);
        if (buildingInstance != null)
        {
            buildingInstance.currentHP = currentHP;
            buildingInstance.UpdateHealthBar();
        }

        FloatingCombatText.Spawn(transform.position + Vector3.up * 0.7f, $"-{damage}", UITheme.TextNegative);

        if (PhotonNetwork.InRoom)
        {
            NetEvents.RaiseReliable(NetEvents.ShipDamage, new object[] { netId, damage });
        }

        if (currentHP <= 0)
        {
            Sink(broadcast: true);
        }
    }

    public void ApplyNetworkDamage(int damage)
    {
        if (isSinking || damage <= 0) return;
        currentHP = Mathf.Max(0, currentHP - damage);
        if (buildingInstance != null)
        {
            buildingInstance.currentHP = currentHP;
            buildingInstance.UpdateHealthBar();
        }
        FloatingCombatText.Spawn(transform.position + Vector3.up * 0.7f, $"-{damage}", UITheme.TextNegative);
        if (currentHP <= 0) Sink(broadcast: false);
    }

    public void ApplyNetworkDestroy()
    {
        Sink(broadcast: false);
    }

    private void Sink(bool broadcast)
    {
        if (isSinking) return;
        isSinking = true;

        if (isLocal)
        {
            NotificationManager.Instance?.Notify("ship_sunk", $"{GetShipName()} wurde versenkt!", 5f, NotificationType.Combat);
        }

        AudioManager.Instance?.PlayDemolishSound(transform.position);

        if (broadcast && PhotonNetwork.InRoom)
        {
            NetEvents.RaiseReliable(NetEvents.ShipDestroy, new object[] { netId });
        }

        Destroy(gameObject);
    }

    public void SetSelected(bool sel)
    {
        isSelected = sel;
    }

    public bool IsMoving() => isMoving;
    public Vector3 GetTargetPosition() => targetPosition;
    public bool IsSelected() => isSelected;
    public string GetShipName() => shipData != null ? shipData.shipName : $"Schiff (St. {shipLevel})";
    public ShipType GetShipType() => shipData != null ? shipData.shipType : (shipLevel >= 3 ? ShipType.Military : ShipType.Trade);
    public bool IsTradeShip() => GetShipType() == ShipType.Trade;
    public bool IsMilitaryShip() => GetShipType() == ShipType.Military;
}
