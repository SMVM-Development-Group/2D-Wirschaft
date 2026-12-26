using UnityEngine;
using System.Collections.Generic;
using Photon.Pun;

/// <summary>
/// Overhauled Citizen / Builder AI.
/// Fixes & Improvements:
/// - Villagers NEVER walk across deep water when pathfinding fails!
/// - Remote villagers (!isLocal) never run local starvation/mood/death logic or fire local notifications!
/// - ALL local villagers (unemployed, operating workers, builders) reserve and sleep in local beds on the
///   same island at night, recovering stamina & mood; homelessness applies a real mood penalty!
/// - IsBusy() checks ship assignment & activeSelf (prevents barracks/buildings stealing ship crew/cargo!)
/// - Full cleanup on death (unregisters from construction, operating work, ship crew, house bed + net sync!)
/// - Removes free-soldier OnMouseDown exploit.
/// </summary>
public class Villager : MonoBehaviour
{
    public enum Role { Villager, Worker }

    public int netId;
    public int ownerActorNumber = 1;
    public Role role = Role.Villager;
    public float moveSpeed = 2.6f;

    public bool isLocal = true;
    public bool isOperatingWorker = false;
    public float stamina = 100f;
    public float mood = 65f;

    private BuildingInstance assignedBuilding;
    public BuildingInstance AssignedBuilding => assignedBuilding;
    public Ship assignedShip;

    private BuildingInstance assignedSleepHouse;
    private bool isSleepingInBed;
    private bool isHomelessAtNight;

    private readonly List<Vector2> currentPath = new List<Vector2>();
    private int currentWaypointIndex;
    private bool isMoving;
    private bool hasArrivedAtBuildSite;
    private float wanderTimer;
    private float nextSleepSearchTime;
    private float deathCheckTimer;
    private Vector2 homeAnchor;

    private SpriteRenderer spriteRenderer;
    private Role lastAppliedVisualRole = (Role)(-1);
    private bool visualAppliedOnce;
    private static Sprite cachedVillagerSprite;
    private static Sprite cachedWorkerSprite;
    private Vector2 buildDestinationPoint;

    public struct MoodRateSnapshot
    {
        public float totalPerSec;
        public float workPerSec;
        public float sleepPerSec;
        public float foodPerSec;
        public float driftPerSec;
        public bool isHomeless;
    }

    private void Awake()
    {
        spriteRenderer = GetComponentInChildren<SpriteRenderer>();
        if (spriteRenderer != null) spriteRenderer.sortingOrder = 20;
    }

    private void Start()
    {
        homeAnchor = transform.position;
        if (netId <= 0) netId = NetEvents.AllocateNetId();
        isLocal = ownerActorNumber == NetEvents.LocalActorNumber;

        ApplyRoleVisual();
        wanderTimer = Random.Range(1f, 4f);
    }

    private void OnDestroy()
    {
        CleanupAllAssignments(notifyNetwork: false);
    }

    public static Sprite GetVillagerSprite()
    {
        if (cachedVillagerSprite == null)
        {
            cachedVillagerSprite = UITheme.LoadCachedSprite("Villager");
            if (cachedVillagerSprite == null) cachedVillagerSprite = UITheme.LoadCachedSprite("Textures/dorfbewohner");
        }
        return cachedVillagerSprite;
    }

    public static Sprite GetWorkerSprite()
    {
        if (cachedWorkerSprite == null)
        {
            cachedWorkerSprite = UITheme.LoadCachedSprite("Worker");
        }
        return cachedWorkerSprite;
    }

    public void ApplyRoleVisual()
    {
        if (spriteRenderer == null) spriteRenderer = GetComponentInChildren<SpriteRenderer>();
        if (spriteRenderer == null) return;

        if (!visualAppliedOnce || lastAppliedVisualRole != role)
        {
            visualAppliedOnce = true;
            lastAppliedVisualRole = role;

            Sprite targetSpr = (role == Role.Worker && GetWorkerSprite() != null)
                ? GetWorkerSprite()
                : GetVillagerSprite();

            if (targetSpr != null)
            {
                spriteRenderer.sprite = targetSpr;
                // Uniform aspect-preserving sizing: clearly visible Villagers & Workers (Soldiers untouched!)
                float targetHeight = role == Role.Worker ? 0.90f : 0.85f;
                float naturalH = targetSpr.bounds.size.y;
                float uni = naturalH > 0.01f ? (targetHeight / naturalH) : 1.15f;
                transform.localScale = new Vector3(uni, uni, 1f);
            }
            else
            {
                transform.localScale = new Vector3(1.10f, 1.10f, 1f);
            }
        }

        if (!isLocal)
        {
            Color teamCol = PlayerColorUtility.GetColorForActor(ownerActorNumber, false);
            spriteRenderer.color = Color.Lerp(Color.white, teamCol, 0.45f);
        }
        else
        {
            spriteRenderer.color = Color.white;
        }
    }

