using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Living Solo Rival Empire ("Korsaren-Lord Varek", Actor 99):
/// - Replaces the static dummy opponent in Solo / Offline matches with a real, escalating AI rival!
/// - Organically builds out its home island (Woodcutter, Houses, Barracks, Defense Towers, Quarry)
/// - Trains real AI-driven soldiers with escalating Weapon Forge paths (Stufe I -> II -> III)
///   complete with 2D & 3D War-Skins and elemental combat effects!
/// - Constructs a real Raider Warship that sails across the sea, announces coastal raids,
///   disembarks amphibious raiding parties onto the player's beach, and drops juicy bounties!
/// - Colonizes a neutral outpost island in the mid/late-game for epic archipelago warfare!
/// </summary>
public class IslandWarlordAI : MonoBehaviour
{
    public static IslandWarlordAI Instance { get; private set; }

    public const int WarlordActor = 99;
    public const string WarlordName = "Korsaren-Lord Varek";

    private int homeIslandIndex = 1;
    private Vector2 homeIslandPos;
    private int aiNetSeq = 500;
    private bool initialized;

    private float buildTimer = 18f;
    private float recruitTimer = 24f;
    private float raidTimer = 135f; // First coastal raid after ~2.25 minutes (Day 2-3)
    private float shipStepTimer = 2.5f;
    private int buildStage;
    private int currentWeaponTier;
    private bool colonizedSecondIsland;

    // Warlord's match-randomized signature Weapon Forge specializations!
    private WeaponMod modSpear;
    private WeaponMod modShield;
    private WeaponMod modSword;
    private WeaponMod modBow;

    // Active AI assets
    private readonly List<Soldier> garrison = new List<Soldier>();
    private readonly List<Soldier> activeRaiders = new List<Soldier>();
    private Ship raiderShip;
    private bool raiderShipHeadingToPlayer;
    private Vector2 raiderLandingWater;
    private Vector2 raiderLandingBeach;
    private bool raidWaveActive;
    private int raidsLaunched;

    public bool IsActive => initialized && HasLivingWarehouse();
    public int RaidsRepelled { get; private set; }

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public static void StartForSoloMatch(int warlordIslandIndex)
    {
        if (Instance == null)
        {
            var go = new GameObject("IslandWarlordAI");
            Instance = go.AddComponent<IslandWarlordAI>();
        }
        Instance.Setup(warlordIslandIndex);
    }

    public static void DelayNextRaid(float extraSeconds)
    {
        if (Instance == null) return;
        Instance.raidTimer = Mathf.Max(Instance.raidTimer + extraSeconds, extraSeconds);
    }

    public static void BoostAggression()
    {
        if (Instance == null) return;
        Instance.raidTimer = Mathf.Min(Instance.raidTimer, 35f);
    }

    public static void NotifyAISoldierDied(Soldier s)
    {
        if (Instance == null || s == null || s.ownerActorNumber != WarlordActor) return;
        Instance.garrison.Remove(s);
        bool wasRaider = Instance.activeRaiders.Remove(s);
        if (wasRaider && Instance.raidWaveActive && Instance.activeRaiders.Count == 0)
        {
            Instance.raidWaveActive = false;
            Instance.RaidsRepelled++;
            ResourceManager.Instance?.AddResource("gold", 55);
            ResourceManager.Instance?.AddResource("eisen", 15);
            if (Player_UI.Instance != null)
            {
                int mood = Player_UI.Instance.GetResource("stimmung");
                Player_UI.Instance.SetResource("stimmung", Mathf.Min(100, mood + 8));
            }
            NotificationManager.Instance?.Notify(
                "raid_repelled",
                $"Korsaren-Überfall abgewehrt! Belohnung: +55 Gold, +15 Eisen, +8% Stimmung!",
                6f,
                NotificationType.Success);
            AudioManager.Instance?.PlayCompleteSound(s.transform.position);
        }
    }

    public static void NotifyAIShipSunk(Ship ship)
    {
        if (Instance == null || ship == null || ship.ownerActorNumber != WarlordActor) return;
        if (Instance.raiderShip == ship)
        {
            Instance.raiderShip = null;
            Instance.raiderShipHeadingToPlayer = false;
        }
        ResourceManager.Instance?.AddResource("gold", 90);
        ResourceManager.Instance?.AddResource("eisen", 30);
        FloatingCombatText.Spawn(ship.transform.position + Vector3.up * 0.9f, "+90 Gold  +30 Eisen!", UITheme.TextGold);
        NotificationManager.Instance?.NotifyAt(
            "warlord_ship_sunk",
            $"Korsaren-Kriegsschiff versenkt! Beute: +90 Gold, +30 Eisen!",
            ship.transform.position,
            5f,
            NotificationType.Success);
    }

