using System.Collections.Generic;
using UnityEngine;
using Photon.Pun;

/// <summary>
/// Multi-Warlord Living AI Empire System — works seamlessly in BOTH Solo AND Public/Private Multiplayer Lobbies!
/// - Supports up to 3 concurrent AI Rival Empires configured in Lobby settings (Actors 99, 98, 97):
///   "Korsaren-Lord Varek", "Eisenfürstin Freya", "Sturmkapitän Draken"
/// - In Online Multiplayer: MasterClient simulates all AI brains & broadcasts EVERY building, soldier,
///   weapon-forge upgrade, warship, and movement via standard NetEvents so all human players stay 100% synced!
/// - Seamless Host Migration: TakeOverAsMasterClient() adopts live AI entities if the Host leaves mid-match.
/// - Smart, verified coastal landings: targets real living rival islands & verifies water paths before sailing!
/// </summary>
public class IslandWarlordAI : MonoBehaviour
{
    public const int BaseWarlordActor = 99;
    public const int WarlordActor = 99; // Legacy convenience alias for slot 0
    public const string WarlordName = "Korsaren-Lord Varek";

    private static readonly string[] WarlordNames =
    {
        "Korsaren-Lord Varek",
        "Eisenfürstin Freya",
        "Sturmkapitän Draken"
    };

    public static readonly List<IslandWarlordAI> AllWarlords = new List<IslandWarlordAI>();
    public static IslandWarlordAI Instance => AllWarlords.Count > 0 ? AllWarlords[0] : null;

    public static int GetActorForSlot(int slot) => BaseWarlordActor - Mathf.Clamp(slot, 0, 2);

    public static bool IsWarlordActor(int actor) => actor <= BaseWarlordActor && actor >= BaseWarlordActor - 2;

    public static string GetNameForActor(int actor)
    {
        int slot = BaseWarlordActor - actor;
        if (slot >= 0 && slot < WarlordNames.Length) return WarlordNames[slot];
        return "KI-Korsar";
    }

    public static int ConfiguredMatchAICount { get; private set; }

    public int actorNumber = BaseWarlordActor;
    public string warlordName = WarlordName;

    private int homeIslandIndex = 1;
    private Vector2 homeIslandPos;
    private int aiNetSeq = 500;
    private bool initialized;

    private float buildTimer = 18f;
    private float recruitTimer = 24f;
    private float raidTimer = 135f;
    private float shipStepTimer = 2.5f;
    private readonly Dictionary<string, int> stock = new Dictionary<string, int>();
    private readonly Dictionary<BuildingInstance, float> production = new Dictionary<BuildingInstance, float>();
    private readonly List<BuildingInstance> producers = new List<BuildingInstance>();
    private readonly List<Soldier> boardingParty = new List<Soldier>();
    private BuildingData[] catalog;
    private float economyTimer = 2f, growthTimer, tradeTimer, snapshotTimer;
    private int population = 6, housing, employed, towers, barracks, homeThreat;
    private bool returningHome;
    private float defenseOrderTimer, homeRouteRetry;
    private int colonyTarget = -1;
    private Vector2 homeHarbor = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
    private int Personality => BaseWarlordActor - actorNumber;
    private int currentWeaponTier;

    // Match-randomized signature Weapon Forge paths
    private WeaponMod modSpear;
    private WeaponMod modShield;
    private WeaponMod modSword;
    private WeaponMod modBow;

    private readonly List<Soldier> garrison = new List<Soldier>();
    private readonly List<Soldier> activeRaiders = new List<Soldier>();
    private readonly List<Soldier> outpostGuards = new List<Soldier>();
    private Ship raiderShip;
    private bool raiderShipHeadingToTarget;
    private Vector2 raiderTargetCenter;
    private Vector2 raiderLandingWater;
    private Vector2 raiderLandingBeach;
    private bool raidWaveActive;

    public bool IsActive => initialized && HasLivingWarehouse();
    public int RaidsRepelled { get; private set; }

    private static bool IsOnlineMultiplayer => PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode;
    private static bool HasAISimulationAuthority => !IsOnlineMultiplayer || PhotonNetwork.IsMasterClient;

    private void Awake()
    {
        if (!AllWarlords.Contains(this)) AllWarlords.Add(this);
    }

    private void OnDestroy()
    {
        AllWarlords.Remove(this);
    }

    public static void ResetForNewMatch()
    {
        ConfiguredMatchAICount = 0;
        for (int i = AllWarlords.Count - 1; i >= 0; i--)
        {
            if (AllWarlords[i] != null) Destroy(AllWarlords[i].gameObject);
        }
        AllWarlords.Clear();
    }

    /// <summary>
    /// Spawns deterministic Main Warehouses for all configured AI Warlords on ALL clients,
    /// and starts the live AI simulation brains on Solo or MasterClient!
    /// </summary>
    public static void SpawnWarlordsForMatch(int aiCount)
    {
        ConfiguredMatchAICount = Mathf.Clamp(aiCount, 0, 3);
        if (ConfiguredMatchAICount <= 0 || IslandManager.Instance == null || BuildingManager.Instance == null) return;

        for (int slot = 0; slot < ConfiguredMatchAICount; slot++)
        {
            int actor = GetActorForSlot(slot);
            int islandIdx = GameManager.Instance != null
                ? GameManager.Instance.GetIslandIndexForActor(actor)
                : (slot + 1);
            Vector2 islandPos = IslandManager.Instance.GetIslandPosition(islandIdx);

            // Every client spawns the deterministic AI Main Warehouse locally (identical netId!)
            BuildingManager.Instance.SpawnMainWarehouse(islandPos, false, actor);

            if (HasAISimulationAuthority)
            {
                var go = new GameObject($"IslandWarlordAI_{actor}");
                var ai = go.AddComponent<IslandWarlordAI>();
                ai.Setup(actor, GetNameForActor(actor), islandIdx, slot);
            }
        }
    }

    public static void StartForSoloMatch(int warlordIslandIndex)
    {
        ConfiguredMatchAICount = 1;
        if (IslandManager.Instance == null || BuildingManager.Instance == null) return;
        Vector2 islandPos = IslandManager.Instance.GetIslandPosition(warlordIslandIndex);
        BuildingManager.Instance.SpawnMainWarehouse(islandPos, false, BaseWarlordActor);

        var go = new GameObject($"IslandWarlordAI_{BaseWarlordActor}");
        var ai = go.AddComponent<IslandWarlordAI>();
        ai.Setup(BaseWarlordActor, WarlordName, warlordIslandIndex, 0);
    }

    /// <summary>
    /// Seamless Host Migration: if the MasterClient leaves an online lobby mid-match,
    /// the new MasterClient adopts all living AI Warlords and resumes their brains!
    /// </summary>
    public static void TakeOverAsMasterClient()
    {
        if (!HasAISimulationAuthority || ConfiguredMatchAICount <= 0) return;

        for (int slot = 0; slot < ConfiguredMatchAICount; slot++)
        {
            int actor = GetActorForSlot(slot);
            if (FindByActor(actor) != null) continue;

            int islandIdx = GameManager.Instance != null ? GameManager.Instance.GetIslandIndexForActor(actor) : (slot + 1);
            var go = new GameObject($"IslandWarlordAI_{actor}");
            var ai = go.AddComponent<IslandWarlordAI>();
            ai.AdoptExistingEntities(actor, GetNameForActor(actor), islandIdx, slot);
        }
    }