    private void Update()
    {
        // Remote villagers only do lightweight ambient idling on their own land (never affect local economy/alerts!)
        if (!isLocal)
        {
            ApplyRoleVisual();
            UpdateMovement(1.0f);
            if (!isMoving)
            {
                wanderTimer -= Time.deltaTime;
                if (wanderTimer <= 0f)
                {
                    wanderTimer = Random.Range(4f, 8f);
                    TryWanderLocally(homeAnchor, 5f);
                }
            }
            return;
        }

        ApplyRoleVisual();

        bool isNight = DayNightManager.Instance != null && DayNightManager.Instance.IsNight();
        float moodSpeedFactor = Mathf.Lerp(0.65f, 1.15f, Mathf.Clamp01(mood / 100f));

        // 1. Construction worker actively building
        if (assignedBuilding != null && !isOperatingWorker)
        {
            if (assignedBuilding.IsConstructed())
            {
                Release();
            }
            else
            {
                UpdateMovement(moodSpeedFactor);
                bool isShipBuild = assignedBuilding.data != null && assignedBuilding.data.placementRule == PlacementRule.Ship;
                float arriveDist = isShipBuild ? 3.2f : 2.4f;
                bool closeToFootprint = assignedBuilding.DistanceToFootprint(transform.position) <= arriveDist;
                bool reachedAccessPoint = !isMoving && Vector2.Distance(transform.position, buildDestinationPoint) <= 0.75f &&
                                          assignedBuilding.DistanceToFootprint(transform.position) <= (arriveDist + 1.2f);

                if (!hasArrivedAtBuildSite && (closeToFootprint || reachedAccessPoint))
                {
                    hasArrivedAtBuildSite = true;
                    isMoving = false;
                    currentPath.Clear();
                    assignedBuilding.NotifyWorkerArrived(this);
                }
                else if (!hasArrivedAtBuildSite && !isMoving)
                {
                    // Retry path to nearest walkable land/pier access tile
                    buildDestinationPoint = assignedBuilding.GetNearestWalkableAccessPoint(transform.position);
                    if (!SetPathTo(buildDestinationPoint))
                    {
                        Release();
                    }
                }
                UpdateMoodAndStamina(working: hasArrivedAtBuildSite, sleeping: false, night: isNight);
                return;
            }
        }

        // 2. Nighttime sleep behavior for ALL local citizens (unless working Continuous 24/7 shift!)
        bool worksAtNight = isOperatingWorker && assignedBuilding != null &&
                            !assignedBuilding.IsProductionPaused &&
                            assignedBuilding.currentSchedule == BuildingInstance.ScheduleMode.Continuous;

        if (isNight && !worksAtNight && assignedShip == null)
        {
            HandleNightSleep(moodSpeedFactor);
            return;
        }
        else
        {
            LeaveBedIfSleeping();
            isHomelessAtNight = false;
        }

        // 3. Operating worker daytime behavior
        if (isOperatingWorker && assignedBuilding != null)
        {
            if (assignedBuilding.IsProductionPaused)
            {
                Release();
                return;
            }

            bool isWorkTime = assignedBuilding.IsCurrentlyWorkTime();
            UpdateMovement(moodSpeedFactor);

            if (isWorkTime)
            {
                if (assignedBuilding.DistanceToFootprint(transform.position) > 2.2f && !isMoving)
                {
                    SetPathTo(assignedBuilding.GetNearestWalkableAccessPoint(transform.position));
                }
                UpdateMoodAndStamina(working: true, sleeping: false, night: isNight);
            }
            else
            {
                // Leisure break: stroll near workplace on valid land
                if (!isMoving)
                {
                    wanderTimer -= Time.deltaTime;
                    if (wanderTimer <= 0f)
                    {
                        wanderTimer = Random.Range(3f, 6f);
                        TryWanderLocally(assignedBuilding.transform.position, 4.5f);
                    }
                }
                UpdateMoodAndStamina(working: false, sleeping: false, night: isNight);
            }
            return;
        }

        // 4. Free villager / worker idle wander
        UpdateMovement(moodSpeedFactor);
        if (!isMoving)
        {
            wanderTimer -= Time.deltaTime;
            if (wanderTimer <= 0f)
            {
                wanderTimer = Random.Range(3f, 7f);
                Vector2 anchor = GetNearestLocalAnchor();
                TryWanderLocally(anchor, 8f);
            }
        }
        UpdateMoodAndStamina(working: false, sleeping: false, night: isNight);
    }

