using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using Photon.Pun;

/// <summary>
/// Completely overhauled Building, House, Production, Barracks, Upgrade, Repair & Combat component.
/// Fixes & Improvements:
/// - True House System: no bogus factory cycle or forced operating worker on houses; proper MaxPop &
///   MaxSoldiers tracking added on build/upgrade AND cleanly removed on demolish/destroy/capture!
/// - House Growth checks TOTAL population ("bevolkerung") vs MaxPopulation, scales with food & comfort,
///   and syncs newborn villagers over Photon!
/// - House Upgrades (Tier 1 -> 2 -> 3) increase beds, population cap, soldier cap, comfort & HP!
/// - Proper Bed Reservation system so villagers don't fight over the same bed!
/// - Building Repair for damaged local structures!
/// - Pause actually stays paused (Update won't re-hire operating workers while paused) and pauses Barracks!
/// - Zero 3-player infinite damage loop, zero MainWarehouse NREs, proper multi-player island capture!
/// - Footprint-edge distance helper so melee soldiers can attack 3x3 warehouses cleanly!
/// </summary>
public class BuildingInstance : MonoBehaviour
{
    public static readonly List<BuildingInstance> AllBuildings = new List<BuildingInstance>();
    private static readonly Dictionary<int, BuildingInstance> buildingByNetId = new Dictionary<int, BuildingInstance>();

    public static BuildingInstance FindByNetId(int id)
    {
        if (id <= 0) return null;
        if (buildingByNetId.TryGetValue(id, out BuildingInstance b) && b != null) return b;
        return null;
    }

    public BuildingData data;
    public int netId;
    public int ownerActorNumber = 1;
    public bool isLocal = true;
    public bool startPreConstructed = false;
    public int footprintWidthOverride = -1;
    public int footprintHeightOverride = -1;

    // ── Health ──
    public int maxHP = 100;
    public int currentHP = 100;
    private GameObject healthBarObj;
    private Transform healthBarFill;
    private Renderer healthBarFillRenderer;
    private Material healthBarBgMat;
    private Material healthBarFillMat;

    // ── Construction ──
    private bool isConstructed = false;
    public float ConstructionProgress { get; private set; }
    internal bool WaitForOwner;
    private bool remoteStarted, remoteCompleted;

    internal void AssignNetId(int id)
    {
        // Reliable start can arrive in the same frame as the spawn, before Start().
        netId = id;
        if (id > 0) buildingByNetId[id] = this;
    }

    internal void SetConstructionPhase(bool finished)
    {
        remoteStarted = true;
        remoteCompleted |= finished;
    }

    private bool FollowingOwner => WaitForOwner && !isLocal && PhotonNetwork.InRoom &&
        PhotonNetwork.CurrentRoom.GetPlayer(ownerActorNumber) != null;
    private readonly List<Villager> assignedWorkers = new List<Villager>();
    private readonly HashSet<Villager> arrivedWorkers = new HashSet<Villager>();
    private bool statsInitialized;

    // ── Production & Schedule ──
    public enum ScheduleMode { Continuous, DayOnly, Leisure }
    public ScheduleMode currentSchedule = ScheduleMode.DayOnly;
    private readonly List<Villager> operatingWorkers = new List<Villager>();
    private float productionTimer = 0f;
    public bool IsProductionPaused { get; private set; }
    public int TotalProduced { get; private set; }
    public float ProductionProgress { get; private set; }
    private GameObject missingResourceWarningObj;

    // ── Housing System ──
    public bool isPreBuiltLodging = false;
    public string displayNameOverride = "";
    public int sleepCapacityOverride = 0;
    public bool isBuilderHut = false;
    public int houseLevel = 1;
    private int appliedSoldierBonus = 0;
    private readonly List<Villager> reservedBeds = new List<Villager>();
    private readonly List<Villager> sleepingVillagers = new List<Villager>();
    private float houseGrowthTimer = 0f;
    public float HouseGrowthProgress { get; private set; }
    public string HouseGrowthStatus { get; private set; } = "";

    // ── Barracks System ──
    public bool spearSelected = true;
    public bool shieldSelected = false;
    public bool swordSelected = false;
    public bool bowSelected = false;

    public int spearSoldierCost = 5;
    public int shieldSoldierCost = 8;
    public int swordSoldierCost = 6;
    public int bowSoldierCost = 7;

    public enum BarracksResource { Wood, Stone, Gold, Iron }
    [System.Serializable]
    public struct QueuedRecruitOrder
    {
        public SoldierType type;
        public BarracksResource material;
        public int cost;
    }

    public BarracksResource selectedResource = BarracksResource.Wood;
    public bool autoRecruit = false;
    public readonly List<SoldierType> recruitQueue = new List<SoldierType>();
    private readonly List<QueuedRecruitOrder> recruitOrderDetails = new List<QueuedRecruitOrder>();
    public SoldierType? currentRecruitingType = null;
    private QueuedRecruitOrder currentRecruitingOrder;
    private float recruitTimer = 0f;
    private const float RecruitDuration = 7f;
    public float RecruitProgress => currentRecruitingType.HasValue ? Mathf.Clamp01(recruitTimer / RecruitDuration) : 0f;

    // Cached renderers & visual state
    private Renderer[] cachedRenderers;
    private Color[] baseRendererColors;
    private bool isDying;
    private bool occupancyRegistered = true;

    // Repair cooldown, Barracks claim lock, Living-world animation & juice
    private float lastRepairTime = -999f;
    private const float RepairCooldownSeconds = 4.0f;
    private static readonly HashSet<Villager> claimedRecruitVillagers = new HashSet<Villager>();
    private Vector3 baseVisualScale = Vector3.one;
    private bool hasBaseVisualScale;
    private float bounceTimer;
    private float damageFlashTimer;
    private float damageSmokeTimer;
    internal float DamageFlashNormalized => Mathf.Clamp01(damageFlashTimer / 0.16f);
    internal float BounceNormalized => Mathf.Clamp01(bounceTimer / 0.28f);
    private SpriteRenderer nightGlowSr;
    private Ship cachedShipComp;
    private float workPulseTimer;

    public float GetRepairCooldownRemaining() => Mathf.Max(0f, (lastRepairTime + RepairCooldownSeconds) - Time.unscaledTime);

    public void PlayPlacementBounce()
    {
        if (!hasBaseVisualScale)
        {
            baseVisualScale = transform.localScale;
            hasBaseVisualScale = true;
        }
        bounceTimer = 0.28f;
    }

    public bool IsHouse
    {
        get
        {
            if (isPreBuiltLodging) return true;
            if (data == null || data.isWarehouseType) return false;
            return data.sleepCapacity > 0 || data.producesVillagers || data.productionResourceId == "bevolkerung";
        }
    }

    public bool ProvidesSleep => GetSleepCapacity() > 0;
    public int FootprintWidth => footprintWidthOverride > 0 ? footprintWidthOverride : (data != null ? Mathf.Max(1, data.width) : 1);
    public int FootprintHeight => footprintHeightOverride > 0 ? footprintHeightOverride : (data != null ? Mathf.Max(1, data.height) : 1);

    private void Awake()
    {
        CacheRenderers();
    }

    private void OnEnable()
    {
        if (!AllBuildings.Contains(this)) AllBuildings.Add(this);
        if (netId > 0) buildingByNetId[netId] = this;
    }

    private void OnDisable()
    {
        AllBuildings.Remove(this);
        if (netId > 0 && buildingByNetId.TryGetValue(netId, out BuildingInstance cur) && cur == this)
            buildingByNetId.Remove(netId);
    }

    /// <summary>
    /// Initializes maxHP & currentHP immediately on spawn so late-join world sync & upgrades
    /// never suffer a Start() execution-order race!
    /// </summary>
    public void InitializeStatsImmediate()
    {
        if (statsInitialized) return;
        statsInitialized = true;
        maxHP = (data != null && data.maxHP > 0) ? data.maxHP : (isPreBuiltLodging ? 2000 : 100);
        currentHP = maxHP;
    }

    private void Start()
    {
        if (netId > 0) buildingByNetId[netId] = this;
        isLocal = ownerActorNumber == NetEvents.LocalActorNumber;

        if (!statsInitialized) InitializeStatsImmediate();
        if (currentHP <= 0 || currentHP > maxHP) currentHP = maxHP;
        if (!hasBaseVisualScale)
        {
            baseVisualScale = transform.localScale;
            hasBaseVisualScale = true;
        }
        cachedShipComp = GetComponent<Ship>();

        CreateHealthBar();
        if (cachedShipComp == null) CreateNightGlowVisual();

        if (isPreBuiltLodging || startPreConstructed)
        {
            isConstructed = true;
            ConstructionProgress = 1f;
            if (isLocal) ApplyHousingBonus();
            ApplyOwnerVisualTint();
            return;
        }

        if (data == null)
        {
            isConstructed = true;
            ConstructionProgress = 1f;
            return;
        }

        // Hide fog revealer until construction completes
        FogRevealer fr = GetComponent<FogRevealer>();
        if (fr != null) fr.enabled = false;

        if (isLocal && VillagerManager.Instance != null)
        {
            VillagerManager.Instance.RequestConstruction(this);
        }

        StartCoroutine(ConstructionRoutine());
    }

    private void OnDestroy()
    {
        if (healthBarBgMat != null) Destroy(healthBarBgMat);
        if (healthBarFillMat != null) Destroy(healthBarFillMat);
        CleanupAllLinks();
    }