    public static IslandWarlordAI FindByActor(int actor)
    {
        for (int i = 0; i < AllWarlords.Count; i++)
            if (AllWarlords[i] != null && AllWarlords[i].actorNumber == actor) return AllWarlords[i];
        return null;
    }

    public static void DelayNextRaid(float extraSeconds)
    {
        for (int i = 0; i < AllWarlords.Count; i++)
        {
            var ai = AllWarlords[i];
            if (ai != null) ai.raidTimer = Mathf.Max(ai.raidTimer + extraSeconds, extraSeconds);
        }
    }

    public static void BoostAggression()
    {
        for (int i = 0; i < AllWarlords.Count; i++)
        {
            var ai = AllWarlords[i];
            if (ai != null) ai.raidTimer = Mathf.Min(ai.raidTimer, 35f);
        }
    }

    public static void NotifyAISoldierDied(Soldier s)
    {
        if (s == null || !IsWarlordActor(s.ownerActorNumber)) return;
        var ai = FindByActor(s.ownerActorNumber);
        if (ai == null) return;

        ai.garrison.Remove(s);
        ai.outpostGuards.Remove(s);
        bool wasRaider = ai.activeRaiders.Remove(s);
        if (wasRaider && ai.raidWaveActive && ai.activeRaiders.Count == 0)
        {
            ai.raidWaveActive = false;
            ai.RaidsRepelled++;

            // Only grant local bounty if the player's home island was the raided island (or in Solo)
            bool localDefended = !IsOnlineMultiplayer ||
                (GameManager.Instance != null && Vector2.Distance(ai.raiderTargetCenter, GameManager.Instance.LocalHomeIslandPos) < 28f);
            if (localDefended)
            {
                ResourceManager.Instance?.AddResource("gold", 55);
                ResourceManager.Instance?.AddResource("eisen", 15);
                if (Player_UI.Instance != null)
                {
                    int mood = Player_UI.Instance.GetResource("stimmung");
                    Player_UI.Instance.SetResource("stimmung", Mathf.Min(100, mood + 8));
                }
                NotificationManager.Instance?.Notify(
                    "raid_repelled_" + ai.actorNumber,
                    $"Überfall von {ai.warlordName} abgewehrt! +55 Gold, +15 Eisen, +8% Stimmung!",
                    6f,
                    NotificationType.Success);
                AudioManager.Instance?.PlayCompleteSound(s.transform.position);
            }
        }
    }

    public static void NotifyAIShipSunk(Ship ship)
    {
        if (ship == null || !IsWarlordActor(ship.ownerActorNumber)) return;
        var ai = FindByActor(ship.ownerActorNumber);
        if (ai != null && ai.raiderShip == ship)
        {
            ai.raiderShip = null;
            ai.raiderShipHeadingToTarget = false;
        }

        // Award bounty locally in Solo or when local player's forces were in sight/combat range
        if (!IsOnlineMultiplayer || FogProjector.IsVisible(ship.transform.position))
        {
            ResourceManager.Instance?.AddResource("gold", 90);
            ResourceManager.Instance?.AddResource("eisen", 30);
            FloatingCombatText.Spawn(ship.transform.position + Vector3.up * 0.9f, "+90 Gold  +30 Eisen!", UITheme.TextGold);
            NotificationManager.Instance?.NotifyAt(
                "warlord_ship_sunk_" + ship.netId,
                $"Kriegsschiff von {GetNameForActor(ship.ownerActorNumber)} versenkt! +90 Gold, +30 Eisen!",
                ship.transform.position,
                5f,
                NotificationType.Success);
        }
    }

    private int AllocId()
    {
        int id;
        do { id = actorNumber * 100000 + (++aiNetSeq); }
        while (BuildingInstance.FindByNetId(id) != null || Soldier.FindByNetId(id) != null);
        return id;
    }

    private void PickSignatureMods()
    {
        WeaponMod[] spears  = { WeaponMod.Spear_Halberd, WeaponMod.Spear_Venom, WeaponMod.Spear_Phalanx };
        WeaponMod[] shields = { WeaponMod.Shield_Thorns, WeaponMod.Shield_Fortress, WeaponMod.Shield_Ember };
        WeaponMod[] swords  = { WeaponMod.Sword_Flame, WeaponMod.Sword_Bleed, WeaponMod.Sword_Storm };
        WeaponMod[] bows    = { WeaponMod.Bow_Fire, WeaponMod.Bow_Poison, WeaponMod.Bow_Frost };
        modSpear  = spears[Random.Range(0, spears.Length)];
        modShield = shields[Random.Range(0, shields.Length)];
        modSword  = swords[Random.Range(0, swords.Length)];
        modBow    = bows[Random.Range(0, bows.Length)];
    }

    private void Setup(int actor, string displayName, int islandIndex, int slot)
    {
        if (IslandManager.Instance == null || BuildingManager.Instance == null) return;
        actorNumber = actor;
        warlordName = displayName;
        homeIslandIndex = islandIndex;
        homeIslandPos = IslandManager.Instance.GetIslandPosition(homeIslandIndex);
        PickSignatureMods();

        // Stagger timers slightly across multiple AI warlords so raids don't all hit on the exact same second
        buildTimer = 16f + slot * 7f;
        recruitTimer = 22f + slot * 6f;
        raidTimer = 135f + slot * 42f;

        InitializeEconomy(false);
        // Only a small starting guard; all subsequent soldiers are recruited and paid for.
        SpawnAISoldier(SoldierType.Spear, WeaponMaterial.Wood, homeIslandPos + new Vector2(-3.5f, -3f), false);
        SpawnAISoldier(SoldierType.Sword, WeaponMaterial.Wood, homeIslandPos + new Vector2(3.5f, -3f), false);
        AdvanceBaseConstruction(1);
        SaveEconomy();

        initialized = true;
    }