    // ── Nighttime Housing & Bed Reservation ──────────────────────────────────

    private void HandleNightSleep(float speedMult)
    {
        if (assignedSleepHouse == null || !assignedSleepHouse.isLocal || !assignedSleepHouse.IsConstructed())
        {
            assignedSleepHouse = null;
            isSleepingInBed = false;

            if (Time.time >= nextSleepSearchTime)
            {
                nextSleepSearchTime = Time.time + Random.Range(2f, 4f);
                assignedSleepHouse = FindAndReserveSameIslandHouse();
                if (assignedSleepHouse != null)
                {
                    Vector2 bedAccess = assignedSleepHouse.GetNearestWalkableAccessPoint(transform.position);
                    if (assignedSleepHouse.DistanceToFootprint(transform.position) <= 2.2f || SetPathTo(bedAccess))
                    {
                        isHomelessAtNight = false;
                    }
                    else
                    {
                        // Unreachable house -> release reserved bed immediately so we never freeze holding it!
                        LeaveBedIfSleeping();
                        isHomelessAtNight = true;
                    }
                }
                else
                {
                    isHomelessAtNight = true;
                }
            }
        }

        if (assignedSleepHouse != null)
        {
            isHomelessAtNight = false;
            if (!isSleepingInBed)
            {
                UpdateMovement(speedMult);
                if (assignedSleepHouse.DistanceToFootprint(transform.position) <= 1.8f)
                {
                    if (assignedSleepHouse.TryRegisterSleeper(this))
                    {
                        isSleepingInBed = true;
                        isMoving = false;
                        currentPath.Clear();
                        if (spriteRenderer != null) spriteRenderer.enabled = false;
                    }
                    else
                    {
                        assignedSleepHouse = null;
                    }
                }
            }
            UpdateMoodAndStamina(working: false, sleeping: isSleepingInBed, night: true);
        }
        else
        {
            // Homeless at night: stay still and take a real mood penalty!
            isMoving = false;
            currentPath.Clear();
            UpdateMoodAndStamina(working: false, sleeping: false, night: true);
        }
    }

    private void LeaveBedIfSleeping()
    {
        if (assignedSleepHouse != null)
        {
            assignedSleepHouse.UnregisterSleeper(this);
            assignedSleepHouse = null;
        }
        isSleepingInBed = false;
        if (spriteRenderer != null && gameObject.activeSelf) spriteRenderer.enabled = true;
    }

    private BuildingInstance FindAndReserveSameIslandHouse()
    {
        int myIsland = IslandManager.GetIslandIdAt(transform.position);
        BuildingInstance best = null;
        float bestScore = float.MaxValue;

        for (int i = 0; i < BuildingInstance.AllBuildings.Count; i++)
        {
            BuildingInstance b = BuildingInstance.AllBuildings[i];
            if (b == null || !b.isLocal || !b.IsConstructed() || !b.ProvidesSleep) continue;
            if (!b.HasFreeSleepSlot(this)) continue;

            if (myIsland >= 0 && IslandManager.GetIslandIdAt(b.transform.position) != myIsland) continue;

            float dist = Vector2.Distance(transform.position, b.transform.position);
            // Slightly prefer higher comfort houses
            float score = dist - b.houseLevel * 3f;
            if (score < bestScore)
            {
                bestScore = score;
                best = b;
            }
        }

        if (best != null && best.TryReserveBed(this)) return best;
        return null;
    }

    public void ClearSleepHouseReference()
    {
        assignedSleepHouse = null;
        isSleepingInBed = false;
        if (spriteRenderer != null && gameObject.activeSelf) spriteRenderer.enabled = true;
    }

    // ── Mood, Stamina & Mortality ────────────────────────────────────────────