    private void CleanupAllLinks()
    {
        if (occupancyRegistered)
        {
            occupancyRegistered = false;
            Ship ship = GetComponent<Ship>();
            // Only unregister footprint if not a ship that already undocked
            if (ship == null || !ship.HasLeftDock)
            {
                BuildingManager.UnregisterOccupancy(transform.position, FootprintWidth, FootprintHeight);
            }
        }

        if (isLocal) RemoveHousingBonus();

        // Release all sleepers & reservations
        for (int i = sleepingVillagers.Count - 1; i >= 0; i--)
        {
            if (sleepingVillagers[i] != null) sleepingVillagers[i].ClearSleepHouseReference();
        }
        sleepingVillagers.Clear();

        for (int i = reservedBeds.Count - 1; i >= 0; i--)
        {
            if (reservedBeds[i] != null) reservedBeds[i].ClearSleepHouseReference();
        }
        reservedBeds.Clear();

        // Release operating & construction workers
        for (int i = operatingWorkers.Count - 1; i >= 0; i--)
        {
            if (operatingWorkers[i] != null) operatingWorkers[i].Release();
        }
        operatingWorkers.Clear();

        for (int i = assignedWorkers.Count - 1; i >= 0; i--)
        {
            if (assignedWorkers[i] != null) assignedWorkers[i].Release();
        }
        assignedWorkers.Clear();

        if (BuildingInfoPanel.Instance != null)
        {
            BuildingInfoPanel.Instance.NotifyBuildingDestroyed(this);
        }
    }

    // ── Update Loop ──────────────────────────────────────────────────────────

    private void Update()
    {
        UpdateLivingVisuals();

        if (!isLocal || !isConstructed || data == null) return;

        // 1. Houses: organic population growth (NO operating worker required!)
        if (IsHouse && !isPreBuiltLodging)
        {
            UpdateHouseGrowth();
            return;
        }

        if (isPreBuiltLodging) return;

        // 2. Barracks recruitment (respects pause!)
        if (data.isBarracks)
        {
            if (!IsProductionPaused) UpdateBarracksRecruitment();
            return;
        }

        // 3. Operating workers (ONLY hire if NOT paused!)
        if (!IsProductionPaused && data.workersNeeded > 0 && operatingWorkers.Count < data.workersNeeded)
        {
            TryHireOperatingWorkers();
        }

        // 4. Resource Production
        if (IsProductionPaused)
        {
            ProductionProgress = 0f;
            SetMissingResourceWarning(false, "");
            return;
        }

        if (string.IsNullOrEmpty(data.productionResourceId) || data.productionAmount <= 0) return;

        // Clean out dead/null workers
        operatingWorkers.RemoveAll(w => w == null);
        if (operatingWorkers.Count < data.workersNeeded)
        {
            ProductionProgress = 0f;
            return;
        }

        if (!IsCurrentlyWorkTime())
        {
            return;
        }

        // Keep progress while the crew returns from a break or night shift.
        for (int i = 0; i < data.workersNeeded; i++)
            if (!operatingWorkers[i].IsAtWorkplace) return;

        bool hasInput = string.IsNullOrEmpty(data.consumedResourceId) || data.consumedAmount <= 0 ||
                        (ResourceManager.Instance != null && ResourceManager.Instance.HasResource(data.consumedResourceId, data.consumedAmount));

        if (!hasInput)
        {
            SetMissingResourceWarning(true, $"{data.consumedResourceId} fehlt!");
            return;
        }
        SetMissingResourceWarning(false, "");

        float interval = Mathf.Max(2f, data.productionInterval);
        productionTimer += Time.deltaTime;
        ProductionProgress = Mathf.Clamp01(productionTimer / interval);

        if (productionTimer >= interval)
        {
            productionTimer = 0f;
            ProductionProgress = 0f;
            TriggerProductionCycle();
        }
    }

    private void LateUpdate()
    {
        // Keep ship health bars upright & hovering above the hull regardless of ship rotation!
        if (healthBarObj != null && cachedShipComp != null)
        {
            healthBarObj.transform.rotation = Quaternion.identity;
            float yOff = Mathf.Max(FootprintWidth, FootprintHeight) * 0.5f + 0.52f;
            healthBarObj.transform.position = transform.position + new Vector3(0f, yOff, -0.35f);
        }
    }

    private void CreateNightGlowVisual()
    {
        if (nightGlowSr != null) return;
        GameObject glowGO = new GameObject("NightLanternGlow");
        glowGO.transform.SetParent(transform, false);
        float invX = Mathf.Abs(transform.localScale.x) > 0.01f ? 1f / transform.localScale.x : 1f;
        float invY = Mathf.Abs(transform.localScale.y) > 0.01f ? 1f / transform.localScale.y : 1f;
        float rad = Mathf.Max(FootprintWidth, FootprintHeight) * 1.15f;
        glowGO.transform.localPosition = new Vector3(0f, -0.05f * invY, -0.04f);
        glowGO.transform.localScale = new Vector3(rad * invX, rad * invY, 1f);

        nightGlowSr = glowGO.AddComponent<SpriteRenderer>();
        nightGlowSr.sprite = CombatVFX.LoadVfxSprite("flare_01") ?? UITheme.CircleSprite;
        nightGlowSr.color = new Color(1f, 0.72f, 0.28f, 0f);
        nightGlowSr.sortingOrder = 19;
        nightGlowSr.enabled = false;
    }

    private void UpdateLivingVisuals()
    {
        // 1. Elastic placement / upgrade / production pulse
        if (hasBaseVisualScale)
        {
            if (bounceTimer > 0f)
            {
                bounceTimer = Mathf.Max(0f, bounceTimer - Time.unscaledDeltaTime);
                float t = 1f - (bounceTimer / 0.28f);
                float overshoot = 1f + Mathf.Sin(t * Mathf.PI) * 0.14f * (1f - t * 0.5f);
                transform.localScale = baseVisualScale * overshoot;
            }
            else if (workPulseTimer > 0f)
            {
                workPulseTimer = Mathf.Max(0f, workPulseTimer - Time.deltaTime);
                float t = 1f - (workPulseTimer / 0.35f);
                float s = 1f + Mathf.Sin(t * Mathf.PI) * 0.055f;
                transform.localScale = new Vector3(baseVisualScale.x * s, baseVisualScale.y * (2f - s), baseVisualScale.z);
            }
            else if ((transform.localScale - baseVisualScale).sqrMagnitude > 0.00001f)
            {
                transform.localScale = baseVisualScale;
            }
        }

        // 2. Hit flash recovery
        if (damageFlashTimer > 0f)
        {
            damageFlashTimer -= Time.unscaledDeltaTime;
            if (damageFlashTimer <= 0f)
            {
                ApplyOwnerVisualTint();
            }
            else
            {
                Color baseCol = GetOwnerTargetTint();
                Color flash = Color.Lerp(baseCol, new Color(1f, 0.38f, 0.30f, 1f), Mathf.Clamp01(damageFlashTimer / 0.16f));
                SetVisualTint(flash);
            }
        }

        // 3. Damage smoke (<50% HP) & fire (<25% HP) for constructed buildings
        if (isConstructed && !isDying && currentHP > 0 && currentHP < maxHP * 0.5f)
        {
            damageSmokeTimer -= Time.deltaTime;
            if (damageSmokeTimer <= 0f)
            {
                float hpPct = (float)currentHP / Mathf.Max(1, maxHP);
                damageSmokeTimer = hpPct < 0.25f ? Random.Range(0.45f, 0.85f) : Random.Range(1.1f, 1.8f);
                CombatVFX.SpawnDamageSmoke(transform.position + new Vector3(Random.Range(-0.4f, 0.4f), Random.Range(-0.2f, 0.4f), 0f), hpPct < 0.25f);
            }
        }

        // 4. Warm night lantern glow synced to DayNightManager
        if (nightGlowSr != null)
        {
            float night = DayNightManager.Instance != null ? DayNightManager.Instance.NightFactor : 0f;
            bool visible = isConstructed && night > 0.06f && (isLocal || FogProjector.IsVisible(transform.position));
            if (nightGlowSr.enabled != visible) nightGlowSr.enabled = visible;
            if (visible)
            {
                float flicker = 0.88f + 0.12f * Mathf.Sin(Time.time * 4.5f + netId * 1.7f);
                nightGlowSr.color = new Color(1.00f, 0.70f, 0.26f, night * 0.34f * flicker);
            }
        }
    }

    // ── House Logic (Beds, Population Cap, Comfort, Growth, Upgrades) ────────

    public string GetDisplayName()
    {
        if (!string.IsNullOrEmpty(displayNameOverride)) return displayNameOverride;
        if (data == null) return gameObject.name;

        if (IsHouse && !isPreBuiltLodging && houseLevel > 1)
        {
            bool isLarge = data.sleepCapacity >= 4 || data.buildingName.Contains("Groß");
            if (!isLarge)
            {
                if (houseLevel == 2) return "Ausgebautes Haus (St. 2)";
                if (houseLevel >= 3) return "Herrenhaus (St. 3)";
            }
            else
            {
                return $"Großes Herrenhaus (St. {houseLevel})";
            }
        }
        return UITheme.GetLocalizedBuildingName(data);
    }

    public int GetSleepCapacity()
    {
        if (sleepCapacityOverride > 0) return sleepCapacityOverride;
        if (data == null) return 0;

        int baseBeds = data.sleepCapacity;
        if (baseBeds <= 0 && (data.producesVillagers || data.productionResourceId == "bevolkerung"))
            baseBeds = data.buildingName.Contains("Groß") ? 4 : 2;

        if (baseBeds <= 0) return 0;
        // Each upgrade adds +2 beds (+3 for large houses)
        int perLevel = baseBeds >= 4 ? 3 : 2;
        return baseBeds + (houseLevel - 1) * perLevel;
    }

    public int GetHousePopCapBonus() => GetSleepCapacity();

    // Preserve the existing military balance independently of residential capacity.
    private int GetMilitaryHousingValue()
    {
        if (isPreBuiltLodging) return 8;
        if (!IsHouse || data == null) return 0;

        int basePop = data.productionResourceId == "bevolkerung" && data.productionAmount > 0
            ? data.productionAmount
            : (GetSleepCapacity() * 2);

        int bonusPerLevel = basePop >= 10 ? 6 : 4;
        return basePop + (houseLevel - 1) * bonusPerLevel;
    }