    private void AdoptExistingEntities(int actor, string displayName, int islandIndex, int slot)
    {
        if (IslandManager.Instance == null) return;
        actorNumber = actor;
        warlordName = displayName;
        homeIslandIndex = islandIndex;
        homeIslandPos = IslandManager.Instance.GetIslandPosition(homeIslandIndex);
        PickSignatureMods();
        aiNetSeq = 5000 + Random.Range(100, 900);
        InitializeEconomy(true);
        raidTimer = 95f + slot * 35f;

        for (int i = 0; i < Soldier.ActiveSoldiers.Count; i++)
        {
            Soldier s = Soldier.ActiveSoldiers[i];
            if (s != null && !s.IsDead && s.ownerActorNumber == actorNumber)
            {
                s.isLocalAI = true;
                if (s.isEmbarked) boardingParty.Add(s);
                else if (IslandManager.GetIslandIdAt(s.Position2D) != homeIslandIndex)
                {
                    if (OwnsIsland(IslandManager.GetIslandIdAt(s.Position2D))) outpostGuards.Add(s);
                    else activeRaiders.Add(s);
                }
                else garrison.Add(s);
                if (s.weaponMod != WeaponMod.None) currentWeaponTier = Mathf.Max(currentWeaponTier, s.weaponModTier);
            }
        }
        for (int i = 0; i < Ship.ActiveShips.Count; i++)
        {
            Ship sh = Ship.ActiveShips[i];
            if (sh != null && sh.currentHP > 0 && sh.ownerActorNumber == actorNumber)
            {
                sh.isLocalAI = true;
                raiderShip = sh;
                homeHarbor = FindHomeHarbor();
            }
        }


        returningHome = raiderShip != null;
        initialized = true;
    }

    internal LocalSave.AIState CaptureLocalState() => new LocalSave.AIState { actor=actorNumber, population=population, tier=currentWeaponTier, seq=aiNetSeq, raids=RaidsRepelled, build=buildTimer, recruit=recruitTimer, raid=raidTimer, stock=LocalSave.Amounts(stock), spear=(int)modSpear, shield=(int)modShield, sword=(int)modSword, bow=(int)modBow };
    internal static void RestoreLocalBrains(int count, List<LocalSave.AIState> states)
    {
        ConfiguredMatchAICount = Mathf.Clamp(count, 0, 3);
        TakeOverAsMasterClient();
        foreach (var state in states)
        {
            var ai = FindByActor(state.actor); if (!ai) continue;
            ai.population = state.population; ai.currentWeaponTier = state.tier; ai.aiNetSeq = Mathf.Max(ai.aiNetSeq,state.seq);
            ai.RaidsRepelled = state.raids; ai.buildTimer = state.build; ai.recruitTimer = state.recruit; ai.raidTimer = state.raid;
            foreach(var entry in state.stock) ai.stock[entry.id]=entry.value;
            ai.modSpear=(WeaponMod)state.spear; ai.modShield=(WeaponMod)state.shield; ai.modSword=(WeaponMod)state.sword; ai.modBow=(WeaponMod)state.bow;
        }
    }
    private void Update()
    {
        if (!initialized || Voyage.Loading || !HasAISimulationAuthority) return;
        if (GameManager.Instance != null && GameManager.Instance.IsMatchEnded) return;
        if (!HasLivingWarehouse()) return;

        int day = DayNightManager.Instance != null ? DayNightManager.Instance.currentDay : 1;

        economyTimer -= Time.deltaTime;
        if (economyTimer <= 0f)
        {
            economyTimer += 2f;
            TickEconomy(2f);
        }

        buildTimer -= Time.deltaTime;
        if (buildTimer <= 0f)
        {
            buildTimer = Random.Range(9f, 15f);
            AdvanceBaseConstruction(day);
        }

        recruitTimer -= Time.deltaTime;
        if (recruitTimer <= 0f)
        {
            recruitTimer = Mathf.Max(7f, 17f - barracks * 2f);
            TryRecruit(day);
            TryUpgradeWeapons(day);
        }

        raidTimer -= Time.deltaTime;
        if (raidTimer <= 0f)
        {
            raidTimer = Random.Range(25f, 40f);
            LaunchAmphibiousRaid(day);
        }

        shipStepTimer -= Time.deltaTime;
        if (shipStepTimer <= 0f)
        {
            shipStepTimer = 2.5f;
            UpdateRaiderShipLogic(day);
        }
    }

    private static readonly string[] ResourceIds = { "holz", "stein", "eisen", "gold", "weizen", "fleisch", "wüstenfrucht" };

    private int Stock(string id) => stock.TryGetValue(id, out int amount) ? amount : 0;
    private void AddStock(string id, int amount) => stock[id] = Mathf.Clamp(Stock(id) + amount, 0, 10000);

    private void InitializeEconomy(bool adopt)
    {
        catalog = Resources.FindObjectsOfTypeAll<BuildingData>();
        int[] initial = { 28, 18, 6, 500, 35, 10, 10 };
        if (PhotonNetwork.InRoom && PhotonNetwork.CurrentRoom != null)
        {
            var props = PhotonNetwork.CurrentRoom.CustomProperties;
            if (props.TryGetValue(LobbySettingsKeys.StartGold, out object gold))
                initial[3] = Mathf.Max(0, System.Convert.ToInt32(gold));
            if (props.TryGetValue(LobbySettingsKeys.StartTimber, out object timber))
            {
                initial[0] = Mathf.Clamp(System.Convert.ToInt32(timber), 25, 500);
                float scale = initial[0] / 50f;
                initial[1] = Mathf.Max(15, Mathf.RoundToInt(18 * scale));
                initial[2] = Mathf.Max(5, Mathf.RoundToInt(6 * scale));
            }
            if (adopt && props.TryGetValue("ai_economy_" + actorNumber, out object saved) &&
                saved is int[] values && values.Length == ResourceIds.Length + 2)
            {
                for (int i = 0; i < ResourceIds.Length; i++) initial[i] = values[i];
                population = values[ResourceIds.Length];
                currentWeaponTier = values[ResourceIds.Length + 1];
            }
        }
        for (int i = 0; i < ResourceIds.Length; i++) stock[ResourceIds[i]] = initial[i];
        // Find canonical resource assets as well, even if they are not yet referenced in the scene.
        Resources.LoadAll<BuildingData>("BuildingData");
        catalog = Resources.FindObjectsOfTypeAll<BuildingData>();
    }

    private void SaveEconomy()
    {
        if (!IsOnlineMultiplayer || !PhotonNetwork.IsMasterClient) return;
        int[] values = new int[ResourceIds.Length + 2];
        for (int i = 0; i < ResourceIds.Length; i++) values[i] = Stock(ResourceIds[i]);
        values[ResourceIds.Length] = population;
        values[ResourceIds.Length + 1] = currentWeaponTier;
        PhotonNetwork.CurrentRoom.SetCustomProperties(new ExitGames.Client.Photon.Hashtable
        {
            { "ai_economy_" + actorNumber, values }
        });
    }

    private bool OwnsBuilding(BuildingInstance b) =>
        b != null && b.ownerActorNumber == actorNumber && b.currentHP > 0 && b.data != null;