    private int AllocId() => WarlordActor * 100000 + (++aiNetSeq);

    private void Setup(int islandIndex)
    {
        if (IslandManager.Instance == null || BuildingManager.Instance == null) return;
        homeIslandIndex = islandIndex;
        homeIslandPos = IslandManager.Instance.GetIslandPosition(homeIslandIndex);

        // Pick randomized signature weapon paths so every Solo match feels fresh!
        WeaponMod[] spears  = { WeaponMod.Spear_Halberd, WeaponMod.Spear_Venom, WeaponMod.Spear_Phalanx };
        WeaponMod[] shields = { WeaponMod.Shield_Thorns, WeaponMod.Shield_Fortress, WeaponMod.Shield_Ember };
        WeaponMod[] swords  = { WeaponMod.Sword_Flame, WeaponMod.Sword_Bleed, WeaponMod.Sword_Storm };
        WeaponMod[] bows    = { WeaponMod.Bow_Fire, WeaponMod.Bow_Poison, WeaponMod.Bow_Frost };
        modSpear  = spears[Random.Range(0, spears.Length)];
        modShield = shields[Random.Range(0, shields.Length)];
        modSword  = swords[Random.Range(0, swords.Length)];
        modBow    = bows[Random.Range(0, bows.Length)];

        // Spawn Main Warehouse + initial Woodcutter + 3 living AI guards!
        BuildingManager.Instance.SpawnMainWarehouse(homeIslandPos, false, WarlordActor);
        TryBuildStructure("Holzhütte", new Vector2(0f, 4f));

        SpawnAISoldier(SoldierType.Spear, WeaponMaterial.Stone, homeIslandPos + new Vector2(-3.5f, -2.5f), false);
        SpawnAISoldier(SoldierType.Sword, WeaponMaterial.Stone, homeIslandPos + new Vector2( 3.5f, -2.5f), false);
        SpawnAISoldier(SoldierType.Bow,   WeaponMaterial.Stone, homeIslandPos + new Vector2( 0.0f, -4.2f), false);

        initialized = true;
    }

    private void Update()
    {
        if (!initialized || Voyage.Loading) return;
        if (GameManager.Instance != null && GameManager.Instance.IsMatchEnded) return;
        if (!HasLivingWarehouse()) return;

        int day = DayNightManager.Instance != null ? DayNightManager.Instance.currentDay : 1;

        // 1. Progressive Weapon Forge Tier Evolution (Stufe I @ Tag 2, Stufe II @ Tag 4, Stufe III @ Tag 6!)
        int desiredTier = day >= 6 ? 3 : (day >= 4 ? 2 : (day >= 2 ? 1 : 0));
        if (desiredTier > currentWeaponTier)
        {
            currentWeaponTier = desiredTier;
            UpgradeAllGarrisonMods();
            if (currentWeaponTier == 1)
            {
                NotificationManager.Instance?.Notify(
                    "ai_forge_1",
                    $"{WarlordName} hat seine Waffenschmiede auf Stufe I ausgebaut!",
                    6f,
                    NotificationType.Warning);
            }
            else if (currentWeaponTier == 2)
            {
                NotificationManager.Instance?.Notify(
                    "ai_forge_2",
                    $"Achtung: {WarlordName} rüstet seine Truppen auf Stufe II auf!",
                    6f,
                    NotificationType.Combat);
            }
            else if (currentWeaponTier >= 3)
            {
                NotificationManager.Instance?.Notify(
                    "ai_forge_3",
                    $"Gefahr! {WarlordName} entfesselt legendäre Stufe-III-Krieger!",
                    6f,
                    NotificationType.Combat);
            }
        }

        // 2. Organic Enemy Base Construction
        buildTimer -= Time.deltaTime;
        if (buildTimer <= 0f)
        {
            buildTimer = 28f;
            AdvanceBaseConstruction(day);
        }

        // 3. Garrison Reinforcement (maintains fair defense proportional to day)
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
            raidTimer = Mathf.Clamp(155f - day * 10f, 88f, 155f);
            LaunchAmphibiousRaid(day);
        }