    public int GetHouseSoldierCapBonus()
    {
        int popBonus = GetMilitaryHousingValue();
        if (popBonus <= 0) return 0;
        return Mathf.Max(2, popBonus / 2);
    }

    public float GetSleepMoodRecovery()
    {
        // Higher tier houses give better rest & comfort recovery!
        int cap = GetSleepCapacity();
        if (cap >= 7) return 0.45f;
        if (cap >= 5) return 0.34f;
        if (cap >= 3) return 0.25f;
        return 0.18f;
    }

    public float GetHouseComfortMultiplier()
    {
        float mood = VillagerManager.Instance != null ? VillagerManager.Instance.globalMood : 60f;
        float moodFactor = Mathf.Lerp(0.45f, 1.45f, Mathf.Clamp01(mood / 100f));
        float levelFactor = 1f + (houseLevel - 1) * 0.25f;
        bool hasLuxury = Player_UI.Instance != null &&
                         (Player_UI.Instance.GetResource("fleisch") > 0 || Player_UI.Instance.GetResource("wüstenfrucht") > 0);
        return moodFactor * levelFactor * (hasLuxury ? 1.15f : 1.0f);
    }

    private void ApplyHousingBonus()
    {
        if (!IsHouse || Player_UI.Instance == null) return;

        int desiredSol = GetHouseSoldierCapBonus();
        int solDelta = desiredSol - appliedSoldierBonus;
        if (solDelta != 0)
        {
            int curMaxSol = Player_UI.Instance.GetMaxResource("soldaten");
            Player_UI.Instance.SetMaxResource("soldaten", Mathf.Max(5, curMaxSol + solDelta));
            appliedSoldierBonus = desiredSol;
        }
    }

    private void RemoveHousingBonus()
    {
        if (Player_UI.Instance == null) return;
        if (appliedSoldierBonus > 0)
        {
            int curMaxSol = Player_UI.Instance.GetMaxResource("soldaten");
            Player_UI.Instance.SetMaxResource("soldaten", Mathf.Max(5, curMaxSol - appliedSoldierBonus));
            appliedSoldierBonus = 0;
        }
    }

    private void UpdateHouseGrowth()
    {
        if (IsProductionPaused)
        {
            HouseGrowthStatus = "Wachstum pausiert";
            return;
        }

        if (Player_UI.Instance == null || VillagerManager.Instance == null) return;

        var villagers = VillagerManager.Instance;
        if (!villagers.CanGrowAt(transform.position, out int totalPop, out int maxPop))
        {
            HouseGrowthStatus = totalPop >= maxPop
                ? $"Alle Betten belegt ({totalPop}/{maxPop})"
                : "Keine freien Betten auf dieser Insel";
            HouseGrowthProgress = 0f;
            return;
        }

        int wheat = Player_UI.Instance.GetResource("weizen");
        if (wheat < 2)
        {
            HouseGrowthStatus = "Benötigt mind. 2 Weizen für Zuwachs";
            return;
        }

        if (VillagerManager.Instance.globalMood < 25f)
        {
            HouseGrowthStatus = "Stimmung zu niedrig (< 25%)";
            return;
        }

        float baseInterval = data.sleepCapacity >= 4 ? 26f : 38f;
        float speedMult = GetHouseComfortMultiplier();
        houseGrowthTimer += Time.deltaTime * speedMult;
        HouseGrowthProgress = Mathf.Clamp01(houseGrowthTimer / baseInterval);
        HouseGrowthStatus = isBuilderHut
            ? $"Bildet neuen Bauarbeiter aus ({Mathf.RoundToInt(HouseGrowthProgress * 100f)}%)"
            : $"Neuer Bewohner wächst heran ({Mathf.RoundToInt(HouseGrowthProgress * 100f)}%)";

        if (houseGrowthTimer >= baseInterval)
        {
            Vector2 spawnPos = FindSafeLandSpawnAroundBuilding(true);
            if (!villagers.CanGrowAt(spawnPos, out _, out _, true)) return;
            houseGrowthTimer = 0f;
            HouseGrowthProgress = 0f;

            // Consume 1 wheat for new citizen
            ResourceManager.Instance?.SpendResource("weizen", 1);

            Villager.Role spawnRole = isBuilderHut ? Villager.Role.Worker : Villager.Role.Villager;
            Villager v = VillagerManager.Instance.SpawnVillagerAt(spawnPos, spawnRole, true);
            TotalProduced++;

            if (v != null && PhotonNetwork.InRoom)
            {
                NetEvents.RaiseReliable(NetEvents.VillagerSpawn, new object[]
                {
                    ownerActorNumber, v.netId, (int)v.role, spawnPos.x, spawnPos.y
                });
            }
        }
    }

    // ── Bed Reservation & Sleepers ──

    public int GetSleepingCount()
    {
        sleepingVillagers.RemoveAll(v => v == null);
        return sleepingVillagers.Count;
    }

    public int GetReservedCount()
    {
        reservedBeds.RemoveAll(v => v == null);
        sleepingVillagers.RemoveAll(v => v == null);
        int count = sleepingVillagers.Count;
        for (int i = 0; i < reservedBeds.Count; i++)
        {
            if (!sleepingVillagers.Contains(reservedBeds[i])) count++;
        }
        return count;
    }

    public bool HasFreeSleepSlot(Villager requester = null)
    {
        int cap = GetSleepCapacity();
        if (cap <= 0 || !isConstructed) return false;
        if (requester != null && (sleepingVillagers.Contains(requester) || reservedBeds.Contains(requester)))
            return true;
        return GetReservedCount() < cap;
    }

    public bool TryReserveBed(Villager v)
    {
        if (v == null || !HasFreeSleepSlot(v)) return false;
        if (!reservedBeds.Contains(v)) reservedBeds.Add(v);
        return true;
    }

    public bool TryRegisterSleeper(Villager v)
    {
        if (v == null || !HasFreeSleepSlot(v)) return false;
        if (!reservedBeds.Contains(v)) reservedBeds.Add(v);
        if (!sleepingVillagers.Contains(v)) sleepingVillagers.Add(v);
        return true;
    }

    public void UnregisterSleeper(Villager v)
    {
        if (v == null) return;
        sleepingVillagers.Remove(v);
        reservedBeds.Remove(v);
    }

    // ── House Upgrade System ──

    public bool CanUpgradeHouse()
    {
        if (!isLocal || !isConstructed || !IsHouse || isPreBuiltLodging || data == null) return false;
        int maxLevel = data.sleepCapacity >= 4 ? 2 : 3;
        return houseLevel < maxLevel;
    }

    public void GetUpgradeCost(out int wood, out int stone, out int iron)
    {
        if (houseLevel == 1)
        {
            wood = 10; stone = 8; iron = 0;
        }
        else
        {
            wood = 16; stone = 14; iron = 5;
        }
    }

    public bool TryUpgradeHouse()
    {
        if (!CanUpgradeHouse() || ResourceManager.Instance == null) return false;
        GetUpgradeCost(out int wood, out int stone, out int iron);
        if (!ResourceManager.Instance.CanAfford(wood, stone, iron, 0))
        {
            NotificationManager.Instance?.Notify("upgrade_cost", $"Nicht genug Rohstoffe für Ausbau ({wood} Holz, {stone} Stein{(iron > 0 ? $", {iron} Eisen" : "")}).", 3f, NotificationType.Warning);
            AudioManager.Instance?.PlayErrorSound();
            return false;
        }

        ResourceManager.Instance.SpendResources(wood, stone, iron, 0);
        ApplyHouseUpgradeInternal(houseLevel + 1, broadcast: true);
        AudioManager.Instance?.PlayCompleteSound(transform.position);
        NotificationManager.Instance?.Notify("house_upgraded", $"{GetDisplayName()} fertiggestellt! (+Betten & Bevölkerungslimit)", 4f, NotificationType.Success);
        return true;
    }

    public void ApplyNetworkUpgrade(int newLevel)
    {
        if (newLevel > houseLevel)
        {
            ApplyHouseUpgradeInternal(newLevel, broadcast: false);
        }
    }

    private void ApplyHouseUpgradeInternal(int newLevel, bool broadcast)
    {
        int levelsGained = Mathf.Max(1, newLevel - houseLevel);
        houseLevel = newLevel;
        int hpGain = 75 * levelsGained;
        maxHP += hpGain;
        currentHP = Mathf.Min(maxHP, currentHP + hpGain);
        UpdateHealthBar();

        // Elastic bounce + golden upgrade celebration instead of collider-warping permanent scale growth!
        PlayPlacementBounce();
        CombatVFX.SpawnHealSparkles(transform.position, true);
        if (isLocal || FogProjector.IsVisible(transform.position))
        {
            FloatingCombatText.Spawn(transform.position + Vector3.up * 0.85f, $"STUFE {houseLevel}!", UITheme.TextGold);
        }

        if (isLocal) ApplyHousingBonus();

        if (broadcast && PhotonNetwork.InRoom)
        {
            NetEvents.RaiseReliable(NetEvents.BuildingUpgrade, new object[] { netId, houseLevel });
        }
    }

    // ── Building Repair System ──

    public bool CanRepair()
    {
        return isLocal && isConstructed && currentHP < maxHP && currentHP > 0;
    }

    public void GetRepairCost(out int wood, out int stone)
    {
        float missingRatio = 1f - ((float)currentHP / Mathf.Max(1, maxHP));
        int baseW = (isPreBuiltLodging || data == null || data.woodCost <= 0) ? 50 : Mathf.Max(4, data.woodCost);
        int baseS = (isPreBuiltLodging || data == null || data.woodCost <= 0) ? 35 : Mathf.Max(2, data.stoneCost);
        wood = Mathf.Max(1, Mathf.CeilToInt(baseW * 0.45f * missingRatio));
        stone = Mathf.Max(0, Mathf.CeilToInt(baseS * 0.45f * missingRatio));
    }