    private void TickEconomy(float dt)
    {
        PruneDead(garrison);
        PruneDead(activeRaiders);
        PruneDead(boardingParty);
        PruneDead(outpostGuards);
        bool homeOwned = false;
        int replacement = -1;
        if (WarehouseManager.Instance != null)
            foreach (var w in WarehouseManager.Instance.GetAllWarehouses())
            {
                if (w == null || w.ownerActorNumber != actorNumber) continue;
                int island = IslandManager.GetIslandIdAt(w.transform.position);
                if (island == homeIslandIndex) homeOwned = true;
                if (island >= 0) replacement = island;
            }
        if (!homeOwned && replacement >= 0)
        {
            homeIslandIndex = replacement;
            homeIslandPos = IslandManager.Instance.GetIslandPosition(replacement);
            homeHarbor = FindHomeHarbor();
        }
        for (int i = activeRaiders.Count - 1; i >= 0; i--)
        {
            Soldier unit = activeRaiders[i];
            if (unit == null || unit.IsDead) { activeRaiders.RemoveAt(i); continue; }
            int island = IslandManager.GetIslandIdAt(unit.Position2D);
            if (!OwnsIsland(island)) continue;
            activeRaiders.RemoveAt(i);
            if (island == homeIslandIndex) garrison.Add(unit);
            else outpostGuards.Add(unit);
            unit.stance = SoldierStance.Defensive;
        }
        for (int i = outpostGuards.Count - 1; i >= 0; i--)
        {
            Soldier unit = outpostGuards[i];
            if (unit == null || unit.IsDead) { outpostGuards.RemoveAt(i); continue; }
            int island = IslandManager.GetIslandIdAt(unit.Position2D);
            if (island == homeIslandIndex)
            { outpostGuards.RemoveAt(i); garrison.Add(unit); }
            else if (!OwnsIsland(island))
            { outpostGuards.RemoveAt(i); activeRaiders.Add(unit); unit.stance = SoldierStance.Aggressive; }
        }
        producers.Clear();
        housing = employed = towers = barracks = homeThreat = 0;
        foreach (var b in BuildingInstance.AllBuildings)
        {
            if (!OwnsBuilding(b) || !b.IsConstructed()) continue;
            housing += Mathf.Max(0, b.data.sleepCapacity);
            if (b.data.isDefenseTower) towers++;
            if (b.data.isBarracks) barracks++;
            if (b.data.productionAmount > 0 && !string.IsNullOrEmpty(b.data.productionResourceId) &&
                b.data.productionResourceId != "bevolkerung") producers.Add(b);
        }
        population = Mathf.Min(population, Mathf.Max(2, housing));
        int available = Mathf.Max(0, population - (population > 3 ? 2 : 1));
        // Feed the civilian workforce before allocating labor to mines and farms.
        producers.Sort((a, b) => Stock(a.data.productionResourceId).CompareTo(Stock(b.data.productionResourceId)));
        foreach (var b in producers)
        {
            var d = b.data;
            int workers = Mathf.Max(1, d.workersNeeded);
            if (available < workers || b.IsProductionPaused) continue;
            available -= workers;
            employed += workers;
            production.TryGetValue(b, out float progress);
            progress += dt;
            if (progress >= Mathf.Max(2f, d.productionInterval))
            {
                progress -= Mathf.Max(2f, d.productionInterval);
                if (string.IsNullOrEmpty(d.consumedResourceId) || Stock(d.consumedResourceId) >= d.consumedAmount)
                {
                    if (!string.IsNullOrEmpty(d.consumedResourceId)) AddStock(d.consumedResourceId, -d.consumedAmount);
                    AddStock(d.productionResourceId, d.productionAmount);
                }
            }
            production[b] = progress;
        }
        // Remove destroyed/captured factories from the production ledger.
        var obsolete = new List<BuildingInstance>();
        foreach (var entry in production) if (!OwnsBuilding(entry.Key)) obsolete.Add(entry.Key);
        foreach (var b in obsolete) production.Remove(b);

        growthTimer += dt;
        if (growthTimer >= 40f)
        {
            growthTimer -= 40f;
            int demand = Mathf.Max(1, population / 3);
            int remaining = demand;
            foreach (string food in new[] { "weizen", "fleisch", "wüstenfrucht" })
            {
                int eaten = Mathf.Min(remaining, Stock(food));
                AddStock(food, -eaten);
                remaining -= eaten;
            }
            if (remaining == 0 && population < housing) population++;
            else if (remaining > 0) population = Mathf.Max(2, population - 1);
        }

        Soldier intruder = null;
        float nearest = float.PositiveInfinity;
        foreach (var soldier in Soldier.ActiveSoldiers)
        {
            if (soldier == null || soldier.IsDead || soldier.isEmbarked || soldier.ownerActorNumber == actorNumber ||
                IslandManager.GetIslandIdAt(soldier.Position2D) != homeIslandIndex) continue;
            homeThreat++;
            float dist = (soldier.Position2D - homeIslandPos).sqrMagnitude;
            if (dist < nearest) { nearest = dist; intruder = soldier; }
        }
        defenseOrderTimer -= dt;
        if (intruder != null && defenseOrderTimer <= 0f)
        {
            defenseOrderTimer = 8f;
            int responders = Mathf.Min(garrison.Count, Mathf.Max(2, homeThreat + 1));
            // Leave a reserve unless the island is under heavy attack.
            for (int i = 0; i < responders; i++)
            {
                Soldier defender = garrison[i];
                if (defender == null || defender.isEmbarked) continue;
                defender.stance = SoldierStance.Defensive;
                defender.IssueFocusAttackSoldier(intruder);
            }
        }

        tradeTimer += dt;
        if (tradeTimer >= 25f)
        {
            tradeTimer = 0f;
            // Small, paid import orders let biomes lacking an ore or food node remain viable.
            foreach (string id in new[] { "holz", "stein", "eisen", "weizen" })
            {
                int reserve = id == "weizen" ? 9 : 12;
                if (Stock(id) >= reserve || CountProduction(id) > 0) continue;
                int price = id == "eisen" ? 4 : 2;
                int amount = Mathf.Min(reserve - Stock(id), Mathf.Min(5, Stock("gold") / price));
                if (amount <= 0) continue;
                AddStock("gold", -amount * price);
                AddStock(id, amount);
            }
            // Sell only surplus goods at a lower price than the import price.
            foreach (string id in new[] { "holz", "stein", "eisen", "weizen", "fleisch", "wüstenfrucht" })
                if (Stock(id) > 45 && Stock("gold") < 100) { AddStock(id, -5); AddStock("gold", 5); }
        }
        snapshotTimer += dt;
        if (snapshotTimer >= 12f) { snapshotTimer = 0f; SaveEconomy(); }
    }

    private int CountProduction(string id)
    {
        int count = 0;
        foreach (var b in BuildingInstance.AllBuildings)
            if (OwnsBuilding(b) && b.data.productionResourceId == id && b.data.productionAmount > 0) count++;
        return count;
    }

    private bool CanPay(BuildingData d) => Stock("holz") >= d.woodCost && Stock("stein") >= d.stoneCost &&
        Stock("eisen") >= d.ironCost && Stock("gold") >= d.goldCost;

    private void Pay(BuildingData d)
    {
        AddStock("holz", -d.woodCost); AddStock("stein", -d.stoneCost);
        AddStock("eisen", -d.ironCost); AddStock("gold", -d.goldCost);
        SaveEconomy();
    }