        shipStepTimer -= Time.deltaTime;
        if (shipStepTimer <= 0f)
        {
            shipStepTimer = 1.2f;
            UpdateRaiderShipLogic(day);
        }

        // 5. Mid-Game Expansion: Colonize a neutral island on Day 5+!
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

        // Ensure Warlord has a Raider Warship ready
        if (raiderShip == null)
        {
            raiderShip = SpawnAIWarship();
            if (raiderShip == null) return;
        }

        // Pick a safe coastal water tile & adjacent beach tile on the player's home island!
        Vector2 playerHome = GameManager.Instance != null ? GameManager.Instance.LocalHomeIslandPos : Vector2.zero;
        if (!FindLandingPairNearIsland(playerHome, out raiderLandingWater, out raiderLandingBeach))
            return;

        raiderShipHeadingToPlayer = true;
        raiderShip.MoveTo(new Vector3(raiderLandingWater.x, raiderLandingWater.y, raiderShip.transform.position.z));
        raidsLaunched++;

        NotificationManager.Instance?.NotifyAt(
            "warlord_raid_incoming",
            $"Korsaren-Alarm! {WarlordName} schickt ein Kriegsschiff Richtung deiner Küste!",
            raiderLandingBeach,
            8f,
            NotificationType.Combat);
        Player_UI.Instance?.TriggerMinimapPing(raiderLandingBeach, UITheme.AccentRedHi);
    }

    private void UpdateRaiderShipLogic(int day)
    {
        if (raiderShip == null || raiderShip.currentHP <= 0)
        {
            raiderShip = null;
            raiderShipHeadingToPlayer = false;
            return;
        }

        if (!raiderShipHeadingToPlayer) return;

        float dist = Vector2.Distance(raiderShip.transform.position, raiderLandingWater);
        if (dist <= 6.5f || !raiderShip.Underway)
        {
            raiderShipHeadingToPlayer = false;

            // Only disembark if we actually reached within striking range of the player's coast!
            if (dist <= 12f)
            {
                int count = Mathf.Clamp(2 + raidsLaunched + (day >= 5 ? 1 : 0), 3, 6);
                WeaponMaterial mat = day >= 5 ? WeaponMaterial.Iron : (day >= 3 ? WeaponMaterial.Gold : WeaponMaterial.Stone);
                Vector2 playerHome = GameManager.Instance != null ? GameManager.Instance.LocalHomeIslandPos : Vector2.zero;

                for (int i = 0; i < count; i++)
                {
                    SoldierType st = PickBalancedSoldierType(i + raidsLaunched);
                    Vector2 spawnPos = FindSafeLand(raiderLandingBeach + new Vector2((i - count * 0.5f) * 1.1f, Random.Range(-1f, 1f)));
                    Soldier raider = SpawnAISoldier(st, mat, spawnPos, isRaider: true);
                    if (raider != null)
                    {
                        raider.stance = SoldierStance.Aggressive;
                        raider.IssueAttackMoveOrder(playerHome);
                    }
                }

                raidWaveActive = true;
                CombatVFX.SpawnWaterSplash(raiderShip.transform.position, 1.4f);
                NotificationManager.Instance?.NotifyAt(
                    "warlord_landed",
                    $"{count} Korsaren-Krieger sind an deiner Küste gelandet! Verteidige deine Insel!",
                    raiderLandingBeach,
                    8f,
                    NotificationType.Combat);
                Player_UI.Instance?.TriggerMinimapPing(raiderLandingBeach, UITheme.AccentRedHi);

                // Ship patrols slightly offshore after dropping raiders
                Vector2 standoff = raiderLandingWater + (raiderLandingWater - playerHome).normalized * 7f;
                Vector2Int safeW = BuildingManager.FindNearestWaterCell(BuildingManager.ToGrid(standoff), 20);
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

        Vector2Int shoreWater = BuildingManager.FindNearestWaterCell(BuildingManager.ToGrid(homeIslandPos), 55);
        if (!BuildingManager.IsNavigableWater(shoreWater)) return null;

        BuildingInstance bi = BuildingManager.Instance.SpawnBuilding(
            shipData,
            new Vector2(shoreWater.x, shoreWater.y),
            false, 0, -1, -1, WarlordActor, AllocId(), true);

        if (bi == null) return null;
        Ship ship = bi.GetComponent<Ship>();
        if (ship != null)
        {
            ship.isLocal = false;
            ship.isLocalAI = true;
            ship.ownerActorNumber = WarlordActor;
            ship.HasLeftDock = true; // Never trap AI dock tiles
            BuildingManager.UnregisterOccupancy(ship.transform.position, bi.FootprintWidth, bi.FootprintHeight);
        }
        return ship;
    }

    private void TryColonizeOutpostIsland()
    {
        if (IslandManager.Instance == null || BuildingManager.Instance == null) return;
        int playerIdx = GameManager.Instance != null ? GameManager.Instance.LocalIslandIndex : 0;
        int count = IslandManager.Instance.IslandCount;

        for (int i = 0; i < count; i++)
        {
            if (i == playerIdx || i == homeIslandIndex) continue;
            Vector2 pos = IslandManager.Instance.GetIslandPosition(i);
            // Skip islands that already have a warehouse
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
                BuildingManager.Instance.SpawnBuilding(colonyWh, whPos, false, 0, -1, -1, WarlordActor, AllocId(), true);
                BuildingData tower = Resources.Load<BuildingData>("BuildingData/Turm");
                if (tower != null)
                {
                    Vector2 tPos = FindSafeLand(whPos + new Vector2(3.5f, -3f));
                    BuildingManager.Instance.SpawnBuilding(tower, tPos, false, 0, -1, -1, WarlordActor, AllocId(), true);
                }
                SpawnAISoldier(SoldierType.Shield, WeaponMaterial.Gold, whPos + new Vector2(-3f, -2f), false);
                SpawnAISoldier(SoldierType.Bow, WeaponMaterial.Gold, whPos + new Vector2(3f, 2f), false);

                NotificationManager.Instance?.Notify(
                    "warlord_colony",
                    $"{WarlordName} hat einen Außenposten auf einer fernen Insel errichtet!",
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
        BuildingManager.Instance.SpawnBuilding(data, pos, false, 0, -1, -1, WarlordActor, AllocId(), true);
    }

    private Soldier SpawnAISoldier(SoldierType type, WeaponMaterial mat, Vector2 preferredPos, bool isRaider)
    {
        if (GameManager.Instance == null) return null;
        Vector2 safe = FindSafeLand(preferredPos);
        WeaponMod mod = GetWarlordModFor(type);
        int tier = Mathf.Max(1, currentWeaponTier);

        Soldier s = GameManager.Instance.SpawnSoldierFromNetwork(
            AllocId(), type, mat, WarlordActor, new Vector3(safe.x, safe.y, 0f), mod, tier);
        if (s != null)
        {
            s.isLocalAI = true;
            s.stance = isRaider ? SoldierStance.Aggressive : SoldierStance.Defensive;
            if (isRaider) activeRaiders.Add(s);
            else garrison.Add(s);
        }
        return s;
    }

    private void UpgradeAllGarrisonMods()
    {
        PruneDead(garrison);
        for (int i = 0; i < garrison.Count; i++)
        {
            Soldier s = garrison[i];
            s.ApplyWeaponMod(GetWarlordModFor(s.soldierType), currentWeaponTier, broadcast: false);
        }
        PruneDead(activeRaiders);
        for (int i = 0; i < activeRaiders.Count; i++)
        {
            Soldier s = activeRaiders[i];
            s.ApplyWeaponMod(GetWarlordModFor(s.soldierType), currentWeaponTier, broadcast: false);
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
            if (w != null && w.ownerActorNumber == WarlordActor) return true;
        return false;
    }

    private bool HasBuildingType(bool isBarracks)
    {
        for (int i = 0; i < BuildingInstance.AllBuildings.Count; i++)
        {
            var b = BuildingInstance.AllBuildings[i];
            if (b != null && b.ownerActorNumber == WarlordActor && b.currentHP > 0 && b.data != null && b.data.isBarracks == isBarracks)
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
            if (b != null && b.ownerActorNumber == WarlordActor && b.currentHP > 0) c++;
        }
        return c;
    }

    private static void PruneDead(List<Soldier> list)
    {
        for (int i = list.Count - 1; i >= 0; i--)
            if (list[i] == null || list[i].IsDead) list.RemoveAt(i);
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

        // Pick a random coastal direction around the player's island and walk outward to the beach + navigable water
        for (int attempt = 0; attempt < 16; attempt++)
        {
            float ang = Random.Range(0f, Mathf.PI * 2f);
            Vector2 dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
            Vector2Int lastLand = BuildingManager.ToGrid(islandCenter);
            bool foundBeach = false;

            for (int step = 2; step <= 42; step++)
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