    public bool TryRepair()
    {
        if (!CanRepair() || ResourceManager.Instance == null) return false;
        if (cachedShipComp != null && !cachedShipComp.RepairReady) return false;
        float cd = GetRepairCooldownRemaining();
        if (cd > 0.05f)
        {
            NotificationManager.Instance?.Notify("repair_cd", $"Reparatur bereit in {cd:F1}s.", 2f, NotificationType.Info);
            return false;
        }
        GetRepairCost(out int wood, out int stone);
        if (!ResourceManager.Instance.CanAfford(wood, stone, 0, 0))
        {
            NotificationManager.Instance?.Notify("repair_cost", $"Nicht genug Rohstoffe zur Reparatur ({wood} Holz, {stone} Stein).", 3f, NotificationType.Warning);
            AudioManager.Instance?.PlayErrorSound();
            return false;
        }

        ResourceManager.Instance.SpendResources(wood, stone, 0, 0);
        int healed = maxHP - currentHP;
        currentHP = maxHP;
        if (cachedShipComp != null) cachedShipComp.currentHP = currentHP;
        lastRepairTime = Time.unscaledTime;
        UpdateHealthBar();
        PlayPlacementBounce();
        CombatVFX.SpawnHealSparkles(transform.position, false);
        FloatingCombatText.Spawn(transform.position + Vector3.up * 0.8f, $"+{healed} HP", UITheme.TextPositive);
        AudioManager.Instance?.PlayConstructionSound(transform.position);

        if (PhotonNetwork.InRoom)
        {
            NetEvents.RaiseReliable(NetEvents.BuildingRepair, new object[] { netId, currentHP });
        }
        return true;
    }

    public void ApplyNetworkRepair(int newHP)
    {
        currentHP = Mathf.Clamp(newHP, 1, maxHP);
        if (cachedShipComp != null) cachedShipComp.currentHP = currentHP;
        UpdateHealthBar();
    }

    // ── Construction Coroutine ───────────────────────────────────────────────

    internal void CaptureLocalState(LocalSave.BuildingState s)
    {
        s.schedule = (int)currentSchedule; s.paused = IsProductionPaused; s.builder = isBuilderHut;
        s.production = productionTimer; s.growth = houseGrowthTimer; s.autoRecruit = autoRecruit;
        s.queue = new List<QueuedRecruitOrder>(recruitOrderDetails); s.activeRecruit = currentRecruitingOrder;
        s.recruiting = currentRecruitingType.HasValue; s.recruitTimer = recruitTimer;
    }
    internal void RestoreLocalOwner(int actor)
    {
        ownerActorNumber = actor; isLocal = actor == NetEvents.LocalActorNumber;
        var wh = GetComponent<Warehouse>(); if (wh) wh.SetOwner(isLocal, actor);
        var fr = GetComponent<FogRevealer>(); if (fr) fr.Configure(isLocal, fr.radius);
        var fm = GetComponent<FogMemory>(); if (isLocal && fm) Destroy(fm); else if (!isLocal && !fm) FogMemory.Add(gameObject);
        ApplyOwnerVisualTint();
    }
    internal void RestoreLocalState(LocalSave.BuildingState s)
    {
        if (s.level > 1) { houseLevel = s.level; maxHP += 75 * (s.level - 1); }
        currentHP = Mathf.Clamp(s.hp, 1, maxHP); ConstructionProgress = Mathf.Clamp01(s.construction);
        currentSchedule = (ScheduleMode)s.schedule; IsProductionPaused = s.paused; isBuilderHut = s.builder;
        productionTimer = s.production; houseGrowthTimer = s.growth; autoRecruit = s.autoRecruit;
        recruitOrderDetails.Clear(); recruitQueue.Clear();
        foreach (var order in s.queue) { recruitOrderDetails.Add(order); recruitQueue.Add(order.type); }
        currentRecruitingOrder = s.activeRecruit; currentRecruitingType = s.recruiting ? s.activeRecruit.type : (SoldierType?)null;
        recruitTimer = s.recruitTimer;
        var wh = GetComponent<Warehouse>(); if (wh) wh.currentHealth = currentHP;
    }
    private IEnumerator ConstructionRoutine()
    {
        float buildDuration = data != null ? Mathf.Max(1f, data.buildTime) : 3f;
        int reqWorkers = data != null ? Mathf.Max(0, data.requiredWorkers) : 0;

        foreach (var r in cachedRenderers)
            if (r && r.gameObject.name != "FogMask") r.forceRenderingOff = true;
        var fence = SiteLayer(IslandArt.Fence, "Barricade", 16);
        var clouds = new SpriteRenderer[10];
        for (int i = 0; i < clouds.Length; i++)
        {
            clouds[i] = SiteLayer(IslandArt.Dust, "Construction dust", 17 + i % 2);
            clouds[i].forceRenderingOff = true;
        }

        if (isLocal && reqWorkers > 0)
        {
            // Start building as soon as AT LEAST 1 builder arrives (prevents LargeShip / big buildings
            // from freezing at 0% forever when player only has 1-2 builders!). Extra builders speed it up!
            while (arrivedWorkers.Count < 1)
            {
                arrivedWorkers.RemoveWhere(w => w == null);
                yield return null;
            }
        }

        while (!remoteStarted && FollowingOwner) yield return null;
        if (isLocal && netId > 0 && PhotonNetwork.InRoom)
            NetEvents.RaiseReliable(NetEvents.ConstructionPhase, new object[] { netId, false });

        float elapsed = Mathf.Clamp01(ConstructionProgress) * buildDuration;
        float soundTimer = 0f;
        while (FollowingOwner ? !remoteCompleted : elapsed < buildDuration)
        {
            arrivedWorkers.RemoveWhere(w => w == null);
            float workerSpeedBonus = 1f;
            if (isLocal && reqWorkers > 0)
            {
                int activeBuilders = arrivedWorkers.Count;
                if (activeBuilders <= 0)
                {
                    yield return null;
                    continue;
                }
                workerSpeedBonus = Mathf.Clamp((float)activeBuilders / reqWorkers, 0.55f, 1.35f);
            }
            elapsed += Time.deltaTime * workerSpeedBonus;
            ConstructionProgress = Mathf.Min(FollowingOwner ? .99f : 1f, elapsed / buildDuration);

            soundTimer += Time.deltaTime;
            if (isLocal && soundTimer >= 4.5f && ConstructionProgress < 0.96f)
            {
                soundTimer = 0f;
                AudioManager.Instance?.PlayConstructionSound(transform.position);
            }

            fence.forceRenderingOff = true;
            AnimateClouds(clouds, elapsed, 1f);
            yield return null;
        }

        CompleteConstruction();
        if (isLocal && netId > 0 && PhotonNetwork.InRoom)
            NetEvents.RaiseReliable(NetEvents.ConstructionPhase, new object[] { netId, true });
        Destroy(fence.gameObject);
        for (float fade = 1; fade > 0; fade -= Time.deltaTime * 1.65f)
        {
            AnimateClouds(clouds, elapsed + (1 - fade), fade);
            yield return null;
        }
        foreach (var puff in clouds) if (puff) Destroy(puff.gameObject);
    }

    private SpriteRenderer SiteLayer(Sprite sprite, string label, int order)
    {
        var layer = new GameObject(label).AddComponent<SpriteRenderer>();
        layer.transform.position = transform.position;
        layer.transform.localScale = new Vector3(FootprintWidth, FootprintHeight, 1);
        layer.transform.SetParent(transform, true);
        layer.sprite = sprite;
        layer.sortingOrder = order;
        return layer;
    }

    private void AnimateClouds(SpriteRenderer[] clouds, float time, float opacity)
    {
        for (int i = 0; i < clouds.Length; i++)
        {
            var puff = clouds[i];
            float angle = i * 2.4f + .22f * time;
            float radius = i == 0 ? 0 : .49f + .045f * Mathf.Sin(time * 3 + i);
            float scale = i == 0 ? 1.54f : .91f + .12f * Mathf.Sin(time * 4 + i);
            puff.transform.position = transform.position + new Vector3(
                Mathf.Cos(angle) * radius * FootprintWidth,
                (Mathf.Sin(angle) * radius + (1-opacity)*.48f) * FootprintHeight, 0);
            puff.transform.localScale = new Vector3(scale * FootprintWidth / transform.lossyScale.x,
                scale * FootprintHeight / transform.lossyScale.y, 1);
            puff.forceRenderingOff = false;
            puff.color = new Color(1,1,1,opacity);
        }
    }

    private void CompleteConstruction()
    {
        foreach (var r in cachedRenderers)
            if (r && r.gameObject.name != "FogMask") r.forceRenderingOff = false;
        isConstructed = true;
        ConstructionProgress = 1f;
        ApplyOwnerVisualTint();
        PlayPlacementBounce();

        // Permanently clear covered resource nodes now that construction finished
        RemoveCoveredResourceNodes(broadcast: isLocal);

        // Register completed colony warehouse ownership!
        Warehouse wh = GetComponent<Warehouse>();
        if (wh != null)
        {
            WarehouseManager.Instance?.RegisterWarehouse(wh);
        }

        // Release builders
        for (int i = assignedWorkers.Count - 1; i >= 0; i--)
        {
            if (assignedWorkers[i] != null) assignedWorkers[i].Release();
        }
        assignedWorkers.Clear();
        arrivedWorkers.Clear();

        // Re-enable FogRevealer now that construction finished
        FogRevealer fr = GetComponent<FogRevealer>();
        if (fr != null)
        {
            fr.enabled = true;
            fr.Configure(isLocal, fr.radius);
        }

        CombatVFX.SpawnHealSparkles(transform.position, true);

        if (isLocal)
        {
            AudioManager.Instance?.PlayCompleteSound(transform.position);
            if (IsHouse) ApplyHousingBonus();
            if (data != null && data.isWarehouseType)
            {
                RevealWholeIsland();
                NotificationManager.Instance?.NotifyAt("colony_done", "Neues Lagerhaus errichtet! Du kannst nun auf dieser Insel bauen.", transform.position, 5f, NotificationType.Success);
            }
            if (!IsHouse && !data.isBarracks && data.workersNeeded > 0 && !IsProductionPaused)
            {
                TryHireOperatingWorkers();
            }
        }
    }