    private bool TryBuildProducer(string id, int desired)
    {
        if (CountProduction(id) >= desired) return false;
        BuildingData best = null;
        Vector2 bestPosition = default;
        float bestScore = -1;
        foreach (var d in catalog)
        {
            if (d == null || d.prefab == null || d.placementRule != PlacementRule.LandOnly ||
                d.productionResourceId != id || d.productionAmount <= 0 || !CanPay(d)) continue;
            float score = d.productionAmount / Mathf.Max(2f, d.productionInterval);
            if (score <= bestScore || !TryFindOwnedBuildPosition(d, out Vector2 position)) continue;
            best = d; bestScore = score; bestPosition = position;
        }
        return best != null && BuildPaid(best, bestPosition);
    }

    private bool TryFindOwnedBuildPosition(BuildingData data, out Vector2 position)
    {
        if (TryFindBuildPosition(data, homeIslandIndex, homeIslandPos, out position)) return true;
        if (WarehouseManager.Instance != null)
            foreach (var w in WarehouseManager.Instance.GetAllWarehouses())
            {
                if (w == null || w.ownerActorNumber != actorNumber) continue;
                int island = IslandManager.GetIslandIdAt(w.transform.position);
                if (island >= 0 && island != homeIslandIndex && TryFindBuildPosition(data, island, w.transform.position, out position)) return true;
            }
        return false;
    }

    private void AdvanceBaseConstruction(int day)
    {
        if (CountAIBuildings() >= 26) return;
        if (TryBuildProducer("holz", Stock("holz") < 20 ? 3 : 1)) return;
        if (TryBuildProducer("stein", Stock("stein") < 15 ? 2 : 1)) return;
        if (CountProduction("weizen") + CountProduction("fleisch") + CountProduction("wüstenfrucht") < 1 ||
            Stock("weizen") + Stock("fleisch") + Stock("wüstenfrucht") < 15)
        {
            if (TryBuildProducer("weizen", 2) || TryBuildProducer("wüstenfrucht", 2) || TryBuildProducer("fleisch", 2)) return;
        }
        if (homeThreat > 0 && towers < 3 && TryBuildStructure("Turm", new Vector2(0, -6))) return;
        if (TryBuildProducer("eisen", Stock("eisen") < 15 ? 2 : 1)) return;
        if (barracks == 0 && TryBuildStructure("Kaserne", new Vector2(-5, 2))) return;
        if (housing < Mathf.Min(22, population + 3) && TryBuildStructure("Kleines Haus", Random.insideUnitCircle * 8f)) return;
        if (towers < (Personality == 1 ? 3 : 1) && TryBuildStructure("Turm", Random.insideUnitCircle.normalized * 9f)) return;
        if (Personality == 2 && TryBuildProducer("gold", 2)) return;
        if (day >= 2 && TryBuildProducer("gold", 1)) return;
        if (barracks < 2 && population >= 10 && TryBuildStructure("Kaserne", Random.insideUnitCircle * 9f)) return;
        if (population > employed + 2)
        {
            if (Stock("holz") < 60 && TryBuildProducer("holz", 4)) return;
            if (Stock("stein") < 50 && TryBuildProducer("stein", 3)) return;
            if (Stock("eisen") < 40 && TryBuildProducer("eisen", 3)) return;
            if (Stock("weizen") < 35) TryBuildProducer("weizen", 3);
        }
    }

    private void TryRecruit(int day)
    {
        if (barracks == 0 || population < 4 || population <= employed + 1 ||
            Stock("weizen") + Stock("fleisch") + Stock("wüstenfrucht") < 3) return;
        int wanted = Mathf.Clamp(5 + day + (Personality == 0 ? 2 : 0) + homeThreat, 5, 15);
        if (garrison.Count + activeRaiders.Count + boardingParty.Count + outpostGuards.Count >= wanted) return;
        SoldierType type = SoldierType.Spear;
        int min = int.MaxValue;
        foreach (SoldierType t in new[] { SoldierType.Spear, SoldierType.Sword, SoldierType.Bow, SoldierType.Shield })
        {
            int count = 0;
            foreach (var unit in garrison) if (unit != null && unit.soldierType == t) count++;
            if (count < min) { min = count; type = t; }
        }
        int cost = type == SoldierType.Shield ? 8 : type == SoldierType.Bow ? 7 : type == SoldierType.Sword ? 6 : 5;
        WeaponMaterial material = WeaponMaterial.Wood;
        string resource = "holz";
        if (Stock("eisen") >= cost + 10) { material = WeaponMaterial.Iron; resource = "eisen"; }
        else if (Stock("stein") >= cost + 8) { material = WeaponMaterial.Stone; resource = "stein"; }
        else if (Stock("gold") >= cost + 25) { material = WeaponMaterial.Gold; resource = "gold"; }
        if (Stock(resource) < cost + 5) return;
        Vector2 origin = homeIslandPos;
        foreach (var b in BuildingInstance.AllBuildings)
            if (OwnsBuilding(b) && b.data.isBarracks && b.IsConstructed()) { origin = b.transform.position; break; }
        if (SpawnAISoldier(type, material, origin + Random.insideUnitCircle * 3f, false) == null) return;
        AddStock(resource, -cost);
        population--;
        SaveEconomy();
    }

    private void TryUpgradeWeapons(int day)
    {
        if (barracks == 0 || currentWeaponTier >= 3 || day < 2 + currentWeaponTier * 2) return;
        int iron = 8 + currentWeaponTier * 6, gold = 20 + currentWeaponTier * 15;
        if (Stock("eisen") < iron + 8 || Stock("gold") < gold) return;
        AddStock("eisen", -iron); AddStock("gold", -gold);
        currentWeaponTier++;
        UpgradeAllGarrisonMods();
        SaveEconomy();
    }