    private void UpdateMoodAndStamina(bool working, bool sleeping, bool night)
    {
        MoodRateSnapshot snap = ComputeMoodRates(working, sleeping, night);
        mood = Mathf.Clamp(mood + snap.totalPerSec * Time.deltaTime, 0f, 100f);

        if (sleeping)
        {
            stamina = Mathf.Clamp(stamina + 9f * Time.deltaTime, 0f, 100f);
        }
        else if (working)
        {
            float drain = night ? 4.2f : 1.4f;
            stamina = Mathf.Clamp(stamina - drain * Time.deltaTime, 0f, 100f);
        }
        else
        {
            stamina = Mathf.Clamp(stamina + (isHomelessAtNight ? 1.5f : 4.5f) * Time.deltaTime, 0f, 100f);
        }

        deathCheckTimer += Time.deltaTime;
        if (deathCheckTimer >= 5f)
        {
            deathCheckTimer = 0f;
            CheckMortality(working, night);
        }
    }

    private void CheckMortality(bool working, bool night)
    {
        // Only risk death under severe neglect (exhaustion during 24/7 night shift or extreme starvation/misery)
        if (working && night && stamina <= 0.5f && Random.value < 0.08f)
        {
            Die("Erschöpfung (Nachtschicht)");
            return;
        }

        if (VillagerManager.Instance != null && VillagerManager.Instance.globalMood < 20f && Random.value < 0.03f)
        {
            Die("schlechte Lebensbedingungen");
        }
    }

    private void Die(string cause)
    {
        NotificationManager.Instance?.Notify("villager_died", $"Ein Bewohner ist gestorben ({cause}).", 8f, NotificationType.Warning);
        CleanupAllAssignments(notifyNetwork: true);
        Destroy(gameObject);
    }

    private void CleanupAllAssignments(bool notifyNetwork)
    {
        LeaveBedIfSleeping();

        if (assignedBuilding != null)
        {
            if (isOperatingWorker) assignedBuilding.RemoveOperatingWorker(this);
            else assignedBuilding.UnregisterWorker(this);
            assignedBuilding = null;
        }
        isOperatingWorker = false;

        if (assignedShip != null)
        {
            Ship s = assignedShip;
            assignedShip = null;
            if (s.assignedCrew == this) s.ReleaseCrew();
        }

        if (notifyNetwork && isLocal && PhotonNetwork.InRoom)
        {
            NetEvents.RaiseReliable(NetEvents.VillagerDestroy, new object[] { netId });
        }
    }

    public MoodRateSnapshot GetMoodRateSnapshot()
    {
        bool night = DayNightManager.Instance != null && DayNightManager.Instance.IsNight();
        bool working = isOperatingWorker && assignedBuilding != null && assignedBuilding.IsCurrentlyWorkTime();
        return ComputeMoodRates(working, isSleepingInBed, night);
    }

    private MoodRateSnapshot ComputeMoodRates(bool working, bool sleeping, bool night)
    {
        MoodRateSnapshot snap = new MoodRateSnapshot { isHomeless = isHomelessAtNight };

        if (working && assignedBuilding != null)
        {
            switch (assignedBuilding.currentSchedule)
            {
                case BuildingInstance.ScheduleMode.Continuous: snap.workPerSec = night ? -0.14f : -0.06f; break;
                case BuildingInstance.ScheduleMode.DayOnly:    snap.workPerSec = -0.02f; break;
                case BuildingInstance.ScheduleMode.Leisure:    snap.workPerSec = +0.02f; break;
            }
        }

        if (sleeping && assignedSleepHouse != null)
        {
            snap.sleepPerSec = assignedSleepHouse.GetSleepMoodRecovery();
        }
        else if (isHomelessAtNight)
        {
            snap.sleepPerSec = -0.07f;
        }

        snap.foodPerSec = VillagerManager.Instance != null ? VillagerManager.Instance.GetFoodMoodEffect() : 0f;
        snap.driftPerSec = (55f - mood) * 0.004f;
        snap.totalPerSec = snap.workPerSec + snap.sleepPerSec + snap.foodPerSec + snap.driftPerSec;
        return snap;
    }

    // ── Safe Land-Only Movement & Pathfinding ────────────────────────────────