    private void RemoveCoveredResourceNodes(bool broadcast)
    {
        float startX = -(FootprintWidth - 1) / 2f;
        float startY = -(FootprintHeight - 1) / 2f;
        Vector2 c = transform.position;
        for (int x = 0; x < FootprintWidth; x++)
        {
            for (int y = 0; y < FootprintHeight; y++)
            {
                IslandManager.RemoveResourceNodeAt(c + new Vector2(startX + x, startY + y), broadcast);
            }
        }
    }

    private void RestoreHiddenResourceNodes()
    {
        float startX = -(FootprintWidth - 1) / 2f;
        float startY = -(FootprintHeight - 1) / 2f;
        Vector2 c = transform.position;
        for (int x = 0; x < FootprintWidth; x++)
        {
            for (int y = 0; y < FootprintHeight; y++)
            {
                IslandManager.SetResourceNodeHidden(c + new Vector2(startX + x, startY + y), false);
            }
        }
    }

    private void RevealWholeIsland()
    {
        Vector2Int origin = BuildingManager.ToGrid(transform.position);
        HashSet<Vector2Int> cells = BuildingManager.FloodFillIsland(origin);
        foreach (Vector2Int c in cells)
        {
            FogProjector.RegisterSingleCell(c);
            if (!IslandManager.IsLand(new Vector2(c.x + 1, c.y)) ||
                !IslandManager.IsLand(new Vector2(c.x - 1, c.y)) ||
                !IslandManager.IsLand(new Vector2(c.x, c.y + 1)) ||
                !IslandManager.IsLand(new Vector2(c.x, c.y - 1)))
            {
                FogProjector.RegisterExploration(new Vector2(c.x, c.y), 2.8f);
            }
        }
    }

    // ── Production Cycle & Workers ───────────────────────────────────────────

    public bool IsConstructed() => isConstructed;
    public bool NeedsMoreWorkers() => !isConstructed && data != null && assignedWorkers.Count < data.requiredWorkers;
    public int GetAssignedWorkerCount() { assignedWorkers.RemoveAll(w => w == null); return assignedWorkers.Count; }
    public int GetOperatingWorkerCount() { operatingWorkers.RemoveAll(w => w == null); return operatingWorkers.Count; }

    public void RegisterWorker(Villager v)
    {
        if (v != null && !assignedWorkers.Contains(v)) assignedWorkers.Add(v);
    }

    public void UnregisterWorker(Villager v)
    {
        if (v == null) return;
        arrivedWorkers.Remove(v);
        if (assignedWorkers.Remove(v))
        {
            // Re-request a replacement builder if still under construction!
            if (!isConstructed && isLocal && VillagerManager.Instance != null)
            {
                VillagerManager.Instance.RequestConstruction(this);
            }
        }
    }

    public void NotifyWorkerArrived(Villager v)
    {
        if (v != null && assignedWorkers.Contains(v))
        {
            arrivedWorkers.Add(v);
        }
    }

    public void RemoveOperatingWorker(Villager v)
    {
        if (v != null) operatingWorkers.Remove(v);
    }

    private void TryHireOperatingWorkers()
    {
        if (IsProductionPaused || VillagerManager.Instance == null || data == null) return;
        operatingWorkers.RemoveAll(w => w == null);

        while (operatingWorkers.Count < data.workersNeeded)
        {
            Villager v = VillagerManager.Instance.GetAvailableVillager(transform.position);
            if (v == null) break;
            operatingWorkers.Add(v);
            v.AssignAsOperatingWorker(this);
        }
    }

    public bool IsCurrentlyWorkTime()
    {
        if (currentSchedule == ScheduleMode.Continuous) return true;
        if (DayNightManager.Instance == null) return true;

        float h = DayNightManager.Instance.currentHour;
        if (currentSchedule == ScheduleMode.DayOnly) return h >= 6f && h < 19f;
        // Leisure: morning + afternoon with midday break
        return (h >= 6f && h < 12f) || (h >= 15f && h < 19f);
    }

    public float GetMoodEfficiency()
    {
        float mood = VillagerManager.Instance != null ? VillagerManager.Instance.globalMood : 60f;
        return Mathf.Lerp(0.4f, 1.15f, Mathf.Clamp01(mood / 100f));
    }

    private void TriggerProductionCycle()
    {
        if (ResourceManager.Instance == null || data == null) return;

        if (!string.IsNullOrEmpty(data.consumedResourceId) && data.consumedAmount > 0)
        {
            if (!ResourceManager.Instance.HasResource(data.consumedResourceId, data.consumedAmount)) return;
            ResourceManager.Instance.SpendResource(data.consumedResourceId, data.consumedAmount);
        }

        int produced = Mathf.Max(1, Mathf.RoundToInt(data.productionAmount * GetMoodEfficiency() * WorldEventSystem.GetProductionMultiplier()));
        ResourceManager.Instance.AddResource(data.productionResourceId, produced);
        TotalProduced += produced;
        workPulseTimer = 0.35f;
        AudioManager.Instance?.PlayProductionSound(transform.position, data.productionResourceId);

        // Crisp zoom-aware world production pop-up
        if (Camera.main != null && Camera.main.orthographicSize <= 34f)
        {
            string resLabel = UITheme.GetResourceDisplayName(data.productionResourceId);
            FloatingCombatText.Spawn(transform.position + Vector3.up * (FootprintHeight * 0.45f + 0.35f), $"+{produced} {resLabel}", UITheme.TextPositive);
        }
    }

    public void ToggleProduction()
    {
        IsProductionPaused = !IsProductionPaused;
        if (IsProductionPaused)
        {
            for (int i = operatingWorkers.Count - 1; i >= 0; i--)
            {
                if (operatingWorkers[i] != null) operatingWorkers[i].Release();
            }
            operatingWorkers.Clear();
            SetMissingResourceWarning(false, "");
        }
        else if (isConstructed && !IsHouse && !data.isBarracks)
        {
            TryHireOperatingWorkers();
        }
    }

    public void ToggleHutType()
    {
        if (!isLocal || !IsHouse || isPreBuiltLodging) return;

        isBuilderHut = !isBuilderHut;

        // Also offer instant conversion of 1 free local villager/worker on the same island if wheat >= 1
        if (VillagerManager.Instance != null && ResourceManager.Instance != null && ResourceManager.Instance.HasResource("weizen", 1))
        {
            Villager target = isBuilderHut
                ? VillagerManager.Instance.GetAvailableVillager(transform.position)
                : VillagerManager.Instance.GetAvailableWorker(transform.position);

            if (target != null && IslandManager.AreOnSameIsland(target.transform.position, transform.position))
            {
                ResourceManager.Instance.SpendResource("weizen", 1);
                target.role = isBuilderHut ? Villager.Role.Worker : Villager.Role.Villager;
                if (PhotonNetwork.InRoom)
                {
                    NetEvents.RaiseReliable(NetEvents.VillagerRoleChange, new object[] { target.netId, (int)target.role });
                }
            }
        }
    }

    // ── Barracks Recruitment ─────────────────────────────────────────────────

    private int GetCostForSoldierType(SoldierType t)
    {
        switch (t)
        {
            case SoldierType.Spear:  return spearSoldierCost;
            case SoldierType.Shield: return shieldSoldierCost;
            case SoldierType.Sword:  return swordSoldierCost;
            case SoldierType.Bow:    return bowSoldierCost;
            default:                 return 5;
        }
    }

    private string GetSelectedBarracksResourceId()
    {
        switch (selectedResource)
        {
            case BarracksResource.Wood:  return "holz";
            case BarracksResource.Stone: return "stein";
            case BarracksResource.Gold:  return "gold";
            case BarracksResource.Iron:  return "eisen";
            default:                     return "holz";
        }
    }

    private WeaponMaterial GetSelectedWeaponMaterial()
    {
        switch (selectedResource)
        {
            case BarracksResource.Wood:  return WeaponMaterial.Wood;
            case BarracksResource.Stone: return WeaponMaterial.Stone;
            case BarracksResource.Gold:  return WeaponMaterial.Gold;
            case BarracksResource.Iron:  return WeaponMaterial.Iron;
            default:                     return WeaponMaterial.Wood;
        }
    }

    public bool CanAffordSoldier(SoldierType type)
    {
        if (ResourceManager.Instance == null) return false;
        return ResourceManager.Instance.HasResource(GetSelectedBarracksResourceId(), GetCostForSoldierType(type));
    }

    public bool CanAffordSoldier()
    {
        SoldierType t = spearSelected ? SoldierType.Spear
                      : shieldSelected ? SoldierType.Shield
                      : swordSelected ? SoldierType.Sword
                      : SoldierType.Bow;
        return CanAffordSoldier(t);
    }

    public void SpendSoldierResources(SoldierType type)
    {
        ResourceManager.Instance?.SpendResource(GetSelectedBarracksResourceId(), GetCostForSoldierType(type));
    }

    public void SpendSoldierResources()
    {
        SoldierType t = spearSelected ? SoldierType.Spear
                      : shieldSelected ? SoldierType.Shield
                      : swordSelected ? SoldierType.Sword
                      : SoldierType.Bow;
        SpendSoldierResources(t);
    }