    private void LaunchAmphibiousRaid(int day)
    {
        if (raiderShipHeadingToTarget || returningHome || boardingParty.Count > 0 || homeThreat > 0) return;
        if (activeRaiders.Count >= 3 || barracks == 0 || garrison.Count < 4) return;
        bool colonize = day >= 4 && Personality != 0 && population >= 6 && CountOwnedIslands() < 2;
        Vector2 targetCenter = default;
        bool isLocal = false;
        colonyTarget = -1;
        if (colonize)
        {
            for (int i = 0; i < IslandManager.Instance.IslandCount; i++)
            {
                if (IslandClaimed(i)) continue;
                var d = BuildingManager.GetOrCreateColonyWarehouseData();
                if (CanPay(d) && TryFindBuildPosition(d, i, IslandManager.Instance.GetIslandPosition(i), out _))
                { colonyTarget = i; targetCenter = IslandManager.Instance.GetIslandPosition(i); break; }
            }
        }
        if (colonyTarget < 0 && !TryPickRaidTargetIsland(out targetCenter, out isLocal)) return;
        if (!FindLandingPairNearIsland(targetCenter, out Vector2 waterTile, out Vector2 beachTile)) return;
        if (raiderShip == null || raiderShip.currentHP <= 0)
        {
            raiderShip = SpawnAIWarship();
            if (raiderShip == null) return;
            return; // Give the ship its normal construction time.
        }
        if (raiderShip.GetComponent<BuildingInstance>() is BuildingInstance shipBuilding && !shipBuilding.IsConstructed()) return;
        var path = BuildingManager.FindWaterPath(raiderShip.transform.position, waterTile, 60000);
        if (path == null || path.Count == 0) return;
        if (colonyTarget < 0)
        {
            int count = Mathf.Min(Mathf.Min(5, raiderShip.GetSlotCount()), garrison.Count - 2);
            Vector2 musterPoint = FindSafeLand(homeHarbor);
            if (IslandManager.GetIslandIdAt(musterPoint) != homeIslandIndex) return;
            int ready = 0;
            for (int i = garrison.Count - 1; i >= 2 && garrison.Count - 1 - i < count; i--)
            {
                Soldier unit = garrison[i];
                if (unit == null || unit.IsDead || unit.isEmbarked) continue;
                if (Vector2.Distance(unit.Position2D, raiderShip.transform.position) <= 12f) ready++;
                else unit.IssueMoveOrder(musterPoint);
            }
            if (ready < Mathf.Min(2, count)) return;
            int selected = 0;
            for (int i = garrison.Count - 1; i >= 2 && selected < count; i--)
            {
                Soldier unit = garrison[i];
                if (unit == null || unit.IsDead || unit.isEmbarked) continue;
                selected++;
                if (Vector2.Distance(unit.Position2D, raiderShip.transform.position) > 12f)
                {
                    unit.IssueMoveOrder(musterPoint);
                    continue;
                }
                garrison.RemoveAt(i);
                boardingParty.Add(unit);
                SetEmbarked(unit, true);
            }
            if (boardingParty.Count == 0) return;
        }
        raiderTargetCenter = targetCenter;
        raiderLandingWater = waterTile;
        raiderLandingBeach = beachTile;
        raiderShipHeadingToTarget = true;
        raiderShip.MoveTo(waterTile);

        if (isLocal && colonyTarget < 0)
            NotificationManager.Instance?.NotifyAt("warlord_raid_incoming_" + actorNumber,
                $"{warlordName} schickt eine bemannte Flotte zu deiner Küste!", beachTile, 8f, NotificationType.Combat);
    }

    private int CountOwnedIslands()
    {
        int count = 0;
        if (WarehouseManager.Instance != null)
            foreach (var w in WarehouseManager.Instance.GetAllWarehouses())
                if (w != null && w.ownerActorNumber == actorNumber) count++;
        return count;
    }

    private bool OwnsIsland(int island)
    {
        if (island < 0 || WarehouseManager.Instance == null) return false;
        foreach (var w in WarehouseManager.Instance.GetAllWarehouses())
            if (w != null && w.ownerActorNumber == actorNumber && IslandManager.GetIslandIdAt(w.transform.position) == island)
                return true;
        return false;
    }

    private bool IslandClaimed(int island)
    {
        if (WarehouseManager.Instance != null)
            foreach (var w in WarehouseManager.Instance.GetAllWarehouses())
                if (w != null && IslandManager.GetIslandIdAt(w.transform.position) == island) return true;
        return false;
    }

    private bool TryPickRaidTargetIsland(out Vector2 targetCenter, out bool isLocalPlayersIsland)
    {
        targetCenter = default; isLocalPlayersIsland = false;
        if (WarehouseManager.Instance == null) return false;
        float best = float.NegativeInfinity;
        foreach (var w in WarehouseManager.Instance.GetAllWarehouses())
        {
            if (w == null || w.ownerActorNumber == actorNumber) continue;
            Vector2 center = w.transform.position;
            int island = IslandManager.GetIslandIdAt(center);
            int defense = 0;
            foreach (var soldier in Soldier.ActiveSoldiers)
                if (soldier != null && !soldier.IsDead && !soldier.isEmbarked &&
                    soldier.ownerActorNumber == w.ownerActorNumber && IslandManager.GetIslandIdAt(soldier.Position2D) == island)
                    defense++;
            foreach (var b in BuildingInstance.AllBuildings)
                if (b != null && b.currentHP > 0 && b.ownerActorNumber == w.ownerActorNumber &&
                    b.data != null && b.data.isDefenseTower && IslandManager.GetIslandIdAt(b.transform.position) == island) defense += 2;
            float score = -Vector2.Distance(homeIslandPos, center) * .045f - defense * 2f + Random.Range(0f, 6f);
            if (score <= best) continue;
            best = score; targetCenter = center; isLocalPlayersIsland = w.isLocal;
        }
        return !float.IsNegativeInfinity(best);
    }

    private void SetEmbarked(Soldier unit, bool embarked)
    {
        unit.StopOrders();
        unit.SetEmbarkedVisual(embarked);
        if (IsOnlineMultiplayer)
            NetEvents.RaiseReliable(NetEvents.SoldierEmbarked, new object[] { unit.netId, embarked });
    }

    private void UnloadParty(Vector2 beach, bool attack)
    {
        int island = IslandManager.GetIslandIdAt(beach);
        if (island < 0) return;
        var deck = raiderShip != null ? raiderShip.DockTiles(boardingParty.Count) : null;
        bool docked = deck != null && deck.Count > 0;
        for (int i = boardingParty.Count - 1; i >= 0; i--)
        {
            Soldier unit = boardingParty[i];
            if (unit == null || unit.IsDead) { boardingParty.RemoveAt(i); continue; }
            Vector2 pos = docked ? (Vector2)deck[i % deck.Count] : FindSafeLand(beach + Random.insideUnitCircle * 2f);
            if (!docked && (IslandManager.GetIslandIdAt(pos) != island || BuildingManager.IsOccupied(pos))) continue;
            unit.transform.position = new Vector3(pos.x, pos.y, 0f);
            SetEmbarked(unit, false);
            if (IsOnlineMultiplayer)
                NetEvents.RaiseReliable(NetEvents.SoldierMove, new object[] { unit.netId, pos.x, pos.y });
            boardingParty.RemoveAt(i);
            if (attack)
            {
                activeRaiders.Add(unit);
                unit.stance = SoldierStance.Aggressive;
                unit.IssueAttackMoveOrder(raiderTargetCenter);
            }
            else
            {
                garrison.Add(unit);
                unit.stance = SoldierStance.Defensive;
                unit.IssueMoveOrder(FindSafeLand(homeIslandPos + Random.insideUnitCircle * 6f));
            }
        }
    }