    private bool SetPathTo(Vector2 destination)
    {
        List<Vector2> path = BuildingManager.FindPath(transform.position, destination, 12000);
        if (path == null || path.Count == 0)
        {
            isMoving = false;
            currentPath.Clear();
            return false;
        }

        currentPath.Clear();
        currentPath.AddRange(path);
        currentWaypointIndex = 0;
        isMoving = true;
        return true;
    }

    private void UpdateMovement(float speedMultiplier)
    {
        if (!isMoving || currentPath.Count == 0 || currentWaypointIndex >= currentPath.Count)
        {
            isMoving = false;
            return;
        }

        Vector2 target = currentPath[currentWaypointIndex];
        Vector2 pos = transform.position;
        Vector2 nextPos = Vector2.MoveTowards(pos, target, moveSpeed * speedMultiplier * Time.deltaTime);

        if (spriteRenderer != null && Mathf.Abs(target.x - pos.x) > 0.02f)
        {
            spriteRenderer.flipX = target.x < pos.x;
        }

        transform.position = new Vector3(nextPos.x, nextPos.y, -0.22f);

        if (Vector2.Distance(nextPos, target) <= 0.08f)
        {
            currentWaypointIndex++;
            if (currentWaypointIndex >= currentPath.Count)
            {
                isMoving = false;
                currentPath.Clear();
            }
        }
    }

    private void TryWanderLocally(Vector2 center, float radius)
    {
        int myIsland = IslandManager.GetIslandIdAt(transform.position);
        for (int attempt = 0; attempt < 8; attempt++)
        {
            Vector2 offset = Random.insideUnitCircle * radius;
            Vector2 candidate = new Vector2(Mathf.Round(center.x + offset.x), Mathf.Round(center.y + offset.y));
            if (!IslandManager.IsLand(candidate) || BuildingManager.IsOccupied(candidate)) continue;
            if (myIsland >= 0 && IslandManager.GetIslandIdAt(candidate) != myIsland) continue;

            if (SetPathTo(candidate)) return;
        }
    }

    private Vector2 GetNearestLocalAnchor()
    {
        if (WarehouseManager.Instance != null)
        {
            Warehouse wh = WarehouseManager.Instance.GetNearestLocalWarehouse(transform.position);
            if (wh != null && IslandManager.AreOnSameIsland(wh.transform.position, transform.position))
                return wh.transform.position;
        }
        return homeAnchor;
    }

    // ── Public Assignment API ────────────────────────────────────────────────

    public bool IsBusy()
    {
        return assignedBuilding != null || isOperatingWorker || assignedShip != null || !gameObject.activeSelf;
    }

    public bool AssignToBuild(BuildingInstance building)
    {
        if (building == null || IsBusy()) return false;
        LeaveBedIfSleeping();

        bool isShipBuild = building.data != null && building.data.placementRule == PlacementRule.Ship;
        float arriveDist = isShipBuild ? 3.2f : 2.4f;
        buildDestinationPoint = building.GetNearestWalkableAccessPoint(transform.position);

        if (building.DistanceToFootprint(transform.position) > arriveDist && !SetPathTo(buildDestinationPoint))
        {
            return false;
        }

        assignedBuilding = building;
        isOperatingWorker = false;
        hasArrivedAtBuildSite = false;
        building.RegisterWorker(this);
        return true;
    }

    public void AssignAsOperatingWorker(BuildingInstance building)
    {
        if (building == null) return;
        LeaveBedIfSleeping();
        assignedBuilding = building;
        isOperatingWorker = true;
        SetPathTo(building.GetNearestWalkableAccessPoint(transform.position));
    }

    public void Release()
    {
        if (assignedBuilding != null)
        {
            if (isOperatingWorker) assignedBuilding.RemoveOperatingWorker(this);
            else assignedBuilding.UnregisterWorker(this);
        }
        assignedBuilding = null;
        isOperatingWorker = false;
        hasArrivedAtBuildSite = false;
        isMoving = false;
        currentPath.Clear();
    }

    public void FindWork()
    {
        if (!IsBusy()) TryWanderLocally(GetNearestLocalAnchor(), 6f);
    }

    public void AssignToShip(Ship ship)
    {
        if (ship == null) return;
        Release();
        LeaveBedIfSleeping();
        assignedShip = ship;
    }

    public void ReleaseFromShip()
    {
        assignedShip = null;
    }

    public bool IsOnShip() => assignedShip != null;
    public Ship GetAssignedShip() => assignedShip;
}