    public bool OrderSoldier(SoldierType type)
    {
        if (!isLocal || !isConstructed || data == null || !data.isBarracks) return false;

        if (Player_UI.Instance != null)
        {
            int curSol = Player_UI.Instance.GetResource("soldaten") + recruitQueue.Count + (currentRecruitingType.HasValue ? 1 : 0);
            int maxSol = Player_UI.Instance.GetMaxResource("soldaten");
            if (curSol >= maxSol)
            {
                NotificationManager.Instance?.Notify("sol_cap", $"Soldatenlimit erreicht ({maxSol}). Baue mehr Häuser!", 3f, NotificationType.Warning);
                AudioManager.Instance?.PlayErrorSound();
                return false;
            }
        }

        if (!CanAffordSoldier(type))
        {
            NotificationManager.Instance?.Notify("sol_cost", $"Nicht genug {GetSelectedBarracksResourceId()} für {type}-Soldat!", 3f, NotificationType.Warning);
            AudioManager.Instance?.PlayErrorSound();
            return false;
        }

        int paidCost = GetCostForSoldierType(type);
        BarracksResource paidMat = selectedResource;
        SpendSoldierResources(type);
        recruitQueue.Add(type);
        recruitOrderDetails.Add(new QueuedRecruitOrder { type = type, material = paidMat, cost = paidCost });
        return true;
    }

    public void CancelQueuedSoldier(int index)
    {
        if (index < 0 || index >= recruitQueue.Count) return;
        recruitQueue.RemoveAt(index);
        if (index < recruitOrderDetails.Count)
        {
            QueuedRecruitOrder ord = recruitOrderDetails[index];
            recruitOrderDetails.RemoveAt(index);
            ResourceManager.Instance?.AddResource(GetResourceIdForBarracksMaterial(ord.material), ord.cost);
        }
    }

    public void CancelActiveRecruit()
    {
        if (!currentRecruitingType.HasValue) return;
        ResourceManager.Instance?.AddResource(GetResourceIdForBarracksMaterial(currentRecruitingOrder.material), currentRecruitingOrder.cost);
        currentRecruitingType = null;
        recruitTimer = 0f;
    }

    private void RefundActiveAndQueuedOrders()
    {
        CancelActiveRecruit();
        for (int i = recruitQueue.Count - 1; i >= 0; i--) CancelQueuedSoldier(i);
    }

    private static string GetResourceIdForBarracksMaterial(BarracksResource res)
    {
        switch (res)
        {
            case BarracksResource.Wood:  return "holz";
            case BarracksResource.Stone: return "stein";
            case BarracksResource.Gold:  return "gold";
            case BarracksResource.Iron:  return "eisen";
            default:                     return "holz";
        }
    }

    private static WeaponMaterial GetWeaponMaterialForBarracksResource(BarracksResource res)
    {
        switch (res)
        {
            case BarracksResource.Wood:  return WeaponMaterial.Wood;
            case BarracksResource.Stone: return WeaponMaterial.Stone;
            case BarracksResource.Gold:  return WeaponMaterial.Gold;
            case BarracksResource.Iron:  return WeaponMaterial.Iron;
            default:                     return WeaponMaterial.Wood;
        }
    }

    private void UpdateBarracksRecruitment()
    {
        if (!currentRecruitingType.HasValue)
        {
            if (recruitQueue.Count > 0)
            {
                currentRecruitingType = recruitQueue[0];
                recruitQueue.RemoveAt(0);
                if (recruitOrderDetails.Count > 0)
                {
                    currentRecruitingOrder = recruitOrderDetails[0];
                    recruitOrderDetails.RemoveAt(0);
                }
                else
                {
                    currentRecruitingOrder = new QueuedRecruitOrder { type = currentRecruitingType.Value, material = selectedResource, cost = GetCostForSoldierType(currentRecruitingType.Value) };
                }
                recruitTimer = 0f;
            }
            else if (autoRecruit && Player_UI.Instance != null && VillagerManager.Instance != null)
            {
                int curSol = Player_UI.Instance.GetResource("soldaten");
                int maxSol = Player_UI.Instance.GetMaxResource("soldaten");
                int freeVil = Player_UI.Instance.GetResource("dorfbewohner");

                if (curSol < maxSol && freeVil > 1 && VillagerManager.Instance.GetAvailableVillager(transform.position) != null)
                {
                    SoldierType autoType = PickAutoRecruitType();
                    if (CanAffordSoldier(autoType))
                    {
                        int paidCost = GetCostForSoldierType(autoType);
                        BarracksResource paidMat = selectedResource;
                        SpendSoldierResources(autoType);
                        currentRecruitingType = autoType;
                        currentRecruitingOrder = new QueuedRecruitOrder { type = autoType, material = paidMat, cost = paidCost };
                        recruitTimer = 0f;
                    }
                }
            }
        }

        if (!currentRecruitingType.HasValue) return;

        // Require an available free villager on this island to train
        Villager candidate = VillagerManager.Instance != null
            ? VillagerManager.Instance.GetAvailableVillager(transform.position)
            : null;
        if (candidate == null) return;

        recruitTimer += Time.deltaTime * WorldEventSystem.GetTrainingSpeedMultiplier();
        if (recruitTimer >= RecruitDuration)
        {
            recruitTimer = 0f;
            QueuedRecruitOrder doneOrder = currentRecruitingOrder;
            currentRecruitingType = null;
            CompleteRecruitment(doneOrder, candidate);
        }
    }

    private SoldierType PickAutoRecruitType()
    {
        List<SoldierType> enabled = new List<SoldierType>();
        if (spearSelected) enabled.Add(SoldierType.Spear);
        if (shieldSelected) enabled.Add(SoldierType.Shield);
        if (swordSelected) enabled.Add(SoldierType.Sword);
        if (bowSelected) enabled.Add(SoldierType.Bow);
        if (enabled.Count == 0) return SoldierType.Spear;
        return enabled[Random.Range(0, enabled.Count)];
    }

    private void CompleteRecruitment(QueuedRecruitOrder order, Villager candidate)
    {
        SoldierType type = order.type;
        if (Player_UI.Instance != null)
        {
            int curSol = Player_UI.Instance.GetResource("soldaten");
            int maxSol = Player_UI.Instance.GetMaxResource("soldaten");
            if (curSol >= maxSol)
            {
                // Refund exact paid material instead of losing resources!
                ResourceManager.Instance?.AddResource(GetResourceIdForBarracksMaterial(order.material), order.cost);
                return;
            }
        }

        Vector2 spawnPos = FindSafeLandSpawnAroundBuilding();
        int newNetId = NetEvents.AllocateNetId();
        WeaponMaterial mat = GetWeaponMaterialForBarracksResource(order.material);

        // Remove converted villager cleanly with atomic claim guard (prevents 2 barracks double-converting 1 villager!)
        if (candidate != null)
        {
            claimedRecruitVillagers.RemoveWhere(v => v == null);
            if (!claimedRecruitVillagers.Add(candidate))
            {
                // Already claimed this frame by another barracks — refund exact paid material
                ResourceManager.Instance?.AddResource(GetResourceIdForBarracksMaterial(order.material), order.cost);
                return;
            }
            if (PhotonNetwork.InRoom)
            {
                NetEvents.RaiseReliable(NetEvents.VillagerDestroy, new object[] { candidate.netId });
            }
            VillagerManager.Instance?.NotifyVillagerConverted(candidate);
            Destroy(candidate.gameObject);
        }

        WeaponMod activeMod = WeaponUpgradeSystem.GetActiveMod(type);
        int activeTier = WeaponUpgradeSystem.GetActiveTier(type);
        if (GameManager.Instance != null)
        {
            GameManager.Instance.SpawnSoldierFromNetwork(newNetId, type, mat, ownerActorNumber, new Vector3(spawnPos.x, spawnPos.y, 0f), activeMod, activeTier);
        }

        Player_UI.Instance?.AddResource("soldaten", 1);
        AudioManager.Instance?.PlayRecruitSound(transform.position);

        if (PhotonNetwork.InRoom)
        {
            NetEvents.RaiseReliable(NetEvents.SoldierSpawn, new object[]
            {
                newNetId, (int)type, (int)mat, ownerActorNumber, spawnPos.x, spawnPos.y, (int)activeMod, activeTier
            });
        }
    }

