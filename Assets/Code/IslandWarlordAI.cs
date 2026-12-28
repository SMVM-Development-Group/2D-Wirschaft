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
    private int buildStage;
    private int currentWeaponTier;
    private bool colonizedSecondIsland;

    // Match-randomized signature Weapon Forge paths
    private WeaponMod modSpear;
    private WeaponMod modShield;
    private WeaponMod modSword;
    private WeaponMod modBow;

    private readonly List<Soldier> garrison = new List<Soldier>();
    private readonly List<Soldier> activeRaiders = new List<Soldier>();
    private Ship raiderShip;
    private bool raiderShipHeadingToTarget;
    private Vector2 raiderTargetCenter;
    private Vector2 raiderLandingWater;
    private Vector2 raiderLandingBeach;
    private bool raidWaveActive;
    private int raidsLaunched;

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

    private int AllocId() => actorNumber * 100000 + (++aiNetSeq);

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

        TryBuildStructure("Holzhütte", new Vector2(0f, 4.5f));

        SpawnAISoldier(SoldierType.Spear, WeaponMaterial.Stone, homeIslandPos + new Vector2(-3.5f, -3.0f), false);
        SpawnAISoldier(SoldierType.Sword, WeaponMaterial.Stone, homeIslandPos + new Vector2( 3.5f, -3.0f), false);
        SpawnAISoldier(SoldierType.Bow,   WeaponMaterial.Stone, homeIslandPos + new Vector2( 0.0f, -4.5f), false);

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
        buildStage = CountAIBuildings();
        raidTimer = 95f + slot * 35f;

        for (int i = 0; i < Soldier.ActiveSoldiers.Count; i++)
        {
            Soldier s = Soldier.ActiveSoldiers[i];
            if (s != null && !s.IsDead && s.ownerActorNumber == actorNumber)
            {
                s.isLocalAI = true;
                garrison.Add(s);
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
            }
        }

        initialized = true;
    }

    private void Update()
    {
        if (!initialized || Voyage.Loading || !HasAISimulationAuthority) return;
        if (GameManager.Instance != null && GameManager.Instance.IsMatchEnded) return;
        if (!HasLivingWarehouse()) return;

        int day = DayNightManager.Instance != null ? DayNightManager.Instance.currentDay : 1;

        // 1. Progressive Weapon Forge Tier Evolution (Stufe I @ Tag 2, Stufe II @ Tag 4, Stufe III @ Tag 6)
        int desiredTier = day >= 6 ? 3 : (day >= 4 ? 2 : (day >= 2 ? 1 : 0));
        if (desiredTier > currentWeaponTier)
        {
            currentWeaponTier = desiredTier;
            UpgradeAllGarrisonMods();
            if (currentWeaponTier == 1)
                NotificationManager.Instance?.Notify($"ai_forge_1_{actorNumber}", $"{warlordName} hat seine Waffenschmiede auf Stufe I ausgebaut!", 6f, NotificationType.Warning);
            else if (currentWeaponTier == 2)
                NotificationManager.Instance?.Notify($"ai_forge_2_{actorNumber}", $"Achtung: {warlordName} rüstet seine Truppen auf Stufe II auf!", 6f, NotificationType.Combat);
            else if (currentWeaponTier >= 3)
                NotificationManager.Instance?.Notify($"ai_forge_3_{actorNumber}", $"Gefahr! {warlordName} entfesselt legendäre Stufe-III-Krieger!", 6f, NotificationType.Combat);
        }

        // 2. Organic Enemy Base Construction
        buildTimer -= Time.deltaTime;
        if (buildTimer <= 0f)
        {
            buildTimer = 28f;
            AdvanceBaseConstruction(day);
        }

        // 3. Garrison Reinforcement
        recruitTimer -= Time.deltaTime;
        if (recruitTimer <= 0f)
        {
            recruitTimer = Mathf.Lerp(34f, 20f, Mathf.Clamp01((day - 1) / 6f));
            PruneDead(garrison);
            int maxGarrison = Mathf.Clamp(3 + day, 4, 8);
            if (garrison.Count < maxGarrison && HasBuildingType(isBarracks: true))
            {
                SoldierType t = PickBalancedSoldierType(garrison.Count);
                WeaponMaterial mat = day >= 5 ? WeaponMaterial.Iron : (day >= 3 ? WeaponMaterial.Gold : WeaponMaterial.Stone);
                Vector2 pt = homeIslandPos + Random.insideUnitCircle.normalized * Random.Range(3.5f, 7.5f);
                SpawnAISoldier(t, mat, pt, false);
            }
        }

        // 4. Naval Raider Warship & Amphibious Coastal Raids
        raidTimer -= Time.deltaTime;
        if (raidTimer <= 0f)
        {
            raidTimer = Mathf.Clamp(155f - day * 10f, 90f, 155f);
            LaunchAmphibiousRaid(day);
        }

        shipStepTimer -= Time.deltaTime;
        if (shipStepTimer <= 0f)
        {
            shipStepTimer = 1.2f;
            UpdateRaiderShipLogic(day);
        }

        // 5. Mid-Game Expansion: Colonize an unclaimed neutral island on Day 5+
        if (!colonizedSecondIsland && day >= 5)
        {
            colonizedSecondIsland = true;
            TryColonizeOutpostIsland();
        }
    }

    private void AdvanceBaseConstruction(int day)
    {
        if (CountAIBuildings() >= 14) return;
        switch (buildStage)
        {
            case 0: TryBuildStructure("Kleines Haus", new Vector2(4.5f, 1.5f)); break;
            case 1: TryBuildStructure("Kaserne", new Vector2(-5f, 1.5f)); break;
            case 2: TryBuildStructure("Turm", new Vector2(0f, -6.5f)); break;
            case 3: TryBuildStructure("Steinbruch", new Vector2(5f, -4.5f)); break;
            case 4: TryBuildStructure("Kleines Haus", new Vector2(-4f, 5.5f)); break;
            case 5:
                if (day >= 3) TryBuildStructure("Turm", new Vector2(6f, 4.5f));
                else return;
                break;
            case 6:
                if (day >= 4) TryBuildStructure("Turm", new Vector2(-6.5f, -5f));
                else return;
                break;
            default: return;
        }
        buildStage++;
    }

    private void LaunchAmphibiousRaid(int day)
    {
        PruneDead(activeRaiders);
        if (activeRaiders.Count >= 5) return;

        if (raiderShip == null || raiderShip.currentHP <= 0)
        {
            raiderShip = SpawnAIWarship();
            if (raiderShip == null) return;
        }

        // Pick a real living opponent island (human player preferred in MP, or any rival warehouse!)
        if (!TryPickRaidTargetIsland(out Vector2 targetCenter, out bool isLocalPlayersIsland))
            return;

        if (!FindLandingPairNearIsland(targetCenter, out Vector2 waterTile, out Vector2 beachTile))
            return;

        // Verify a valid sea path actually exists before committing & alerting!
        var testPath = BuildingManager.FindWaterPath(raiderShip.transform.position, waterTile, 60000);
        if (testPath == null || testPath.Count == 0)
            return;

        raiderTargetCenter = targetCenter;
        raiderLandingWater = waterTile;
        raiderLandingBeach = beachTile;
        raiderShipHeadingToTarget = true;
        raiderShip.MoveTo(new Vector3(raiderLandingWater.x, raiderLandingWater.y, raiderShip.transform.position.z));
        raidsLaunched++;

        if (isLocalPlayersIsland)
        {
            NotificationManager.Instance?.NotifyAt(
                "warlord_raid_incoming_" + actorNumber,
                $"Korsaren-Alarm! {warlordName} schickt ein Kriegsschiff Richtung deiner Küste!",
                raiderLandingBeach,
                8f,
                NotificationType.Combat);
            Player_UI.Instance?.TriggerMinimapPing(raiderLandingBeach, UITheme.AccentRedHi);
        }
    }

    private bool TryPickRaidTargetIsland(out Vector2 targetCenter, out bool isLocalPlayersIsland)
    {
        targetCenter = Vector2.zero;
        isLocalPlayersIsland = false;
        if (WarehouseManager.Instance == null) return false;

        List<Warehouse> humanTargets = new List<Warehouse>();
        List<Warehouse> anyTargets = new List<Warehouse>();
        foreach (var w in WarehouseManager.Instance.GetAllWarehouses())
        {
            if (w == null || w.ownerActorNumber == actorNumber) continue;
            anyTargets.Add(w);
            if (!IsWarlordActor(w.ownerActorNumber)) humanTargets.Add(w);
        }

        List<Warehouse> pool = humanTargets.Count > 0 ? humanTargets : anyTargets;
        if (pool.Count == 0) return false;

        Warehouse chosen = pool[Random.Range(0, pool.Count)];
        targetCenter = chosen.transform.position;
        isLocalPlayersIsland = chosen.isLocal;
        return true;
    }

    private void UpdateRaiderShipLogic(int day)
    {
        if (raiderShip == null || raiderShip.currentHP <= 0)
        {
            raiderShip = null;
            raiderShipHeadingToTarget = false;
            return;
        }

        if (!raiderShipHeadingToTarget) return;

        float dist = Vector2.Distance(raiderShip.transform.position, raiderLandingWater);
        if (dist <= 6.5f || !raiderShip.Underway)
        {
            raiderShipHeadingToTarget = false;

            if (dist <= 13f)
            {
                int count = Mathf.Clamp(2 + raidsLaunched + (day >= 5 ? 1 : 0), 3, 6);
                WeaponMaterial mat = day >= 5 ? WeaponMaterial.Iron : (day >= 3 ? WeaponMaterial.Gold : WeaponMaterial.Stone);

                for (int i = 0; i < count; i++)
                {
                    SoldierType st = PickBalancedSoldierType(i + raidsLaunched);
                    Vector2 spawnPos = FindSafeLand(raiderLandingBeach + new Vector2((i - count * 0.5f) * 1.1f, Random.Range(-1f, 1f)));
                    Soldier raider = SpawnAISoldier(st, mat, spawnPos, isRaider: true);
                    if (raider != null)
                    {
                        raider.stance = SoldierStance.Aggressive;
                        raider.IssueAttackMoveOrder(raiderTargetCenter);
                    }
                }

                raidWaveActive = true;
                CombatVFX.SpawnWaterSplash(raiderShip.transform.position, 1.4f);

                bool hitLocal = GameManager.Instance != null && Vector2.Distance(raiderTargetCenter, GameManager.Instance.LocalHomeIslandPos) < 28f;
                if (hitLocal)
                {
                    NotificationManager.Instance?.NotifyAt(
                        "warlord_landed_" + actorNumber,
                        $"{count} Krieger von {warlordName} sind an deiner Küste gelandet!",
                        raiderLandingBeach,
                        8f,
                        NotificationType.Combat);
                    Player_UI.Instance?.TriggerMinimapPing(raiderLandingBeach, UITheme.AccentRedHi);
                }

                // Patrol slightly offshore after disembarking raiders
                Vector2 standoff = raiderLandingWater + (raiderLandingWater - raiderTargetCenter).normalized * 7f;
                Vector2Int safeW = FindOpenWaterCell(BuildingManager.ToGrid(standoff), 18);
                if (BuildingManager.IsNavigableWater(safeW))
                    raiderShip.MoveTo(new Vector3(safeW.x, safeW.y, raiderShip.transform.position.z));
            }
        }
    }

    private Ship SpawnAIWarship()
    {
        if (BuildingManager.Instance == null) return null;
        BuildingData shipData = Resources.Load<BuildingData>("BuildingData/LargeShip")
                             ?? Resources.Load<BuildingData>("BuildingData/MediumShip")
                             ?? Resources.Load<BuildingData>("BuildingData/SmallShip");
        if (shipData == null) return null;

        Vector2Int shoreWater = FindOpenWaterCell(BuildingManager.ToGrid(homeIslandPos), 60);
        if (!BuildingManager.IsNavigableWater(shoreWater)) return null;

        int shipId = AllocId();
        Vector2 pos = new Vector2(shoreWater.x, shoreWater.y);
        BuildingInstance bi = BuildingManager.Instance.SpawnBuilding(
            shipData, pos, false, 0, -1, -1, actorNumber, shipId, true);

        if (bi == null) return null;
        BroadcastAIBuilding(shipData.buildingName, pos, bi.FootprintWidth, bi.FootprintHeight, shipId);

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

    private void TryColonizeOutpostIsland()
    {
        if (IslandManager.Instance == null || BuildingManager.Instance == null) return;
        int count = IslandManager.Instance.IslandCount;

        for (int i = 0; i < count; i++)
        {
            if (i == homeIslandIndex) continue;
            Vector2 pos = IslandManager.Instance.GetIslandPosition(i);
            bool taken = false;
            if (WarehouseManager.Instance != null)
            {
                foreach (var w in WarehouseManager.Instance.GetAllWarehouses())
                {
                    if (w != null && Vector2.Distance(w.transform.position, pos) < 35f) { taken = true; break; }
                }
            }
            if (taken) continue;

            BuildingData colonyWh = BuildingManager.GetOrCreateColonyWarehouseData();
            Vector2 whPos = FindSafeLand(pos, 3, 3, avoidResources: true);
            if (colonyWh != null && IslandManager.IsLand(whPos))
            {
                int whId = AllocId();
                var whBi = BuildingManager.Instance.SpawnBuilding(colonyWh, whPos, false, 0, -1, -1, actorNumber, whId, true);
                if (whBi != null) BroadcastAIBuilding(colonyWh.buildingName, whPos, whBi.FootprintWidth, whBi.FootprintHeight, whId);

                BuildingData tower = Resources.Load<BuildingData>("BuildingData/Turm");
                if (tower != null)
                {
                    Vector2 tPos = FindSafeLand(whPos + new Vector2(3.5f, -3f));
                    int tId = AllocId();
                    var tBi = BuildingManager.Instance.SpawnBuilding(tower, tPos, false, 0, -1, -1, actorNumber, tId, true);
                    if (tBi != null) BroadcastAIBuilding(tower.buildingName, tPos, tBi.FootprintWidth, tBi.FootprintHeight, tId);
                }

                SpawnAISoldier(SoldierType.Shield, WeaponMaterial.Gold, whPos + new Vector2(-3f, -2f), false);
                SpawnAISoldier(SoldierType.Bow, WeaponMaterial.Gold, whPos + new Vector2(3f, 2f), false);

                NotificationManager.Instance?.Notify(
                    "warlord_colony_" + actorNumber,
                    $"{warlordName} hat einen Außenposten auf einer fernen Insel errichtet!",
                    8f,
                    NotificationType.Warning);
                return;
            }
        }
    }

    private void TryBuildStructure(string buildingName, Vector2 offsetFromHome)
    {
        if (BuildingManager.Instance == null) return;
        BuildingData data = BuildingManager.Instance.GetBuildingDataByName(buildingName);
        if (data == null && buildingName == "Turm") data = Resources.Load<BuildingData>("BuildingData/Turm");
        if (data == null) return;

        Vector2 pos = FindSafeLand(homeIslandPos + offsetFromHome, data.width, data.height);
        if (!IslandManager.IsLand(pos) || BuildingManager.IsOccupied(pos)) return;

        int id = AllocId();
        var bi = BuildingManager.Instance.SpawnBuilding(data, pos, false, 0, -1, -1, actorNumber, id, true);
        if (bi != null) BroadcastAIBuilding(data.buildingName, pos, bi.FootprintWidth, bi.FootprintHeight, id);
    }

    private void BroadcastAIBuilding(string bName, Vector2 pos, int w, int h, int netId)
    {
        if (!IsOnlineMultiplayer || !PhotonNetwork.IsMasterClient) return;
        NetEvents.RaiseReliable(NetEvents.BuildingSpawn, new object[] { bName, pos, 0, w, h, actorNumber, netId, false });
        NetEvents.RaiseReliable(NetEvents.ConstructionPhase, new object[] { netId, true });
    }

    private Soldier SpawnAISoldier(SoldierType type, WeaponMaterial mat, Vector2 preferredPos, bool isRaider)
    {
        if (GameManager.Instance == null) return null;
        Vector2 safe = FindSafeLand(preferredPos);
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
        for (int i = 0; i < activeRaiders.Count; i++)
        {
            Soldier s = activeRaiders[i];
            s.ApplyWeaponMod(GetWarlordModFor(s.soldierType), currentWeaponTier, broadcast: broadcast);
        }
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

    private static SoldierType PickBalancedSoldierType(int seed)
    {
        return (seed % 4) switch
        {
            0 => SoldierType.Sword,
            1 => SoldierType.Bow,
            2 => SoldierType.Shield,
            _ => SoldierType.Spear
        };
    }

    private bool HasLivingWarehouse()
    {
        if (WarehouseManager.Instance == null) return false;
        foreach (var w in WarehouseManager.Instance.GetAllWarehouses())
            if (w != null && w.ownerActorNumber == actorNumber) return true;
        return false;
    }

    private bool HasBuildingType(bool isBarracks)
    {
        for (int i = 0; i < BuildingInstance.AllBuildings.Count; i++)
        {
            var b = BuildingInstance.AllBuildings[i];
            if (b != null && b.ownerActorNumber == actorNumber && b.currentHP > 0 && b.data != null && b.data.isBarracks == isBarracks)
                return true;
        }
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
            Vector2Int lastLand = BuildingManager.ToGrid(islandCenter);
            bool foundBeach = false;

            for (int step = 2; step <= 44; step++)
            {
                Vector2Int cell = BuildingManager.ToGrid(islandCenter + dir * step);
                if (IslandManager.IsLand(cell) && !IslandManager.IsTerrainBlocked(cell) && !BuildingManager.IsOccupied(cell))
                {
                    lastLand = cell;
                    foundBeach = true;
                }
                else if (foundBeach && BuildingManager.IsNavigableWater(cell))
                {
                    Vector2Int waterNear = BuildingManager.ToGrid(islandCenter + dir * (step + 2));
                    if (!BuildingManager.IsNavigableWater(waterNear)) waterNear = cell;
                    waterTile = new Vector2(waterNear.x, waterNear.y);
                    beachTile = new Vector2(lastLand.x, lastLand.y);
                    return true;
                }
            }
        }
        return false;
    }
}
