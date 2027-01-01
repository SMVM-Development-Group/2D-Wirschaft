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
    public static float RevealRadius(int level) => (level >= 3 ? 12f : level == 2 ? 10f : 9f) * 2.55f;
    public bool isLocal = true;
    /// <summary>True for locally-simulated AI opponent warships (Solo Island Warlord).</summary>
    public bool isLocalAI;
    public List<ShipSlot> slots = new List<ShipSlot>();

    public float moveSpeed = 2.6f;
    public float rotationSpeed = 160f;
    public int maxHP = 250;
    public int currentHP = 250;

    public Villager assignedCrew;
    public Vector2Int spawnOrigin;
    public Color selectedColor = new Color(0.95f, 0.85f, 0.35f, 1f);
    public bool HasLeftDock { get; internal set; }
    public bool autoBoardNearbySoldiers = false;

    public System.Action<Ship> OnShipClicked;
    public System.Action OnCargoChanged;

    private float autoBoardTimer;
    private const float AutoBoardRadius = 7.5f;

    private BuildingInstance buildingInstance;
    internal BuildingInstance Building => buildingInstance;
    private SpriteRenderer spriteRenderer;
    private readonly List<Vector2> currentPath = new List<Vector2>();
    private int currentWaypointIndex;
    private bool isMoving;
    private Vector3 targetPosition;
    private bool isSelected;
    private bool isSinking;
    internal float SinkProgress { get; private set; }
    internal bool Underway => isMoving || (!isLocal && hasNetTransform && Vector2.Distance(transform.position,netTargetPos)>.05f);

    // Network sync & remote smoothing
    private bool pendingStopSync;
    private Vector2 netTargetPos;
    private float netTargetRot;
    private bool hasNetTransform;

    // Naval combat (for Military ships)
    private float lastCannonFireTime = -10f;
    private const float CannonRangeValue = 16f;
    internal const int CannonDamageValue = 28;
    private const float CannonCooldown = 2.3f;
    public int CannonDamage => CannonDamageValue;
    public float CannonRange => CannonRangeValue;

    // Wake, selection ring & route visuals
    private float wakeTimer;
    private LineRenderer cannonRangeLine;
    private LineRenderer routeLine;
    private Material overlayLineMat;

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
        if (IsExploring) StopMovementCommand();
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

        // ONLY assign local crew once the ship has finished construction!
        if (LocalSave.Pending == null && isLocal && IsConstructed() && assignedCrew == null)
        {
            AssignFirstAvailableVillager();
        }
    }

    private void OnDestroy()
    {
        if (overlayLineMat != null) Destroy(overlayLineMat);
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

        if (!isLocal && !isLocalAI)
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

        if (LocalSave.Pending == null && isLocal && assignedCrew == null) AssignFirstAvailableVillager();

        if (IsExploring)
        {
            if (!isLocal || !HasCrew()) StopMovementCommand();
            else if (!isMoving) SearchUnexploredWater();
        }

        if (isMoving)
        {
            UpdateSailingMovement();
        }
        else if (isLocal && autoBoardNearbySoldiers && HasFreeSlot())
        {
            autoBoardTimer -= Time.deltaTime;
            if (autoBoardTimer <= 0f)
            {
                autoBoardTimer = 0.35f;
                AutoBoardNearbySoldiersTick();
            }
        }

        if (isLocal)
        {
            OceanTreasureSystem.CheckShipPickup(this);
        }

        if (IsMilitaryShip())
        {
            UpdateNavalCombat();
        }

        if (isLocal) UpdateRepair();
        if (isLocal) UpdateSelectedOverlays();
    }

    // ── Sailing & Full-Map Water Pathfinding ─────────────────────────────────

    public void MoveTo(Vector3 destination)
    {
        if ((!isLocal && !isLocalAI) || !IsConstructed())
        {
            if (isLocal) NotificationManager.Instance?.Notify("ship_not_ready", "Schiff ist noch im Bau!", 2.5f, NotificationType.Warning);
            return;
        }

        if (isLocal && !HasCrew())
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

        pierTarget = null;
        CancelExploration();
        StartRoute(path, destination);
    }

    private void StartRoute(List<Vector2> path, Vector3 destination)
    {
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
        CancelRepair();
        isMoving = true;
    }

    public void StopMovementCommand()
    {
        pierTarget = null;
        CancelExploration();
        EndRoute();
    }

    private void EndRoute()
    {
        isMoving = false;
        currentPath.Clear();
        pendingStopSync = true;
    }

    public bool IsExploring { get; private set; }

    // Share one search buffer across the fleet. Only the ship planning a route
    // needs it, and even a fully explored map is scanned in bounded slices.
    private static Ship planner;
    private static readonly Queue<Vector2Int> frontier = new Queue<Vector2Int>();
    private static readonly List<Vector2> route = new List<Vector2>();
    private static readonly Vector2Int[] directions =
        { Vector2Int.right, Vector2Int.up, Vector2Int.left, Vector2Int.down };
    private static byte[,] parents;
    private int preferredDirection;

    public void ToggleExploration()
    {
        if (IsExploring) { StopMovementCommand(); return; }
        if (!isLocal || isLocalAI || isSinking || !IsConstructed() || !HasCrew()) return;
        StopMovementCommand();
        CancelRepair();
        IsExploring = true;
        preferredDirection = netId & 3;
    }

    private void CancelExploration()
    {
        IsExploring = false;
        if (planner == this) planner = null;
    }

    private void SearchUnexploredWater()
    {
        if (planner != null && planner != this) return;
        int bound = BuildingManager.MapCellLimit;
        int size = 2 * bound + 1;
        if (planner == null)
        {
            planner = this;
            frontier.Clear();
            if (parents == null || parents.GetLength(0) != size) parents = new byte[size, size];
            else System.Array.Clear(parents, 0, parents.Length);

            Vector2Int start = BuildingManager.ToGrid(transform.position);
            FogProjector.RegisterExploration(start, SightRadius());
            if (Mathf.Abs(start.x) <= bound && Mathf.Abs(start.y) <= bound)
            {
                parents[start.x + bound, start.y + bound] = 5;
                frontier.Enqueue(start);
            }
        }

        // Cardinal steps cannot cut across pier or island corners. Store the
        // incoming direction plus one, leaving zero for unvisited cells.
        for (int budget = 2048; budget > 0 && frontier.Count > 0; budget--)
        {
            Vector2Int cell = frontier.Dequeue();
            if (!FogProjector.IsExplored(cell) && BuildingManager.IsNavigableWater(cell))
            {
                route.Clear();
                Vector2Int p = cell;
                int incoming;
                while ((incoming = parents[p.x + bound, p.y + bound]) != 5)
                {
                    route.Add(p);
                    preferredDirection = incoming - 1;
                    p -= directions[preferredDirection];
                }
                route.Reverse();
                planner = null;
                StartRoute(route, (Vector2)cell);
                return;
            }

            for (int i = 0; i < 4; i++)
            {
                int d = (preferredDirection + i) & 3;
                Vector2Int next = cell + directions[d];
                if (Mathf.Abs(next.x) > bound || Mathf.Abs(next.y) > bound ||
                    parents[next.x + bound, next.y + bound] != 0 ||
                    !BuildingManager.IsNavigableWater(next)) continue;
                parents[next.x + bound, next.y + bound] = (byte)(d + 1);
                frontier.Enqueue(next);
            }
        }

        if (frontier.Count != 0) return;
        StopMovementCommand();
        NotificationManager.Instance?.Notify("ship_explored", "Alle erreichbaren Gewässer sind erkundet.", 3f, NotificationType.Info);
    }

    private float SightRadius()
    {
        FogRevealer fr = GetComponent<FogRevealer>();
        return fr != null && fr.radius > 0f ? fr.radius : RevealRadius(shipLevel);
    }

    private void UpdateSailingMovement()
    {
        if (currentPath.Count == 0 || currentWaypointIndex >= currentPath.Count)
        {
            EndRoute();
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
                EndRoute();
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
                EndRoute();
            }
            return;
        }

        float desiredAngle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f;
        float curAngle = transform.rotation.eulerAngles.z;
        float newAngle = Mathf.MoveTowardsAngle(curAngle, desiredAngle, rotationSpeed * Time.deltaTime);
        transform.rotation = Quaternion.Euler(0f, 0f, newAngle);

        // Turn-before-thrust scaling makes ships arc smoothly through maneuvers instead of sliding sideways
        float headingRad = (newAngle + 90f) * Mathf.Deg2Rad;
        Vector2 heading = new Vector2(Mathf.Cos(headingRad), Mathf.Sin(headingRad));
        float align = Mathf.Clamp01(Vector2.Dot(heading, dir.normalized) * 0.5f + 0.5f);
        float effSpeed = moveSpeed * Mathf.Lerp(0.38f, 1.0f, align) * (isLocal ? WorldEventSystem.GetShipSpeedMultiplier() : 1f);

        Vector2 nextPos = Vector2.MoveTowards(pos, wp, effSpeed * Time.deltaTime);
        transform.position = new Vector3(nextPos.x, nextPos.y, transform.position.z);

        // Animated water V-wake streaks behind stern
        wakeTimer -= Time.deltaTime;
        if (wakeTimer <= 0f)
        {
            wakeTimer = 0.24f;
            CombatVFX.SpawnShipWake(transform.position, newAngle, shipLevel >= 3 ? 1.35f : (shipLevel == 2 ? 1.12f : 0.92f));
        }

        // Keep permanent exploration in sync with the live sight radius (player ships only!).
        if (isLocal && Vector2.Distance(nextPos, lastExploredPos) >= 3.0f)
        {
            lastExploredPos = nextPos;
            FogProjector.RegisterExploration(nextPos, SightRadius());
        }
    }

    internal void CollectMovement(MovementBatch moving, MovementBatch stopped)
    {
        if ((!isLocal && !isLocalAI) || isSinking || netId <= 0 || (!isMoving && !pendingStopSync)) return;
        MovementBatch batch = isMoving ? moving : stopped;
        batch.Add(netId, transform.position, transform.rotation.eulerAngles.z);
        pendingStopSync = false;
    }

    public void ApplyNetworkTransform(Vector2 pos, float rotZ)
    {
        netTargetPos = pos;
        netTargetRot = rotZ;
        hasNetTransform = true;

        // Release initial dock occupancy on remote clients once the ship sails away!
        if (!HasLeftDock && buildingInstance != null && Vector2.Distance(pos, spawnOrigin) > 1.5f)
        {
            HasLeftDock = true;
            BuildingManager.UnregisterOccupancy(transform.position, buildingInstance.FootprintWidth, buildingInstance.FootprintHeight);
        }
    }

    // ── Naval Combat (Military Ships) ────────────────────────────────────────

    private Steg pierTarget;

    public bool CanAttackPier(Steg pier) =>
        isLocal && !isSinking && IsMilitaryShip() && IsConstructed() && HasCrew() &&
        pier != null && pier.HP > 0 && pier.OwnerActor != ownerActorNumber &&
        FogProjector.IsVisible(pier.GridPosition);

    public bool AttackPier(Steg pier)
    {
        if (!CanAttackPier(pier)) return false;
        Vector2 aim = pier.GridPosition;
        if (Vector2.Distance(transform.position, aim) > CannonRangeValue)
        {
            // Search for reachable firing water, even across a blocked channel.
            var path = BuildingManager.FindWaterPath(transform.position, aim, stopRadius: (int)CannonRangeValue - 1);
            if (path.Count == 0)
            {
                NotificationManager.Instance?.Notify("pier_path", "Keine Schussposition erreichbar.", 3f, NotificationType.Warning);
                return false;
            }
            CancelExploration();
            StartRoute(path, path[path.Count - 1]);
        }
        else StopMovementCommand();

        CancelRepair();
        pierTarget = pier;
        return true;
    }

    private void UpdateNavalCombat()
    {
        if (!ReferenceEquals(pierTarget, null))
        {
            Steg target = pierTarget;
            if (target == null || target.HP <= 0 || !HasCrew() || target.OwnerActor == ownerActorNumber)
                StopMovementCommand();
            else if (Vector2.Distance(transform.position, target.GridPosition) > CannonRangeValue)
            {
                if (isMoving) return;
                StopMovementCommand();
            }
            else if (FogProjector.IsVisible(target.GridPosition))
            {
                if (isMoving) EndRoute();
                if (Time.time < lastCannonFireTime + CannonCooldown) return;
                lastCannonFireTime = Time.time;
                int attacker = ownerActorNumber;
                FireCannonAt(target.transform.position, null, () =>
                {
                    if (target != null) target.ApplyCannonHit(attacker, true);
                });
                return;
            }
            else StopMovementCommand();
        }

        if (Time.time < lastCannonFireTime + CannonCooldown) return;

        // 1. Hostile Ships (respects Fog of War!)
        Ship bestShip = null;
        float bestDist = float.MaxValue;
        for (int i = 0; i < ActiveShips.Count; i++)
        {
            Ship other = ActiveShips[i];
            if (other == null || other == this || other.ownerActorNumber == ownerActorNumber || other.currentHP <= 0) continue;
            float d = Vector2.Distance(transform.position, other.transform.position);
            if (d <= CannonRangeValue && d < bestDist && (isLocalAI || FogProjector.IsVisible(other.transform.position))) { bestDist = d; bestShip = other; }
        }

        if (bestShip != null)
        {
            lastCannonFireTime = Time.time;
            FireCannonAt(bestShip.transform.position, bestShip.transform, () =>
            {
                if (bestShip != null && bestShip.currentHP > 0) bestShip.TakeDamage(CannonDamageValue, ownerActorNumber);
            });
            return;
        }

        // 2. Hostile Shoreline Soldiers (respects Fog of War & embarked state!)
        Soldier bestSol = null;
        bestDist = float.MaxValue;
        var targets = SoldierGrid.Nearby(transform.position, CannonRangeValue + .001f, true, ownerActorNumber);
        for (int i = 0; i < targets.Count; i++)
        {
            Soldier s = targets[i];
            if (s == null || s.IsDead || s.isEmbarked || s.ownerActorNumber == ownerActorNumber) continue;
            float d = Vector2.Distance(transform.position, s.Position2D);
            if (d <= CannonRangeValue && d < bestDist && (isLocalAI || FogProjector.IsVisible(s.Position2D))) { bestDist = d; bestSol = s; }
        }

        if (bestSol != null)
        {
            lastCannonFireTime = Time.time;
            FireCannonAt(bestSol.transform.position, bestSol.transform, () =>
            {
                if (bestSol != null && !bestSol.IsDead) bestSol.TakeDamage(CannonDamageValue, ownerActorNumber);
            });
            return;
        }

        // 3. Hostile Coastal Buildings (respects Fog of War!)
        BuildingInstance bestBld = null;
        bestDist = float.MaxValue;
        for (int i = 0; i < BuildingInstance.AllBuildings.Count; i++)
        {
            BuildingInstance b = BuildingInstance.AllBuildings[i];
            if (b == null || b.ownerActorNumber == ownerActorNumber || b.currentHP <= 0) continue;
            float d = b.DistanceToFootprint(transform.position);
            if (d <= CannonRangeValue && d < bestDist && b.GetComponent<Ship>() == null &&
                (isLocalAI || FogProjector.IsVisible(b.transform.position))) { bestDist = d; bestBld = b; }
        }

        if (bestBld != null)
        {
            lastCannonFireTime = Time.time;
            Vector2 edge = bestBld.GetClosestPointOnFootprint(transform.position);
            FireCannonAt(edge, null, () =>
            {
                if (bestBld != null && bestBld.currentHP > 0) bestBld.TakeDamage(CannonDamageValue, ownerActorNumber);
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
        if (!isLocal || !IsConstructed() || assignedCrew != null || VillagerManager.Instance == null) return;
        // Prefer a villager on the adjacent island first, then fall back to nearest globally
        Villager v = VillagerManager.Instance.GetAvailableVillager(transform.position, true)
                  ?? VillagerManager.Instance.GetAvailableVillager(transform.position, false);
        if (v != null) AssignCrew(v);
    }

    public int CountNearbySoldiers(SoldierType type, float radius = 35f)
    {
        int count = 0;
        Vector2 pos = transform.position;
        float rSqr = radius * radius;
        for (int i = 0; i < Soldier.ActiveSoldiers.Count; i++)
        {
            Soldier s = Soldier.ActiveSoldiers[i];
            if (s == null || s.IsDead || s.isEmbarked || !s.IsOwnedByLocalPlayer || s.soldierType != type || !s.gameObject.activeInHierarchy) continue;
            if ((s.Position2D - pos).sqrMagnitude <= rSqr) count++;
        }
        return count;
    }

    public bool HasCrew() => assignedCrew != null;

    internal void RestoreLocalCrew(Villager v)
    {
        if (assignedCrew && assignedCrew != v) { var old = assignedCrew; assignedCrew = null; old.ReleaseFromShip(); old.gameObject.SetActive(true); }
        if (v && assignedCrew != v) AssignCrew(v);
    }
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

    private const float RepairDuration = 8f;
    private const float CombatLock = 10f;
    private float lastHullHit = float.NegativeInfinity;
    private float repairEndsAt;
    private Villager repairWorker;

    private Villager BuilderOnBoard()
    {
        foreach (var slot in slots)
            if (slot.content == ShipSlot.SlotContent.Builder && slot.villager != null &&
                slot.villager.isLocal && slot.villager.role == Villager.Role.Worker)
                return slot.villager;
        return null;
    }

    internal void RecordHullHit()
    {
        lastHullHit = Time.time;
        CancelRepair();
    }

    private float CombatRemaining => Mathf.Max(lastHullHit, lastCannonFireTime) + CombatLock - Time.time;
    private bool CanWorkOnHull => isLocal && !isLocalAI && !isSinking && !isMoving && !IsExploring &&
        CombatRemaining <= 0f && buildingInstance != null && buildingInstance.CanRepair();

    internal bool RepairReady => repairEndsAt > 0f && Time.time >= repairEndsAt &&
        CanWorkOnHull && repairWorker != null && repairWorker == BuilderOnBoard();

    public bool GetRepairAction(out string label)
    {
        if (repairEndsAt > 0f)
        {
            label = $"Reparatur: {Mathf.Max(0f, repairEndsAt - Time.time):0.0} s | Abbrechen";
            return true;
        }
        if (CombatRemaining > 0f) label = $"Reparatur nach Kampf: {Mathf.CeilToInt(CombatRemaining)} s";
        else if (isMoving || IsExploring) label = "Reparatur: Schiff anhalten";
        else if (BuilderOnBoard() == null) label = "Reparatur: Bauarbeiter laden";
        else if (CanWorkOnHull)
        {
            buildingInstance.GetRepairCost(out int wood, out int stone);
            bool affordable = ResourceManager.Instance != null && ResourceManager.Instance.CanAfford(wood, stone, 0, 0);
            label = affordable ? $"Reparieren ({RepairDuration:0} s) | {wood} Holz, {stone} Stein"
                               : $"Ben\u00f6tigt: {wood} Holz, {stone} Stein";
            return affordable;
        }
        else label = "Reparatur nicht verf\u00fcgbar";
        return false;
    }

    public void ToggleRepair()
    {
        if (repairEndsAt > 0f) { CancelRepair(); return; }
        if (!GetRepairAction(out _)) return;
        repairWorker = BuilderOnBoard();
        repairEndsAt = Time.time + RepairDuration;
    }

    private void CancelRepair()
    {
        repairWorker = null;
        repairEndsAt = 0f;
    }

    private void UpdateRepair()
    {
        if (repairEndsAt <= 0f) return;
        if (!CanWorkOnHull || repairWorker == null || repairWorker != BuilderOnBoard())
        {
            CancelRepair();
            return;
        }
        if (Time.time < repairEndsAt) return;
        buildingInstance.TryRepair();
        CancelRepair();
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
        slot.weaponMaterial = soldier.weaponMaterial;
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

    // Start at the nearest deck touching the hull. Only follow connected deck tiles.
    internal List<Vector2Int> DockTiles(int capacity)
    {
        Vector2 center = transform.position;
        float reachX = ((buildingInstance != null ? buildingInstance.FootprintWidth : 1) + 1) * .5f;
        float reachY = ((buildingInstance != null ? buildingInstance.FootprintHeight : 1) + 1) * .5f;
        float best = float.PositiveInfinity;
        Vector2Int first = default;
        for (int x = Mathf.FloorToInt(center.x - reachX); x <= Mathf.CeilToInt(center.x + reachX); x++)
        for (int y = Mathf.FloorToInt(center.y - reachY); y <= Mathf.CeilToInt(center.y + reachY); y++)
        {
            var tile = new Vector2Int(x, y);
            Vector2 delta = (Vector2)tile - center;
            if (Mathf.Abs(delta.x) > reachX + .01f || Mathf.Abs(delta.y) > reachY + .01f ||
                delta.sqrMagnitude >= best || !BuildingManager.IsStegAt(tile)) continue;
            best = delta.sqrMagnitude;
            first = tile;
        }
        var deck = new List<Vector2Int>();
        if (float.IsInfinity(best)) return deck;
        deck.Add(first);
        for (int i = 0; i < deck.Count && deck.Count < capacity; i++)
        {
            Add(deck[i] + Vector2Int.up);
            Add(deck[i] + Vector2Int.down);
            Add(deck[i] + Vector2Int.left);
            Add(deck[i] + Vector2Int.right);
        }
        return deck;

        void Add(Vector2Int tile)
        {
            if (deck.Count < capacity && BuildingManager.IsStegAt(tile) && !deck.Contains(tile)) deck.Add(tile);
        }
    }

    public void UnloadAllToIsland()
    {
        if (!isLocal) return;

        // Stop auto-boarding immediately so unloaded soldiers aren't sucked straight back onto the ship!
        autoBoardNearbySoldiers = false;

        var deck = DockTiles(slots.Count);
        int nextDeck = 0;
        Vector2 landPos = deck.Count > 0 ? (Vector2)deck[0] : FindNearestLandTile(12);
        if (deck.Count == 0 && !IslandManager.IsLand(landPos))
        {
            NotificationManager.Instance?.Notify("ship_no_land", "Kein Land in Reichweite zum Ausladen! Fahre näher an eine Küste.", 3f, NotificationType.Warning);
            AudioManager.Instance?.PlayErrorSound();
            return;
        }

        HashSet<Vector2Int> usedTiles = new HashSet<Vector2Int>();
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
                Vector2 spawnP = deck.Count > 0 ? (Vector2)deck[nextDeck++ % deck.Count] : FindSafeLandAround(landPos, 5, usedTiles);
                if (slot.villager != null)
                {
                    if (slot.villager == repairWorker) CancelRepair();
                    slot.villager.ReleaseFromShip();
                    slot.villager.SetHomeAnchor(spawnP);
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
                Vector2 spawnP = deck.Count > 0 ? (Vector2)deck[nextDeck++ % deck.Count] : FindSafeLandAround(landPos, 6, usedTiles);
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
                    WeaponMaterial mat = slot.weaponMaterial;
                    GameManager.Instance.SpawnSoldierFromNetwork(newId, slot.soldierType, mat, ownerActorNumber, new Vector3(spawnP.x, spawnP.y, 0f));
                    if (PhotonNetwork.InRoom)
                    {
                        NetEvents.RaiseReliable(NetEvents.SoldierSpawn, new object[] { newId, (int)slot.soldierType, (int)mat, ownerActorNumber, spawnP.x, spawnP.y });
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
            var deck = DockTiles(1);
            Vector2 landPos = deck.Count > 0 ? (Vector2)deck[0] : FindNearestLandTile(14);
            if (deck.Count == 0 && !IslandManager.IsLand(landPos)) return false;
            autoBoardNearbySoldiers = false;
            if (slot.villager != null)
            {
                if (slot.villager == repairWorker) CancelRepair();
                slot.villager.ReleaseFromShip();
                slot.villager.SetHomeAnchor(landPos);
                slot.villager.transform.position = new Vector3(landPos.x, landPos.y, -0.22f);
                slot.villager.gameObject.SetActive(true);
            }
        }
        else if (slot.content == ShipSlot.SlotContent.Soldier)
        {
            var deck = DockTiles(1);
            Vector2 landPos = deck.Count > 0 ? (Vector2)deck[0] : FindNearestLandTile(14);
            if (deck.Count == 0 && !IslandManager.IsLand(landPos)) return false;
            autoBoardNearbySoldiers = false;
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

    public bool IsNearFriendlyCoastOrPier()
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

    private Vector2 FindSafeLandAround(Vector2 origin, int radius, HashSet<Vector2Int> usedTiles = null)
    {
        Vector2Int c = BuildingManager.ToGrid(origin);
        for (int r = 0; r <= radius; r++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    if (Mathf.Abs(dx) != r && Mathf.Abs(dy) != r) continue;
                    Vector2Int g = c + new Vector2Int(dx, dy);
                    if (!IslandManager.IsLand(g) || BuildingManager.IsOccupied(g)) continue;
                    if (usedTiles != null && !usedTiles.Add(g)) continue;
                    return g;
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
        RecordHullHit();

        currentHP = Mathf.Max(0, currentHP - damage);
        if (buildingInstance != null)
        {
            buildingInstance.currentHP = currentHP;
            buildingInstance.UpdateHealthBar();
        }

        FloatingCombatText.Spawn(transform.position + Vector3.up * 0.7f, $"-{damage}", UITheme.TextNegative);
        CombatVFX.SpawnBuildingHitSparks(transform.position, damage >= 20);

        if (isLocal)
        {
            Player_UI.Instance?.TriggerMinimapPing(transform.position, UITheme.AccentRedHi);
            NotificationManager.Instance?.NotifyAt(
                $"ship_hit_{netId}",
                $"{GetShipName()} wird angegriffen! ({currentHP}/{maxHP} HP)",
                transform.position,
                6f,
                NotificationType.Combat);
        }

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
        RecordHullHit();
        currentHP = Mathf.Max(0, currentHP - damage);
        if (buildingInstance != null)
        {
            buildingInstance.currentHP = currentHP;
            buildingInstance.UpdateHealthBar();
        }
        FloatingCombatText.Spawn(transform.position + Vector3.up * 0.7f, $"-{damage}", UITheme.TextNegative);
        CombatVFX.SpawnBuildingHitSparks(transform.position, damage >= 20);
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
        StopMovementCommand();
        currentPath.Clear();

        ActiveShips.Remove(this);
        if (netId > 0 && shipByNetId.TryGetValue(netId, out Ship cur) && cur == this)
            shipByNetId.Remove(netId);

        if (isLocal)
        {
            NotificationManager.Instance?.NotifyAt("ship_sunk", $"{GetShipName()} wurde versenkt!", transform.position, 5f, NotificationType.Combat);
            Player_UI.Instance?.TriggerMinimapPing(transform.position, UITheme.AccentRedHi);
        }
        else if (isLocalAI)
        {
            IslandWarlordAI.NotifyAIShipSunk(this);
        }

        CombatVFX.SpawnCannonExplosion(transform.position);
        CombatVFX.SpawnWaterSplash(transform.position, 1.85f);
        AudioManager.Instance?.PlayDemolishSound(transform.position);

        if (broadcast && PhotonNetwork.InRoom)
        {
            NetEvents.RaiseReliable(NetEvents.ShipDestroy, new object[] { netId });
        }

        Collider2D col = GetComponent<Collider2D>();
        if (col != null) col.enabled = false;
        if (cannonRangeLine != null) cannonRangeLine.enabled = false;
        if (routeLine != null) routeLine.enabled = false;
        if (ShipCargoUI.Instance != null) ShipCargoUI.Instance.NotifyShipDestroyed(this);

        if (gameObject.activeInHierarchy)
            StartCoroutine(SinkAnimationRoutine());
        else
            Destroy(gameObject);
    }

    private System.Collections.IEnumerator SinkAnimationRoutine()
    {
        float dur = 0.80f;
        float elapsed = 0f;
        Vector3 startScale = transform.localScale;
        float startRot = transform.rotation.eulerAngles.z;
        Color startCol = spriteRenderer != null ? spriteRenderer.color : Color.white;

        while (elapsed < dur)
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / dur);
            transform.localScale = startScale * Mathf.Lerp(1f, 0.55f, t);
            SinkProgress = t;
            transform.rotation = Quaternion.Euler(0f, 0f, startRot + t * 28f);
            if (spriteRenderer != null)
            {
                Color c = Color.Lerp(startCol, new Color(0.20f, 0.36f, 0.50f, 0f), t);
                spriteRenderer.color = c;
            }
            yield return null;
        }
        CombatVFX.SpawnWaterSplash(transform.position, 1.4f);
        Destroy(gameObject);
    }

    public void SetSelected(bool sel)
    {
        isSelected = sel;
        UpdateSelectedOverlays();
    }

    private void UpdateSelectedOverlays()
    {
        if (!isLocal) return;

        bool showCannon = isSelected && IsConstructed() && IsMilitaryShip() && !isSinking;
        bool showRoute = isSelected && isMoving && currentPath.Count > currentWaypointIndex && !isSinking;

        if ((showCannon || showRoute) && overlayLineMat == null)
        {
            overlayLineMat = new Material(UITheme.FindSafeShader("Sprites/Default", "Unlit/Color"));
        }

        if (showCannon)
        {
            if (cannonRangeLine == null)
            {
                GameObject go = new GameObject("ShipCannonRange");
                go.transform.SetParent(transform, false);
                cannonRangeLine = go.AddComponent<LineRenderer>();
                cannonRangeLine.useWorldSpace = true;
                cannonRangeLine.loop = true;
                cannonRangeLine.positionCount = 60;
                cannonRangeLine.startWidth = 0.10f;
                cannonRangeLine.endWidth = 0.10f;
                cannonRangeLine.sharedMaterial = overlayLineMat;
                cannonRangeLine.startColor = new Color(0.96f, 0.78f, 0.26f, 0.58f);
                cannonRangeLine.endColor = cannonRangeLine.startColor;
                cannonRangeLine.sortingOrder = 26;
            }
            cannonRangeLine.enabled = true;
            Vector3 c = transform.position;
            for (int i = 0; i < 60; i++)
            {
                float a = i * Mathf.PI * 2f / 60f;
                cannonRangeLine.SetPosition(i, new Vector3(c.x + Mathf.Cos(a) * CannonRangeValue, c.y + Mathf.Sin(a) * CannonRangeValue, -0.18f));
            }
        }
        else if (cannonRangeLine != null)
        {
            cannonRangeLine.enabled = false;
        }

        if (showRoute)
        {
            if (routeLine == null)
            {
                GameObject go = new GameObject("ShipRouteLine");
                go.transform.SetParent(transform, false);
                routeLine = go.AddComponent<LineRenderer>();
                routeLine.useWorldSpace = true;
                routeLine.startWidth = 0.14f;
                routeLine.endWidth = 0.14f;
                routeLine.sharedMaterial = overlayLineMat;
                routeLine.startColor = new Color(0.32f, 0.88f, 1.00f, 0.72f);
                routeLine.endColor = new Color(0.96f, 0.82f, 0.34f, 0.72f);
                routeLine.sortingOrder = 25;
            }
            int remaining = currentPath.Count - currentWaypointIndex;
            int step = Mathf.Max(1, remaining / 40);
            List<Vector3> pts = new List<Vector3>(44) { new Vector3(transform.position.x, transform.position.y, -0.20f) };
            for (int i = currentWaypointIndex; i < currentPath.Count; i += step)
                pts.Add(new Vector3(currentPath[i].x, currentPath[i].y, -0.20f));
            Vector2 lastWp = currentPath[currentPath.Count - 1];
            pts.Add(new Vector3(lastWp.x, lastWp.y, -0.20f));
            routeLine.positionCount = pts.Count;
            routeLine.SetPositions(pts.ToArray());
            routeLine.enabled = true;
        }
        else if (routeLine != null)
        {
            routeLine.enabled = false;
        }
    }

    public bool IsMoving() => isMoving;
    public Vector3 GetTargetPosition() => targetPosition;
    public bool IsSelected() => isSelected;
    public string GetShipName() => shipData != null ? shipData.shipName : $"Schiff (St. {shipLevel})";
    public ShipType GetShipType() => shipData != null ? shipData.shipType : (shipLevel >= 3 ? ShipType.Military : ShipType.Trade);
    public bool IsTradeShip() => GetShipType() == ShipType.Trade;
    public bool IsMilitaryShip() => GetShipType() == ShipType.Military;
}