    private void UpdateRaiderShipLogic(int day)
    {
        if (raiderShip == null || raiderShip.currentHP <= 0)
        {
            raiderShip = null;
            raiderShipHeadingToTarget = returningHome = false;
            for (int i = boardingParty.Count - 1; i >= 0; i--)
            {
                var unit = boardingParty[i];
                boardingParty.RemoveAt(i);
                if (unit == null || unit.IsDead) continue;
                SetEmbarked(unit, false);
                unit.TakeDamage(unit.currentHealth + 10000f);
            }
            return;
        }
        if (raiderShipHeadingToTarget)
        {
            float dist = Vector2.Distance(raiderShip.transform.position, raiderLandingWater);
            if (dist > 4f && raiderShip.Underway) return;
            raiderShipHeadingToTarget = false;
            if (dist <= 6f)
            {
                if (colonyTarget >= 0)
                {
                    var d = BuildingManager.GetOrCreateColonyWarehouseData();
                    if (!IslandClaimed(colonyTarget) && CanPay(d) &&
                        TryFindBuildPosition(d, colonyTarget, raiderLandingBeach, out Vector2 pos))
                        BuildPaid(d, pos);
                }
                else
                {
                    UnloadParty(raiderLandingBeach, true);
                    raidWaveActive = activeRaiders.Count > 0;
                }
            }
            colonyTarget = -1;
            returningHome = true;
        }
        if (!returningHome) return;
        if (float.IsInfinity(homeHarbor.x) || !BuildingManager.IsNavigableWater(BuildingManager.ToGrid(homeHarbor)) ||
            Vector2.Distance(homeHarbor, homeIslandPos) > 70f)
            homeHarbor = FindHomeHarbor();
        if (Vector2.Distance(raiderShip.transform.position, homeHarbor) <= 4f)
        {
            if (boardingParty.Count > 0) UnloadParty(homeIslandPos, false);
            returningHome = boardingParty.Count > 0;
        }
        else if (!raiderShip.Underway && Time.time >= homeRouteRetry)
        {
            homeRouteRetry = Time.time + 15f;
            raiderShip.MoveTo(homeHarbor);
        }
    }

    private Vector2 FindHomeHarbor()
    {
        // Select coastline toward another island rather than the nearest water (which may be a lake).
        Vector2 best = FindOpenWaterCell(BuildingManager.ToGrid(homeIslandPos), 60);
        float bestDistance = float.PositiveInfinity;
        for (int i = 0; i < IslandManager.Instance.IslandCount; i++)
        {
            if (i == homeIslandIndex) continue;
            Vector2 other = IslandManager.Instance.GetIslandPosition(i);
            Vector2 dir = (other - homeIslandPos).normalized;
            Vector2Int coast = BuildingManager.ToGrid(homeIslandPos);
            // Walk inward from the open ocean until we find the outer coast.
            float length = Vector2.Distance(homeIslandPos, other);
            for (float distance = length * .5f; distance >= 1f; distance -= 1f)
            {
                Vector2Int cell = BuildingManager.ToGrid(homeIslandPos + dir * distance);
                if (IslandManager.GetIslandIdAt(cell) != homeIslandIndex) continue;
                coast = BuildingManager.ToGrid((Vector2)cell + dir * 3f);
                if (BuildingManager.IsNavigableWater(coast) && length < bestDistance)
                { best = coast; bestDistance = length; }
                break;
            }
        }
        return best;
    }

    private Ship SpawnAIWarship()
    {
        if (BuildingManager.Instance == null) return null;
        BuildingData shipData = Resources.Load<BuildingData>("BuildingData/LargeShip");
        if (shipData == null || !CanPay(shipData)) return null;
        Vector2Int shoreWater = BuildingManager.ToGrid(FindHomeHarbor());
        if (!BuildingManager.IsNavigableWater(shoreWater)) return null;
        homeHarbor = shoreWater;
        int id = AllocId();
        var bi = BuildingManager.Instance.SpawnBuilding(shipData, homeHarbor, false, 0, -1, -1, actorNumber, id, false);
        if (bi == null) return null;
        Pay(shipData);
        BroadcastAIBuilding(shipData.buildingName, homeHarbor, bi.FootprintWidth, bi.FootprintHeight, id);
        Ship ship = bi.GetComponent<Ship>();
        if (ship != null)
        {
            ship.isLocal = false;
            ship.isLocalAI = true;
            ship.ownerActorNumber = actorNumber;
            ship.HasLeftDock = true;
            BuildingManager.UnregisterOccupancy(ship.transform.position, bi.FootprintWidth, bi.FootprintHeight);
        }
        return ship;
    }

    private bool TryBuildStructure(string name, Vector2 offset)
    {
        BuildingData data = BuildingManager.Instance.GetBuildingDataByName(name);
        return data != null && CanPay(data) &&
            TryFindBuildPosition(data, homeIslandIndex, homeIslandPos + offset, out Vector2 pos) && BuildPaid(data, pos);
    }

    private bool BuildPaid(BuildingData data, Vector2 pos)
    {
        if (!CanPay(data)) return false;
        int id = AllocId();
        var bi = BuildingManager.Instance.SpawnBuilding(data, pos, false, 0, -1, -1, actorNumber, id, false);
        if (bi == null) return false;
        Pay(data);
        BroadcastAIBuilding(data.buildingName, pos, bi.FootprintWidth, bi.FootprintHeight, id);
        return true;
    }

    private static bool TryFindBuildPosition(BuildingData data, int island, Vector2 preferred, out Vector2 position)
    {
        position = default;
        var cells = IslandManager.GetIslandCells(island);
        if (cells == null) return false;
        float best = float.PositiveInfinity;
        int w = Mathf.Max(1, data.width), h = Mathf.Max(1, data.height);
        foreach (var start in cells)
        {
            Vector2 center = (Vector2)start + new Vector2((w - 1) * .5f, (h - 1) * .5f);
            float score = (center - preferred).sqrMagnitude;
            if (score >= best) continue;
            bool valid = true, found = data.requiredResourceType == ResourceType.None;
            for (int x = 0; x < w && valid; x++)
            for (int y = 0; y < h; y++)
            {
                Vector2Int cell = start + new Vector2Int(x, y);
                if (IslandManager.GetIslandIdAt(cell) != island || !IslandManager.IsLand(cell) || BuildingManager.IsOccupied(cell))
                { valid = false; break; }
                ResourceType resource = IslandManager.GetResourceType(cell);
                if (resource != ResourceType.None && (data.requiredResourceType == ResourceType.None || resource != data.requiredResourceType))
                { valid = false; break; }
                if (resource == data.requiredResourceType) found = true;
            }
            if (valid && found) { best = score; position = center; }
        }
        return !float.IsPositiveInfinity(best);
    }

    private void BroadcastAIBuilding(string bName, Vector2 pos, int w, int h, int netId)
    {
        if (!IsOnlineMultiplayer || !PhotonNetwork.IsMasterClient) return;
        NetEvents.RaiseReliable(NetEvents.BuildingSpawn, new object[] { bName, pos, 0, w, h, actorNumber, netId, false });
        // AI buildings complete through the same timed construction coroutine on each client.
    }

