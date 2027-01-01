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
    public const float MaxHealth = 40f;
    public float Health { get; private set; } = MaxHealth;
    private float hitFlashTimer;
    internal float HitFlashNormalized => Mathf.Clamp01(hitFlashTimer / 0.16f);
    private Transform healthBar;
    private Transform healthFill;
    private bool remoteHidden;
    private bool hasRemotePosition;
    private Vector2 remotePosition;

    private bool dead;
    private bool HasRemoteOwner => !isLocal && PhotonNetwork.InRoom &&
        PhotonNetwork.CurrentRoom.GetPlayer(ownerActorNumber) != null;

    public bool Exposed => Health > 0 && !remoteHidden && !isSleepingInBed &&
        assignedShip == null && isActiveAndEnabled;

    public bool CanBeAttackedBy(int actor) => ownerActorNumber != actor && Exposed &&
        FogProjector.IsVisible(transform.position);

    public void TakeDamage(float amount, int attacker)
    {
        if (!CanBeAttackedBy(attacker)) return;
        if (HasRemoteOwner)
        {
            NetEvents.RaiseReliableToActor(NetEvents.VillagerDamage, new object[] { netId, amount }, ownerActorNumber);
            return;
        }
        if (PhotonNetwork.InRoom)
            NetEvents.RaiseReliable(NetEvents.VillagerDamage, new object[] { netId, amount });
        ApplyHit(amount, attacker);
    }

    public void ApplyHit(float amount, int attacker)
    {
        if (attacker == ownerActorNumber || !Exposed || !(amount > 0f) || float.IsInfinity(amount)) return;
        // Only the owner resolves hits for networked residents. Bots have no owner simulation.
        if (HasRemoteOwner || (!isLocal && PhotonNetwork.InRoom && !PhotonNetwork.IsMasterClient)) return;
        SetHealth(Health - amount);
        if (Health <= 0f) Die("Angriff");
    }

    public void ApplySnapshot(Vector2 pos, float hp)
    {
        if (isLocal || Health <= 0f) return;
        bool hidden = hp < 0f;
        if (!hasRemotePosition || remoteHidden || Vector2.Distance(transform.position, pos) > 4f)
            transform.position = new Vector3(pos.x, pos.y, transform.position.z);
        hasRemotePosition = true;
        remotePosition = pos;
        if (remoteHidden != hidden)
        {
            remoteHidden = hidden;
            GetComponent<FogMemory>()?.SetLogicalVisible(!hidden);
        }
        SetHealth(Mathf.Abs(hp));
    }

    internal void RestoreLocalHealth(float hp, float savedMood) { SetHealth(hp); mood = Mathf.Clamp(savedMood, 0, 100); }
    private void SetHealth(float value)
    {
        if (Health == value) return;
        if (value < Health) hitFlashTimer = 0.16f;
        Health = Mathf.Clamp(value, 0f, MaxHealth);
        if (Health <= 0f || Health >= MaxHealth) return;
        if (healthBar == null)
        {
            healthBar = CreateBarPart("HP_BG", transform, Color.black, 35);
            healthFill = CreateBarPart("HP_Fill", healthBar, isLocal ? Color.green : Color.red, 36);
        }
        float fraction = Health / MaxHealth;
        healthFill.localScale = new Vector3(fraction, 0.75f, 1f);
        healthFill.localPosition = new Vector3((fraction - 1f) * UITheme.WhiteSprite.bounds.size.x * 0.5f, 0f, -0.01f);
    }

    private static Transform CreateBarPart(string part, Transform parent, Color color, int order)
    {
        var sr = new GameObject(part).AddComponent<SpriteRenderer>();
        sr.transform.SetParent(parent, false);
        sr.sprite = UITheme.WhiteSprite;
        sr.color = color;
        sr.sortingOrder = order;
        return sr.transform;
    }

    private void LateUpdate()
    {
        if (hitFlashTimer > 0f) hitFlashTimer = Mathf.Max(0f, hitFlashTimer - Time.deltaTime);
        if (healthBar == null) return;
        bool show = Exposed && Health < MaxHealth && (isLocal || FogProjector.IsVisible(transform.position));
        healthBar.gameObject.SetActive(show);
        if (!show) return;
        Vector3 size = UITheme.WhiteSprite.bounds.size;
        healthBar.localPosition = new Vector3(0f, 0.44f / baseVisualScale.y, -0.1f);
        healthBar.localScale = new Vector3(0.62f / (size.x * baseVisualScale.x), 0.08f / (size.y * baseVisualScale.y), 1f);
    }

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
    private float nextWorkPathRetryTime;
    private float deathCheckTimer;
    private Vector2 homeAnchor;

    private SpriteRenderer spriteRenderer;
    internal UnitSpriteAnimation Visual => spriteAnimation;
    private UnitSpriteAnimation spriteAnimation;
    private Transform shadowTransform;
    private Vector3 baseVisualScale = Vector3.one;
    private float animPhase;
    private Role lastAppliedVisualRole = (Role)(-1);
    private bool visualAppliedOnce;
    private static Sprite cachedVillagerSprite;
    private static Sprite cachedWorkerSprite;
    private Vector2 workDestination;
    private bool hasWorkDestination;
    private bool AtWorkDestination => hasWorkDestination && !isMoving &&
        Vector2.Distance(transform.position, workDestination) <= 0.08f;
    public bool IsAtWorkplace => isOperatingWorker && AtWorkDestination && !isSleepingInBed && !dead;

    public void SetHomeAnchor(Vector2 pos) => homeAnchor = pos;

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
        IslesView.Track(this);
        spriteRenderer = GetComponentInChildren<SpriteRenderer>();
        if (spriteRenderer != null) spriteRenderer.sortingOrder = 20;
    }

    private void Start()
    {
        if (dead) return;
        homeAnchor = transform.position;
        if (netId <= 0) netId = NetEvents.AllocateNetId();
        isLocal = ownerActorNumber == NetEvents.LocalActorNumber;

        ApplyRoleVisual();
        EnsureShadow();
        wanderTimer = Random.Range(1f, 4f);
        animPhase = Random.Range(0f, 6.28f);
    }

    private void EnsureShadow()
    {
        if (shadowTransform != null) return;
        GameObject sh = new GameObject("UnitShadow");
        sh.transform.SetParent(transform, false);
        float invX = Mathf.Abs(baseVisualScale.x) > 0.01f ? 1f / baseVisualScale.x : 1f;
        float invY = Mathf.Abs(baseVisualScale.y) > 0.01f ? 1f / baseVisualScale.y : 1f;
        sh.transform.localScale = new Vector3(0.42f * invX, 0.18f * invY, 1f);
        sh.transform.localPosition = new Vector3(0f, -0.24f * invY, 0.02f);
        SpriteRenderer sr = sh.AddComponent<SpriteRenderer>();
        UnitSpriteAnimation.SetGroundMarker(sr);
        sr.color = new Color(0.02f, 0.04f, 0.06f, 0.36f);
        sr.sortingOrder = 19;
        shadowTransform = sh.transform;
    }

    private void OnDestroy()
    {
        IslesView.Forget(this);
        if (!dead) CleanupAllAssignments();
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
        if (dead) return;
        if (spriteRenderer == null) spriteRenderer = GetComponentInChildren<SpriteRenderer>();
        if (spriteRenderer == null) return;

        // Production hires residents, while construction uses the dedicated worker role.
        Role visualRole = GetProductionClip() != null ? Role.Worker : role;
        if (!visualAppliedOnce || lastAppliedVisualRole != visualRole)
        {
            if (!visualAppliedOnce && spriteRenderer.transform == transform)
            {
                SpriteRenderer original = spriteRenderer;
                var body = new GameObject("UnitBody");
                body.transform.SetParent(transform, false);
                spriteRenderer = body.AddComponent<SpriteRenderer>();
                spriteRenderer.sharedMaterial = original.sharedMaterial;
                spriteRenderer.sortingLayerID = original.sortingLayerID;
                spriteRenderer.sortingOrder = original.sortingOrder;
                spriteRenderer.enabled = original.enabled;
                original.forceRenderingOff = true;
            }
            visualAppliedOnce = true;
            lastAppliedVisualRole = visualRole;

            Sprite targetSpr = (visualRole == Role.Worker && GetWorkerSprite() != null)
                ? GetWorkerSprite()
                : GetVillagerSprite();
            spriteRenderer.sprite = targetSpr;
            string facing = spriteAnimation?.Facing;
            spriteAnimation = UnitSpriteAnimation.Create(spriteRenderer, visualRole.ToString());
            spriteAnimation?.SetFacing(facing);
            targetSpr = spriteRenderer.sprite;

            if (targetSpr != null)
            {
                float targetHeight = visualRole == Role.Worker ? 0.62f : 0.58f;
                float naturalH = targetSpr.bounds.size.y;
                float uni = naturalH > 0.01f ? (targetHeight / naturalH) : 0.78f;
                baseVisualScale = new Vector3(uni, uni, 1f);
                transform.localScale = baseVisualScale;
            }
            else
            {
                baseVisualScale = new Vector3(0.75f, 0.75f, 1f);
                transform.localScale = baseVisualScale;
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
        if (dead)
        {
            if (spriteAnimation == null || spriteAnimation.AdvanceDeath(Time.deltaTime)) Destroy(gameObject);
            return;
        }
        if (Health <= 0f) return;
        if (!isLocal && hasRemotePosition)
        {
            if (remoteHidden) return;
            Vector2 pos = transform.position;
            Vector2 delta = remotePosition - pos;
            isMoving = delta.sqrMagnitude > 0.0004f;
            if (isMoving)
            {
                spriteAnimation?.Face(delta);
                Vector2 next = Vector2.MoveTowards(pos, remotePosition, moveSpeed * 1.25f * Time.deltaTime);
                transform.position = new Vector3(next.x, next.y, transform.position.z);
            }
            UpdateBodyAnimation(false);
            return;
        }

        // Offline opponents and test bots have no simulation on another client.
        if (!isLocal)
        {
            ApplyRoleVisual();
            UpdateMovement(1.0f);
            UpdateBodyAnimation(working: false);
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
            if (assignedBuilding.IsConstructed() || !assignedBuilding.isLocal)
            {
                Release();
            }
            else
            {
                UpdateMovement(moodSpeedFactor);
                if (!hasArrivedAtBuildSite && AtWorkDestination)
                {
                    hasArrivedAtBuildSite = true;
                    isMoving = false;
                    currentPath.Clear();
                    assignedBuilding.NotifyWorkerArrived(this);
                }
                else if (!hasArrivedAtBuildSite && !isMoving)
                {
                    if (!SetWorkPath(assignedBuilding))
                    {
                        Release();
                    }
                }
                UpdateBodyAnimation(working: hasArrivedAtBuildSite);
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
            hasWorkDestination = false;
            HandleNightSleep(moodSpeedFactor);
            UpdateBodyAnimation(working: false);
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
            if (assignedBuilding.IsProductionPaused || !assignedBuilding.isLocal)
            {
                Release();
                return;
            }

            if (assignedBuilding.IsCurrentlyWorkTime())
            {
                if ((!hasWorkDestination || (!isMoving && !AtWorkDestination)) && Time.time >= nextWorkPathRetryTime)
                {
                    if (!SetWorkPath(assignedBuilding)) nextWorkPathRetryTime = Time.time + 1.5f;
                }
                UpdateMovement(moodSpeedFactor);
                bool working = IsAtWorkplace;
                UpdateBodyAnimation(working);
                UpdateMoodAndStamina(working, sleeping: false, night: isNight);
            }
            else
            {
                hasWorkDestination = false;
                UpdateMovement(moodSpeedFactor);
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
                UpdateBodyAnimation(working: false);
                UpdateMoodAndStamina(working: false, sleeping: false, night: isNight);
            }
            return;
        }

        // 4. Free villager / worker idle wander
        UpdateMovement(moodSpeedFactor);
        UpdateBodyAnimation(working: false);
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

    private void UpdateBodyAnimation(bool working)
    {
        if (isSleepingInBed)
        {
            transform.rotation = Quaternion.identity;
            if (shadowTransform != null && shadowTransform.gameObject.activeSelf) shadowTransform.gameObject.SetActive(false);
            return;
        }

        if (shadowTransform != null && !shadowTransform.gameObject.activeSelf) shadowTransform.gameObject.SetActive(true);

        if (spriteAnimation != null)
        {
            string clip = isMoving ? "Walk" : "Idle";
            if (working && assignedBuilding != null)
            {
                spriteAnimation.Face((Vector2)assignedBuilding.transform.position - (Vector2)transform.position);
                clip = !isOperatingWorker ? "Build" : GetProductionClip() ??
                    (assignedBuilding.data?.productionResourceId == "wüstenfrucht" ? "Gather" : "Idle");
            }
            spriteAnimation.Update(clip);
            return;
        }

        if (isMoving)
        {
            animPhase += Time.deltaTime * 10.5f;
            float tilt = Mathf.Sin(animPhase) * 6.5f;
            float bob = Mathf.Abs(Mathf.Sin(animPhase)) * 0.08f;
            transform.rotation = Quaternion.Euler(0f, 0f, tilt);
            transform.localScale = new Vector3(baseVisualScale.x * (1f - bob * 0.35f), baseVisualScale.y * (1f + bob), baseVisualScale.z);
        }
        else if (working)
        {
            animPhase += Time.deltaTime * 7.5f;
            float swing = Mathf.Sin(animPhase) * 11f;
            transform.rotation = Quaternion.Euler(0f, 0f, swing);
            transform.localScale = baseVisualScale;
        }
        else
        {
            transform.rotation = Quaternion.Lerp(transform.rotation, Quaternion.identity, Time.deltaTime * 10f);
            transform.localScale = Vector3.Lerp(transform.localScale, baseVisualScale, Time.deltaTime * 10f);
        }
    }

    private string GetProductionClip()
    {
        if (!isOperatingWorker) return null;
        return assignedBuilding?.data?.productionResourceId switch
        {
            "holz" => "Chop",
            "stein" or "eisen" or "gold" or "kohle" => "Mine",
            "weizen" => "Harvest",
            _ => null
        };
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
                // Unified 2.35f arrival threshold matches pathfinding access distance so sleepers NEVER get stuck!
                if (assignedSleepHouse.DistanceToFootprint(transform.position) <= 2.35f)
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
                        LeaveBedIfSleeping();
                    }
                }
                else if (!isMoving && Time.time >= nextSleepSearchTime)
                {
                    nextSleepSearchTime = Time.time + 2.0f;
                    Vector2 bedAccess = assignedSleepHouse.GetNearestWalkableAccessPoint(transform.position);
                    if (!SetPathTo(bedAccess))
                    {
                        LeaveBedIfSleeping();
                        isHomelessAtNight = true;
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

    public void ApplyNetworkDeath(object[] data)
    {
        if (dead || isLocal) return;
        // A production worker can still have the logical role Villager.
        role = (Role)(int)data[5];
        ApplyRoleVisual();
        Die(null, data[1] as string, NetEvents.ApplyDeathPose(data, transform));
    }

    private void Die(string cause, string facing = null, float elapsed = 0f)
    {
        if (dead) return;
        dead = true;
        Health = 0f;
        isMoving = false;
        if (isLocal)
            NotificationManager.Instance?.Notify("villager_died", $"Ein Bewohner ist gestorben ({cause}).", 8f, NotificationType.Warning);
        if (cause != null && PhotonNetwork.InRoom)
            NetEvents.RaiseUnitDeath(NetEvents.VillagerDestroy, netId, spriteAnimation?.Facing,
                transform.position, (int)lastAppliedVisualRole);

        VillagerManager.Instance?.NotifyVillagerConverted(this);
        CleanupAllAssignments();
        UnitSpriteAnimation.DisableInteraction(gameObject);
        if (healthBar != null) healthBar.gameObject.SetActive(false);
        if (shadowTransform != null) shadowTransform.gameObject.SetActive(false);
        if (!isLocal) GetComponent<FogMemory>()?.SetLogicalVisible(true);
        if (!gameObject.activeInHierarchy || spriteAnimation == null || !spriteAnimation.BeginDeath(facing, elapsed))
            Destroy(gameObject);
    }

    private void CleanupAllAssignments()
    {
        LeaveBedIfSleeping();

        if (assignedBuilding != null)
        {
            if (isOperatingWorker) assignedBuilding.RemoveOperatingWorker(this);
            else assignedBuilding.UnregisterWorker(this);
            hasWorkDestination = false;
            assignedBuilding = null;
        }
        isOperatingWorker = false;

        if (assignedShip != null)
        {
            Ship s = assignedShip;
            assignedShip = null;
            if (s.assignedCrew == this) s.ReleaseCrew();
        }
    }

    public MoodRateSnapshot GetMoodRateSnapshot()
    {
        bool night = DayNightManager.Instance != null && DayNightManager.Instance.IsNight();
        bool working = IsAtWorkplace && assignedBuilding != null && assignedBuilding.IsCurrentlyWorkTime();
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

    private bool SetWorkPath(BuildingInstance building)
    {
        Vector2 from = transform.position;
        if (building.data.placementRule == PlacementRule.Ship)
        {
            var path = BuildingManager.FindShipBuildPath(from, building);
            if (path.Count == 0) return false;
            workDestination = path[path.Count - 1];
            hasWorkDestination = FollowPath(path);
            return hasWorkDestination;
        }
        hasWorkDestination = false;
        isMoving = false;
        currentPath.Clear();
        if (building.data.placementRule == PlacementRule.LandOnly)
        {
            // Even-sized buildings are centered between tiles. Aim for an actual cell center.
            Vector2 first = (Vector2)building.transform.position -
                new Vector2(building.FootprintWidth - 1, building.FootprintHeight - 1) * 0.5f;
            float best = float.PositiveInfinity;
            for (int x = 0; x < building.FootprintWidth; x++)
            for (int y = 0; y < building.FootprintHeight; y++)
            {
                Vector2 cell = first + new Vector2(x, y);
                float distance = (cell - from).sqrMagnitude;
                if (distance >= best || !BuildingManager.IsWalkable(cell)) continue;
                best = distance;
                workDestination = cell;
            }
            if (float.IsInfinity(best)) return false;
        }
        else
        {
            // Unfinished piers need a walkable shore or pier access point.
            workDestination = building.GetNearestWalkableAccessPoint(from);
            if (!BuildingManager.IsWalkable(workDestination)) return false;
        }

        hasWorkDestination = SetPathTo(workDestination);
        return hasWorkDestination;
    }

    private bool SetPathTo(Vector2 destination)
    {
        return FollowPath(BuildingManager.FindPath(transform.position, destination, 12000));
    }

    private bool FollowPath(List<Vector2> path)
    {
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

        if (spriteAnimation != null)
        {
            spriteAnimation.Face(target - pos);
        }
        else if (spriteRenderer != null && Mathf.Abs(target.x - pos.x) > 0.02f)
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
        return dead || assignedBuilding != null || isOperatingWorker || assignedShip != null || !gameObject.activeSelf;
    }

    public bool AssignToBuild(BuildingInstance building)
    {
        if (building == null || IsBusy()) return false;
        if (!SetWorkPath(building)) return false;

        LeaveBedIfSleeping();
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
        nextWorkPathRetryTime = 0f;
        SetWorkPath(building);
    }

    public void Release()
    {
        if (assignedBuilding != null)
        {
            if (isOperatingWorker) assignedBuilding.RemoveOperatingWorker(this);
            else assignedBuilding.UnregisterWorker(this);
        }
        hasWorkDestination = false;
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