    public Vector2 FindSafeLandSpawnAroundBuilding(bool sameIsland = false)
    {
        Vector2 center = transform.position;
        int island = sameIsland ? IslandManager.GetIslandIdAt(center) : -1;
        int minR = Mathf.Max(FootprintWidth, FootprintHeight) / 2 + 1;

        for (int r = minR; r <= minR + 4; r++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    if (Mathf.Abs(dx) != r && Mathf.Abs(dy) != r) continue;
                    Vector2 candidate = new Vector2(Mathf.Round(center.x + dx), Mathf.Round(center.y + dy));
                    if (sameIsland && IslandManager.GetIslandIdAt(candidate) != island) continue;
                    if (IslandManager.IsLand(candidate) && !BuildingManager.IsOccupied(candidate))
                    {
                        return candidate;
                    }
                }
            }
        }
        return center + Vector2.down * 1.5f;
    }

    // ── Combat Damage, Footprint Geometry, Capture & Demolish ────────────────

    public Vector2 GetClosestPointOnFootprint(Vector2 fromPoint)
    {
        Vector2 c = transform.position;
        float halfW = FootprintWidth * 0.5f;
        float halfH = FootprintHeight * 0.5f;
        return new Vector2(
            Mathf.Clamp(fromPoint.x, c.x - halfW, c.x + halfW),
            Mathf.Clamp(fromPoint.y, c.y - halfH, c.y + halfH));
    }

    /// <summary>
    /// Returns the nearest walkable land or pier tile on or adjacent to this building's footprint.
    /// Critical for Ships & coastal buildings so builders/villagers can ALWAYS reach them via piers!
    /// </summary>
    public Vector2 GetNearestWalkableAccessPoint(Vector2 fromPoint)
    {
        Vector2 closest = GetClosestPointOnFootprint(fromPoint);
        if (BuildingManager.IsWalkable(closest)) return closest;

        // First pass: check strictly adjacent cells (ring 1 around footprint, e.g. pier touching a Ship!)
        // Second pass: widen to ring 2 only if no ring-1 cell is walkable.
        Vector2 c = transform.position;
        for (int ring = 1; ring <= 2; ring++)
        {
            int minX = Mathf.FloorToInt(c.x - FootprintWidth * 0.5f) - ring;
            int maxX = Mathf.CeilToInt(c.x + FootprintWidth * 0.5f) + ring;
            int minY = Mathf.FloorToInt(c.y - FootprintHeight * 0.5f) - ring;
            int maxY = Mathf.CeilToInt(c.y + FootprintHeight * 0.5f) + ring;

            Vector2 best = closest;
            float bestScore = float.MaxValue;
            bool found = false;

            for (int x = minX; x <= maxX; x++)
            {
                for (int y = minY; y <= maxY; y++)
                {
                    Vector2 cell = new Vector2(x, y);
                    if (!BuildingManager.IsWalkable(cell)) continue;
                    // Strongly prefer cells right next to the footprint, tie-broken by distance to worker
                    float distToFootprint = DistanceToFootprint(cell);
                    float distToWorker = Vector2.Distance(cell, fromPoint);
                    float score = distToFootprint * 4.0f + distToWorker;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = cell;
                        found = true;
                    }
                }
            }

            if (found) return best;
        }

        return closest;
    }

    public float DistanceToFootprint(Vector2 fromPoint)
    {
        return Vector2.Distance(fromPoint, GetClosestPointOnFootprint(fromPoint));
    }

    /// <summary>
    /// Called by local combat (soldiers/ships/towers). Broadcasts damage once (ZERO ping-pong loop!).
    /// </summary>
    public void TakeDamage(int amount, int attackerActor = -1)
    {
        if (amount <= 0 || isDying) return;
        int resolvedAttacker = attackerActor > 0 ? attackerActor : NetEvents.LocalActorNumber;

        ApplyDamageInternal(amount, resolvedAttacker, broadcast: true);
    }

    /// <summary>
    /// Called by GameManager when NetEvents.BuildingDamage arrives from another client. Never re-broadcasts!
    /// </summary>
    public void ApplyNetworkDamage(int amount, int attackerActor)
    {
        if (amount <= 0 || isDying) return;
        ApplyDamageInternal(amount, attackerActor, broadcast: false);
    }

    private void ApplyDamageInternal(int amount, int attackerActor, bool broadcast)
    {
        currentHP = Mathf.Max(0, currentHP - amount);
        if (cachedShipComp != null)
        {
            cachedShipComp.currentHP = currentHP;
            cachedShipComp.RecordHullHit();
        }
        damageFlashTimer = 0.16f;
        UpdateHealthBar();

        // Sync Warehouse mirror health
        Warehouse wh = GetComponent<Warehouse>();
        if (wh != null) wh.currentHealth = currentHP;

        FloatingCombatText.Spawn(transform.position + Vector3.up * 0.8f, $"-{amount}", UITheme.TextNegative);
        CombatVFX.SpawnBuildingHitSparks(transform.position, amount >= 20);

        if (isLocal)
        {
            Player_UI.Instance?.TriggerMinimapPing(transform.position, UITheme.AccentRedHi);
            NotificationManager.Instance?.NotifyAt(
                $"under_attack_{netId}",
                $"{GetDisplayName()} wird angegriffen! ({currentHP}/{maxHP} HP)",
                transform.position,
                6f,
                NotificationType.Combat);

            if (amount >= 18 && Camera.main != null &&
                Vector2.Distance(Camera.main.transform.position, transform.position) < 28f)
            {
                CameraController.Instance?.AddShake(0.18f, 0.16f);
            }
        }

        if (broadcast && PhotonNetwork.InRoom)
        {
            NetEvents.RaiseReliable(NetEvents.BuildingDamage, new object[] { netId, amount, attackerActor });
        }

        if (currentHP <= 0)
        {
            Die(attackerActor, broadcast);
        }
    }

    private void Die(int attackerActor, bool broadcast)
    {
        if (isDying) return;

        // Warehouses (Main & Colony) are CAPTURED at 0 HP and transferred intact at 35% HP!
        if (data != null && data.isWarehouseType)
        {
            int capturer = attackerActor > 0 ? attackerActor : ownerActorNumber;
            if (capturer != ownerActorNumber)
            {
                bool wasLocal = isLocal;
                if (wasLocal) RefundActiveAndQueuedOrders();

                CaptureWarehouseAndIsland(capturer, broadcast);

                if (capturer == NetEvents.LocalActorNumber)
                {
                    NotificationManager.Instance?.NotifyAt("island_cap", "Insel erobert! Lagerhaus & alle Gebäude gehören nun dir!", transform.position, 6f, NotificationType.Success);
                    AudioManager.Instance?.PlayCompleteSound(transform.position);
                }
                else if (wasLocal)
                {
                    NotificationManager.Instance?.NotifyAt("island_lost", "Dein Lagerhaus wurde erobert! Du hast diese Insel verloren!", transform.position, 6f, NotificationType.Combat);
                    AudioManager.Instance?.PlayDemolishSound(transform.position);
                }
                return;
            }
        }

        isDying = true;
        CombatVFX.SpawnBuildingCollapse(transform.position, Mathf.Max(FootprintWidth, FootprintHeight));
        if (Camera.main != null && Vector2.Distance(Camera.main.transform.position, transform.position) < 34f)
        {
            CameraController.Instance?.AddShake(0.32f, 0.25f);
        }

        // Refund active + queued barracks orders if local
        if (isLocal) RefundActiveAndQueuedOrders();
        AudioManager.Instance?.PlayDemolishSound(transform.position);

        if (broadcast && PhotonNetwork.InRoom)
        {
            NetEvents.RaiseReliable(NetEvents.BuildingDestroy, new object[] { netId });
        }

        Destroy(gameObject);
    }

    public void ApplyNetworkDestroy()
    {
        if (isDying) return;
        isDying = true;

        CombatVFX.SpawnBuildingCollapse(transform.position, Mathf.Max(FootprintWidth, FootprintHeight));
        Destroy(gameObject);
    }

    public void ApplyNetworkIslandCapture(int newOwnerActor)
    {
        CaptureWarehouseAndIsland(newOwnerActor, broadcast: false);
    }

    private void CaptureWarehouseAndIsland(int newOwnerActor, bool broadcast)
    {
        if (newOwnerActor <= 0) return;
        bool newOwnerIsLocal = newOwnerActor == NetEvents.LocalActorNumber;

        // Transfer the warehouse itself & restore it to 35% HP so the conqueror holds the island!
        ReleaseBuildingPersonnel(this);
        bool wasLocal = isLocal;
        if (wasLocal && !newOwnerIsLocal) RemoveHousingBonus();

        ownerActorNumber = newOwnerActor;
        isLocal = newOwnerIsLocal;
        isConstructed = true;
        ConstructionProgress = 1f;
        currentHP = Mathf.Max(150, Mathf.RoundToInt(maxHP * 0.35f));

        Warehouse selfWh = GetComponent<Warehouse>();
        if (selfWh != null)
        {
            selfWh.currentHealth = currentHP;
            selfWh.SetOwner(newOwnerIsLocal, newOwnerActor);
        }

        FogRevealer selfFr = GetComponent<FogRevealer>();
        if (selfFr != null)
        {
            selfFr.enabled = true;
            selfFr.Configure(newOwnerIsLocal, selfFr.radius > 0f ? selfFr.radius : 15f);
        }
        FogMemory selfFm = GetComponent<FogMemory>();
        if (newOwnerIsLocal && selfFm != null) Destroy(selfFm);
        else if (!newOwnerIsLocal && selfFm == null) FogMemory.Add(gameObject);

        if (!wasLocal && newOwnerIsLocal)
        {
            ApplyHousingBonus();
            RevealWholeIsland();
        }

        ApplyOwnerVisualTint();
        UpdateHealthBar();
        PlayPlacementBounce();
        CombatVFX.SpawnHealSparkles(transform.position, true);
        FloatingCombatText.Spawn(transform.position + Vector3.up * 1.1f, "EROBERT!", UITheme.TextGold);

        TransferIslandBuildings(newOwnerActor);

        if (broadcast && PhotonNetwork.InRoom)
        {
            NetEvents.RaiseReliable(NetEvents.BuildingCapture, new object[] { netId, newOwnerActor });
        }
    }

    private static void ReleaseBuildingPersonnel(BuildingInstance b)
    {
        if (b == null) return;
        for (int i = b.operatingWorkers.Count - 1; i >= 0; i--)
            if (b.operatingWorkers[i] != null) b.operatingWorkers[i].Release();
        b.operatingWorkers.Clear();

        for (int i = b.assignedWorkers.Count - 1; i >= 0; i--)
            if (b.assignedWorkers[i] != null) b.assignedWorkers[i].Release();
        b.assignedWorkers.Clear();
        b.arrivedWorkers.Clear();

        for (int i = b.sleepingVillagers.Count - 1; i >= 0; i--)
            if (b.sleepingVillagers[i] != null) b.sleepingVillagers[i].ClearSleepHouseReference();
        b.sleepingVillagers.Clear();

        for (int i = b.reservedBeds.Count - 1; i >= 0; i--)
            if (b.reservedBeds[i] != null) b.reservedBeds[i].ClearSleepHouseReference();
        b.reservedBeds.Clear();
    }

    private void TransferIslandBuildings(int newOwnerActor)
    {
        if (newOwnerActor <= 0) return;
        int targetIsland = IslandManager.GetIslandIdAt(transform.position);
        bool newOwnerIsLocal = newOwnerActor == NetEvents.LocalActorNumber;

        for (int i = 0; i < AllBuildings.Count; i++)
        {
            BuildingInstance b = AllBuildings[i];
            if (b == null || b == this) continue;
            if (IslandManager.GetIslandIdAt(b.transform.position) != targetIsland) continue;

            ReleaseBuildingPersonnel(b);
            bool wasLocal = b.isLocal;
            if (wasLocal && !newOwnerIsLocal) b.RemoveHousingBonus();

            b.ownerActorNumber = newOwnerActor;
            b.isLocal = newOwnerIsLocal;
            b.ApplyOwnerVisualTint();
            b.UpdateHealthBar();

            if (!wasLocal && newOwnerIsLocal && b.IsConstructed()) b.ApplyHousingBonus();

            FogRevealer fr = b.GetComponent<FogRevealer>();
            if (fr != null) fr.Configure(newOwnerIsLocal, fr.radius);

            FogMemory fm = b.GetComponent<FogMemory>();
            if (newOwnerIsLocal && fm != null) Destroy(fm);
            else if (!newOwnerIsLocal && fm == null) FogMemory.Add(b.gameObject);

            Warehouse wh = b.GetComponent<Warehouse>();
            if (wh != null) wh.SetOwner(newOwnerIsLocal, newOwnerActor);
        }
    }

    public void Demolish()
    {
        if (!isLocal || isPreBuiltLodging || isDying) return;
        isDying = true;

        // Refund active + queued barracks orders
        RefundActiveAndQueuedOrders();

        // Restore hidden resource nodes if cancelling an unbuilt blueprint!
        if (!isConstructed)
        {
            RestoreHiddenResourceNodes();
        }

        // Refund 100% if unbuilt blueprint, otherwise 50% scaled by remaining HP (including house upgrade costs!)
        if (data != null && ResourceManager.Instance != null)
        {
            float refundRatio = !isConstructed ? 1.0f : (0.5f * ((float)currentHP / Mathf.Max(1, maxHP)));
            int totalW = data.woodCost;
            int totalS = data.stoneCost;
            int totalFe = data.ironCost;
            if (IsHouse && houseLevel >= 2) { totalW += 10; totalS += 8; }
            if (IsHouse && houseLevel >= 3) { totalW += 16; totalS += 14; totalFe += 5; }

            int w = Mathf.FloorToInt(totalW * refundRatio);
            int s = Mathf.FloorToInt(totalS * refundRatio);
            int fe = Mathf.FloorToInt(totalFe * refundRatio);
            int g = Mathf.FloorToInt(data.goldCost * refundRatio);
            if (w > 0) ResourceManager.Instance.AddResource("holz", w);
            if (s > 0) ResourceManager.Instance.AddResource("stein", s);
            if (fe > 0) ResourceManager.Instance.AddResource("eisen", fe);
            if (g > 0) ResourceManager.Instance.AddResource("gold", g);
        }

        CombatVFX.SpawnBuildingCollapse(transform.position, Mathf.Max(FootprintWidth, FootprintHeight) * 0.7f);
        AudioManager.Instance?.PlayDemolishSound(transform.position);

        if (PhotonNetwork.InRoom)
        {
            NetEvents.RaiseReliable(NetEvents.BuildingDestroy, new object[] { netId });
        }

        Destroy(gameObject);
    }

    // ── Health Bar & Visual Styling ──────────────────────────────────────────

    private void CacheRenderers()
    {
        cachedRenderers = GetComponentsInChildren<Renderer>(true);
        baseRendererColors = new Color[cachedRenderers.Length];
        for (int i = 0; i < cachedRenderers.Length; i++)
        {
            if (cachedRenderers[i] is SpriteRenderer sr) baseRendererColors[i] = sr.color;
            else baseRendererColors[i] = Color.white;
        }
    }

    private Color GetOwnerTargetTint()
    {
        if (isLocal) return Color.white;
        Color teamCol = PlayerColorUtility.GetColorForActor(ownerActorNumber, false);
        return Color.Lerp(Color.white, teamCol, 0.42f);
    }

    public void ApplyOwnerVisualTint()
    {
        SetVisualTint(GetOwnerTargetTint());
    }

    private void SetVisualTint(Color tint)
    {
        if (cachedRenderers == null) CacheRenderers();
        for (int i = 0; i < cachedRenderers.Length; i++)
        {
            Renderer r = cachedRenderers[i];
            if (r == null) continue;
            string n = r.gameObject.name;
            if (n == "MaskIndicator" || n == "FogMask" || n == "HP_BG" || n == "HP_Fill" || n == "TowerAttackRange" || n == "NightLanternGlow") continue;

            if (r is SpriteRenderer sr) sr.color = tint;
            else if (r.material != null) r.material.color = tint;
        }
    }

    private void CreateHealthBar()
    {
        if (healthBarObj != null) return;

        healthBarObj = new GameObject("BuildingHealthBar");
        healthBarObj.transform.SetParent(transform, false);
        // Compensate for parent scale so bar always has clean world dimensions
        Vector3 parentScale = transform.localScale;
        float invX = Mathf.Abs(parentScale.x) > 0.01f ? 1f / parentScale.x : 1f;
        float invY = Mathf.Abs(parentScale.y) > 0.01f ? 1f / parentScale.y : 1f;
        healthBarObj.transform.localScale = new Vector3(invX, invY, 1f);
        healthBarObj.transform.localPosition = new Vector3(0f, (FootprintHeight * 0.5f + 0.35f) * invY, -0.35f);

        float barW = Mathf.Clamp(FootprintWidth * 0.9f, 1.0f, 2.8f);
        float barH = 0.16f;

        GameObject bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
        bg.name = "HP_BG";
        bg.transform.SetParent(healthBarObj.transform, false);
        bg.transform.localScale = new Vector3(barW + 0.06f, barH + 0.05f, 1f);
        Destroy(bg.GetComponent<MeshCollider>());
        Renderer bgR = bg.GetComponent<Renderer>();
        Shader s = UITheme.FindSafeShader("Sprites/Default", "Unlit/Color");
        healthBarBgMat = new Material(s);
        healthBarBgMat.color = new Color(0.05f, 0.06f, 0.08f, 0.85f);
        bgR.sharedMaterial = healthBarBgMat;
        bgR.sortingOrder = 40;

        GameObject fill = GameObject.CreatePrimitive(PrimitiveType.Quad);
        fill.name = "HP_Fill";
        fill.transform.SetParent(healthBarObj.transform, false);
        fill.transform.localPosition = new Vector3(0f, 0f, -0.01f);
        fill.transform.localScale = new Vector3(barW, barH, 1f);
        Destroy(fill.GetComponent<MeshCollider>());
        healthBarFillRenderer = fill.GetComponent<Renderer>();
        healthBarFillMat = new Material(s);
        healthBarFillRenderer.sharedMaterial = healthBarFillMat;
        healthBarFillRenderer.sortingOrder = 41;
        healthBarFill = fill.transform;

        UpdateHealthBar();
    }

    public void UpdateHealthBar()
    {
        if (healthBarObj == null || healthBarFill == null) return;

        bool damaged = currentHP < maxHP;
        // Show bar logically when damaged OR on enemy buildings; hide renderers immediately if enemy is in fog
        // so FogMemory can smoothly reveal them the instant the player scouts the enemy!
        healthBarObj.SetActive(damaged || !isLocal);
        if (!isLocal && !FogProjector.IsVisible(transform.position))
        {
            foreach (Renderer r in healthBarObj.GetComponentsInChildren<Renderer>(true))
                if (r != null) r.enabled = false;
        }

        float pct = Mathf.Clamp01((float)currentHP / Mathf.Max(1, maxHP));
        float barW = Mathf.Clamp(FootprintWidth * 0.9f, 1.0f, 2.8f);
        healthBarFill.localScale = new Vector3(barW * pct, 0.16f, 1f);
        healthBarFill.localPosition = new Vector3(-barW * (1f - pct) * 0.5f, 0f, -0.01f);

        if (healthBarFillMat != null)
        {
            healthBarFillMat.color = isLocal
                ? Color.Lerp(UITheme.TextNegative, UITheme.TextPositive, pct)
                : PlayerColorUtility.GetColorForActor(ownerActorNumber, false);
        }
    }

    private void SetMissingResourceWarning(bool show, string msg)
    {
        if (!show || !isLocal)
        {
            if (missingResourceWarningObj != null) missingResourceWarningObj.SetActive(false);
            return;
        }

        if (missingResourceWarningObj == null)
        {
            missingResourceWarningObj = new GameObject("MissingResourceBadge");
            missingResourceWarningObj.transform.SetParent(transform, false);
            Vector3 ps = transform.localScale;
            float invX = Mathf.Abs(ps.x) > 0.01f ? 1f / ps.x : 1f;
            float invY = Mathf.Abs(ps.y) > 0.01f ? 1f / ps.y : 1f;
            missingResourceWarningObj.transform.localScale = new Vector3(invX * 0.12f, invY * 0.12f, 1f);
            missingResourceWarningObj.transform.localPosition = new Vector3(0f, (FootprintHeight * 0.5f + 0.65f) * invY, -0.4f);

            TextMesh tm = missingResourceWarningObj.AddComponent<TextMesh>();
            tm.fontSize = 36;
            tm.alignment = TextAlignment.Center;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.color = UITheme.TextWarning;
            MeshRenderer mr = missingResourceWarningObj.GetComponent<MeshRenderer>();
            if (mr != null) mr.sortingOrder = 45;
        }

        missingResourceWarningObj.SetActive(true);
        TextMesh text = missingResourceWarningObj.GetComponent<TextMesh>();
        if (text != null) text.text = $"[!] {msg}";
    }
}