    private Soldier SpawnAISoldier(SoldierType type, WeaponMaterial mat, Vector2 preferredPos, bool isRaider)
    {
        if (GameManager.Instance == null) return null;
        Vector2 safe = FindSafeLand(preferredPos);
        if (!IslandManager.IsLand(safe) || BuildingManager.IsOccupied(safe)) return null;
        WeaponMod mod = GetWarlordModFor(type);
        int tier = Mathf.Max(1, currentWeaponTier);
        int sid = AllocId();

        Soldier s = GameManager.Instance.SpawnSoldierFromNetwork(
            sid, type, mat, actorNumber, new Vector3(safe.x, safe.y, 0f), mod, tier);
        if (s != null)
        {
            s.isLocalAI = true;
            s.stance = isRaider ? SoldierStance.Aggressive : SoldierStance.Defensive;
            if (isRaider) activeRaiders.Add(s);
            else garrison.Add(s);

            if (IsOnlineMultiplayer && PhotonNetwork.IsMasterClient)
            {
                NetEvents.RaiseReliable(NetEvents.SoldierSpawn, new object[]
                {
                    sid, (int)type, (int)mat, actorNumber, safe.x, safe.y, (int)mod, tier
                });
            }
        }
        return s;
    }

    private void UpgradeAllGarrisonMods()
    {
        bool broadcast = IsOnlineMultiplayer && PhotonNetwork.IsMasterClient;
        PruneDead(garrison);
        for (int i = 0; i < garrison.Count; i++)
        {
            Soldier s = garrison[i];
            s.ApplyWeaponMod(GetWarlordModFor(s.soldierType), currentWeaponTier, broadcast: broadcast);
        }
        PruneDead(activeRaiders);
        foreach (var s in activeRaiders)
            s.ApplyWeaponMod(GetWarlordModFor(s.soldierType), currentWeaponTier, broadcast: broadcast);
        PruneDead(boardingParty);
        foreach (var s in boardingParty)
            s.ApplyWeaponMod(GetWarlordModFor(s.soldierType), currentWeaponTier, broadcast: broadcast);
        PruneDead(outpostGuards);
        foreach (var s in outpostGuards)
            s.ApplyWeaponMod(GetWarlordModFor(s.soldierType), currentWeaponTier, broadcast: broadcast);
    }

    private WeaponMod GetWarlordModFor(SoldierType t)
    {
        if (currentWeaponTier <= 0) return WeaponMod.None;
        return t switch
        {
            SoldierType.Spear  => modSpear,
            SoldierType.Shield => modShield,
            SoldierType.Sword  => modSword,
            SoldierType.Bow    => modBow,
            _ => WeaponMod.None
        };
    }

    private bool HasLivingWarehouse()
    {
        if (WarehouseManager.Instance == null) return false;
        foreach (var w in WarehouseManager.Instance.GetAllWarehouses())
            if (w != null && w.ownerActorNumber == actorNumber) return true;
        return false;
    }

    private int CountAIBuildings()
    {
        int c = 0;
        for (int i = 0; i < BuildingInstance.AllBuildings.Count; i++)
        {
            var b = BuildingInstance.AllBuildings[i];
            if (b != null && b.ownerActorNumber == actorNumber && b.currentHP > 0) c++;
        }
        return c;
    }

    private static void PruneDead(List<Soldier> list)
    {
        for (int i = list.Count - 1; i >= 0; i--)
            if (list[i] == null || list[i].IsDead) list.RemoveAt(i);
    }

    private static Vector2Int FindOpenWaterCell(Vector2Int origin, int maxRadius)
    {
        Vector2Int nearest = BuildingManager.FindNearestWaterCell(origin, maxRadius);
        if (!BuildingManager.IsNavigableWater(nearest)) return nearest;

        // Step 1-2 tiles into open water so 2x3 Warships never spawn wedged against the beach!
        for (int r = 1; r <= 6; r++)
        {
            for (int dx = -r; dx <= r; dx++)
            for (int dy = -r; dy <= r; dy++)
            {
                if (Mathf.Abs(dx) != r && Mathf.Abs(dy) != r) continue;
                Vector2Int c = nearest + new Vector2Int(dx, dy);
                if (BuildingManager.IsNavigableWater(c) &&
                    BuildingManager.IsNavigableWater(c + Vector2Int.right) &&
                    BuildingManager.IsNavigableWater(c + Vector2Int.left) &&
                    BuildingManager.IsNavigableWater(c + Vector2Int.up) &&
                    BuildingManager.IsNavigableWater(c + Vector2Int.down))
                {
                    return c;
                }
            }
        }
        return nearest;
    }

    private static Vector2 FindSafeLand(Vector2 preferred, int w = 1, int h = 1, bool avoidResources = false)
    {
        Vector2Int p = BuildingManager.ToGrid(preferred);
        for (int r = 0; r <= 12; r++)
        {
            for (int dx = -r; dx <= r; dx++)
            for (int dy = -r; dy <= r; dy++)
            {
                if (r > 0 && Mathf.Abs(dx) != r && Mathf.Abs(dy) != r) continue;
                Vector2Int c = new Vector2Int(p.x + dx, p.y + dy);
                if (IsFootprintFreeLand(c, w, h, avoidResources)) return new Vector2(c.x, c.y);
            }
        }
        return preferred;
    }

    private static bool IsFootprintFreeLand(Vector2Int center, int w, int h, bool avoidResources)
    {
        float sx = -(w - 1) * 0.5f;
        float sy = -(h - 1) * 0.5f;
        for (int x = 0; x < w; x++)
        for (int y = 0; y < h; y++)
        {
            Vector2Int cell = BuildingManager.ToGrid(new Vector2(center.x + sx + x, center.y + sy + y));
            if (!IslandManager.IsLand(cell) || IslandManager.IsTerrainBlocked(cell) || BuildingManager.IsOccupied(cell))
                return false;
            if (avoidResources && IslandManager.GetResourceType(cell) != ResourceType.None)
                return false;
        }
        return true;
    }

    private static bool FindLandingPairNearIsland(Vector2 islandCenter, out Vector2 waterTile, out Vector2 beachTile)
    {
        waterTile = islandCenter;
        beachTile = islandCenter;

        for (int attempt = 0; attempt < 20; attempt++)
        {
            float ang = Random.Range(0f, Mathf.PI * 2f);
            Vector2 dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
            int island = IslandManager.GetIslandIdAt(islandCenter);
            if (island < 0) continue;
            Vector2Int lastLand = default;
            int lastStep = -1;
            // Keep the outermost land cell on this ray, so lakes cannot become landing targets.
            for (int step = 2; step <= 120; step++)
            {
                Vector2Int cell = BuildingManager.ToGrid(islandCenter + dir * step);
                if (IslandManager.GetIslandIdAt(cell) == island && IslandManager.IsLand(cell))
                { lastLand = cell; lastStep = step; }
            }
            if (lastStep < 0) continue;
            Vector2Int waterNear = BuildingManager.ToGrid(islandCenter + dir * (lastStep + 2));
            if (!BuildingManager.IsNavigableWater(waterNear)) continue;
            Vector2 safeBeach = FindSafeLand(lastLand);
            if (IslandManager.GetIslandIdAt(safeBeach) != island || BuildingManager.IsOccupied(safeBeach)) continue;
            waterTile = waterNear;
            beachTile = safeBeach;
            return true;
        }
        return false;
    }
}
