using System.Collections.Generic;
using ExitGames.Client.Photon;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using TMPro;
using Photon.Pun;
using Photon.Realtime;

/// <summary>
/// Central match coordinator, deterministic island spawn manager, Photon event router,
/// late-join world synchronizer, victory/defeat checker, and polished in-game chat.
/// </summary>
public class GameManager : MonoBehaviourPunCallbacks, IOnEventCallback
{
    public static GameManager Instance { get; private set; }

    [Header("UI References (Preserved Scene Binding)")]
    [SerializeField] private TextMeshProUGUI gameStatusText;

    public Vector2 LocalHomeIslandPos { get; private set; }
    public int LocalIslandIndex { get; private set; }
    public bool IsMatchEnded { get; private set; }

    private readonly Dictionary<int, int> actorToIsland = new Dictionary<int, int>();
    private readonly List<string> chatMessages = new List<string>();
    private const int MaxChatMessages = 30;

    private RectTransform chatPanelRoot;
    private TextMeshProUGUI chatLogText;
    private ScrollRect chatScrollRect;
    private TMP_InputField chatInputField;
    private GameObject chatToggleButtonGO;
    private GameObject chatUnreadBadgeGO;
    private TextMeshProUGUI chatUnreadCountText;
    private int unreadChatCount;
    private bool chatBuilt;
    private bool isGameScene;
    private bool worldStateApplied;
    private bool hasEverHadLocalWarehouse;
    private bool hasEverHadEnemyWarehouse;
    private float matchEndCheckTimer;
    private const double MovementInterval = 0.1;
    private double nextMovementTime;
    private readonly MovementBatch movingSoldiers = new MovementBatch(NetEvents.SoldierMove, false);
    private readonly MovementBatch stoppedSoldiers = new MovementBatch(NetEvents.SoldierMove, true);
    private readonly MovementBatch movingShips = new MovementBatch(NetEvents.ShipSync, false);
    private readonly MovementBatch stoppedShips = new MovementBatch(NetEvents.ShipSync, true);

    private void Awake()
    {
        isGameScene = SceneManager.GetActiveScene().name == SceneNames.GameScene;
        if (!isGameScene) return;

        if (Instance == null)
        {
            Instance = this;
        }
        else
        {
            Destroy(gameObject);
            return;
        }

        NetEvents.ResetLocalSequence();
        LocalSave.Ready = false;
    }

    public override void OnEnable()
    {
        base.OnEnable();
        if (isGameScene) PhotonNetwork.AddCallbackTarget(this);
    }

    public override void OnDisable()
    {
        if (isGameScene) PhotonNetwork.RemoveCallbackTarget(this);
        base.OnDisable();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private System.Collections.IEnumerator Start()
    {
        if (!isGameScene) yield break;

        Application.runInBackground = true;
        PhotonNetwork.KeepAliveInBackground = 60f;
        PhotonNetwork.IsMessageQueueRunning = true;

        if (PhotonNetwork.InRoom && !PhotonNetwork.OfflineMode)
            PhotonNetwork.LocalPlayer.SetCustomProperties(new Hashtable { [EffectBatchKey] = true });
        EnsureRequiredManagers();
        ParseIslandAssignments();

        if (Voyage.Loading)
        {
            Time.timeScale = 1f;
            LocalIslandIndex = GetIslandIndexForActor(NetEvents.LocalActorNumber);
            PhotonNetwork.IsMessageQueueRunning = false;
            try { yield return IslandManager.Instance.GenerateSteps(); }
            finally { PhotonNetwork.IsMessageQueueRunning = true; }
        }
        bool restoring = PhotonNetwork.OfflineMode && LocalSave.Pending != null;
        bool spawnFailed = false;
        try { SpawnMatchEntities(); }
        catch (System.Exception e) { Debug.LogException(e); LocalSave.Pending = null; spawnFailed = true; MainMenu.LastNoticeMessage = "Spielstand konnte nicht geladen werden."; }
        if (spawnFailed) { ReturnToMenu(); yield break; }
        if (restoring)
        {
            yield return null;
            try { LocalSave.Finish(LocalSave.Pending); }
            catch (System.Exception e) { Debug.LogException(e); spawnFailed = true; MainMenu.LastNoticeMessage = "Spielstand konnte nicht geladen werden."; }
            LocalSave.Pending = null;
            if (spawnFailed) { ReturnToMenu(); yield break; }
        }
        // Restore direct late joining once deterministic spawning is complete.
        if (Voyage.Loading && PhotonNetwork.IsMasterClient && PhotonNetwork.InRoom)
            PhotonNetwork.CurrentRoom.IsOpen = true;
        Voyage.Spawned();
        UpdateStatusText();
        TryBuildGameChatUI();

        // Apply lobby GameSpeed only once the voyage intro transition has finished
        while (Voyage.Loading) yield return null;
        ApplyLobbyGameSpeed();
        LocalSave.Ready = LocalSave.IsLocalSession;
    }

    // Only cosmetic soldier attacks are delayed. Damage, status and death events
    // retain their original ordering and reliability.
    private const string EffectBatchKey = "attackBatch1";
    private const int EffectsPerPacket = 16;
    private readonly List<object> attackEffects = new(EffectsPerPacket);
    private double nextEffectTime;

    internal static void SendAttackEffect(object[] effect)
    {
        if (!PhotonNetwork.InRoom || PhotonNetwork.CurrentRoom.PlayerCount < 2) return;
        if (!Instance || !Instance.isActiveAndEnabled)
        {
            SendSingleEffect(effect);
            return;
        }
        Instance.attackEffects.Add(effect);
        if (Instance.attackEffects.Count == EffectsPerPacket) Instance.FlushEffects();
    }

    // Existing payloads use a cannon flag for projectiles and a soldier type for melee.
    private static void SendSingleEffect(object[] effect) =>
        NetEvents.RaiseUnreliable(effect[4] is bool ? NetEvents.SoldierAttackVfx : NetEvents.MeleeSlashVfx, effect);

    private void FlushEffects()
    {
        bool batch = attackEffects.Count > 1;
        if (batch)
        {
            foreach (var other in PhotonNetwork.CurrentRoom.Players.Values)
                if (!other.IsLocal && !(other.CustomProperties[EffectBatchKey] is true))
                {
                    batch = false;
                    break;
                }
        }
        if (batch) NetEvents.RaiseUnreliable(NetEvents.AttackEffects, attackEffects.ToArray());
        else foreach (object[] effect in attackEffects) SendSingleEffect(effect);
        attackEffects.Clear();
    }

    private void LateUpdate()
    {
        if (!isGameScene || !PhotonNetwork.InRoom || PhotonNetwork.OfflineMode || PhotonNetwork.CurrentRoom.PlayerCount < 2)
        {
            attackEffects.Clear();
            return;
        }
        double now = Time.unscaledTimeAsDouble;
        if (attackEffects.Count > 0 && now >= nextEffectTime)
        {
            FlushEffects();
            nextEffectTime = now + 0.05;
        }
        if (now < nextMovementTime) return;
        nextMovementTime = now + MovementInterval;

        foreach (Soldier soldier in Soldier.ActiveSoldiers)
            if (soldier != null) soldier.CollectMovement(movingSoldiers, stoppedSoldiers);
        foreach (Ship ship in Ship.ActiveShips)
            if (ship != null) ship.CollectMovement(movingShips, stoppedShips);

        movingSoldiers.Flush();
        stoppedSoldiers.Flush();
        movingShips.Flush();
        stoppedShips.Flush();
    }

    private float nextAutoSave = 300f;
    private void Update()
    {
        if (!isGameScene) return;

        if (LocalSave.Available && !IsMatchEnded)
        {
            nextAutoSave -= Time.unscaledDeltaTime;
            if (nextAutoSave <= 0f) { nextAutoSave = 300f; LocalSave.Save(true); }
        }
        if (!chatBuilt) TryBuildGameChatUI();

        // Escape closes open in-game chat first
        if (!Voyage.Loading && chatPanelRoot != null && chatPanelRoot.gameObject.activeSelf &&
            !UITheme.WasEscapeConsumedThisFrame && Keyboard.current != null &&
            Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            UITheme.ConsumeEscapeThisFrame();
            CloseChatPanel();
            return;
        }

        // Toggle chat with T ONLY when not typing in any input field and no modal is open
        if (!Voyage.Loading && Keyboard.current != null &&
            Keyboard.current.tKey.wasPressedThisFrame &&
            !UITheme.IsTypingInInputField() &&
            (Player_UI.Instance == null || !Player_UI.Instance.IsBlockingModalOpen))
        {
            ToggleChatPanel();
        }

        // Periodic victory/defeat check (never during loading screen)
        if (!IsMatchEnded && !Voyage.Loading)
        {
            matchEndCheckTimer += Time.unscaledDeltaTime;
            if (matchEndCheckTimer >= 2.0f)
            {
                matchEndCheckTimer = 0f;
                CheckVictoryDefeatState();
            }
        }
    }

    private void EnsureRequiredManagers()
    {
        EnsureManagerExists<GridManager>();
        EnsureManagerExists<IslandManager>();
        EnsureManagerExists<BuildingManager>();
        EnsureManagerExists<ResourceManager>();
        EnsureManagerExists<PlacementManager>();
        EnsureManagerExists<FogProjector>();
        EnsureManagerExists<SelectionManager>();
        EnsureManagerExists<VillagerManager>();
        EnsureManagerExists<NotificationManager>();
        EnsureManagerExists<AudioManager>();
        EnsureManagerExists<WarehouseManager>();
        EnsureManagerExists<DayNightManager>();
        EnsureManagerExists<TradingManager>();
        EnsureManagerExists<TradingUI>();
        EnsureManagerExists<BuildingInfoPanel>();
        EnsureManagerExists<ShipCargoUI>();
        EnsureManagerExists<ShipSailingMode>();
        EnsureManagerExists<WeaponForgeUI>();
        EnsureManagerExists<OceanTreasureSystem>();
        EnsureManagerExists<WorldEventSystem>();
        EnsureManagerExists<ImperialQuestTracker>();
        WeaponUpgradeSystem.ResetForNewMatch();
        IslandWarlordAI.ResetForNewMatch();
    }

    private static int GetConfiguredAICount()
    {
        if (PhotonNetwork.InRoom && PhotonNetwork.CurrentRoom != null &&
            PhotonNetwork.CurrentRoom.CustomProperties != null &&
            PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue(LobbySettingsKeys.AICount, out object obj) &&
            obj != null)
        {
            return Mathf.Clamp(System.Convert.ToInt32(obj), 0, 3);
        }
        return 0;
    }

    private static void EnsureManagerExists<T>() where T : MonoBehaviour
    {
        if (FindAnyObjectByType<T>() == null)
        {
            GameObject obj = new GameObject(typeof(T).Name);
            obj.AddComponent<T>();
        }
    }

    private void ApplyLobbyGameSpeed()
    {
        float speed = 1f;
        if (PhotonNetwork.InRoom &&
            PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue(LobbySettingsKeys.GameSpeed, out object spdObj))
        {
            speed = Mathf.Clamp(System.Convert.ToSingle(spdObj), 0.5f, 3f);
        }
        Time.timeScale = speed;
    }

    // ── Deterministic Island Assignment ──────────────────────────────────────

    private void ParseIslandAssignments()
    {
        actorToIsland.Clear();

        if (PhotonNetwork.InRoom &&
            PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue(LobbySettingsKeys.IslandAssignments, out object rawObj) &&
            rawObj is string raw && !string.IsNullOrEmpty(raw))
        {
            string[] entries = raw.Split(',');
            foreach (string entry in entries)
            {
                string[] parts = entry.Split(':');
                if (parts.Length == 2 &&
                    int.TryParse(parts[0], out int actor) &&
                    int.TryParse(parts[1], out int islandIdx))
                {
                    actorToIsland[actor] = islandIdx;
                }
            }
        }

        // Fallback if offline or room started without explicit assignments
        if (PhotonNetwork.InRoom)
        {
            Player[] players = PhotonNetwork.PlayerList;
            for (int i = 0; i < players.Length; i++)
            {
                if (!actorToIsland.ContainsKey(players[i].ActorNumber))
                {
                    actorToIsland[players[i].ActorNumber] = GetNextFreeIslandIndex();
                }
            }

            int aiCount = GetConfiguredAICount();
            for (int slot = 0; slot < aiCount; slot++)
            {
                int aiActor = IslandWarlordAI.GetActorForSlot(slot);
                if (!actorToIsland.ContainsKey(aiActor))
                {
                    actorToIsland[aiActor] = GetNextFreeIslandIndex();
                }
            }

            if (PhotonNetwork.IsMasterClient)
            {
                SaveIslandAssignments();
            }
        }
        else
        {
            actorToIsland[1] = 0;
        }
    }

    private int GetNextFreeIslandIndex()
    {
        HashSet<int> used = new HashSet<int>(actorToIsland.Values);
        int maxIslands = IslandManager.Instance != null ? Mathf.Max(8, IslandManager.Instance.IslandCount) : 16;
        for (int i = 0; i < maxIslands; i++)
        {
            if (!used.Contains(i)) return i;
        }
        return actorToIsland.Count;
    }

    private void SaveIslandAssignments()
    {
        if (!PhotonNetwork.InRoom || !PhotonNetwork.IsMasterClient) return;
        List<string> pairs = new List<string>(actorToIsland.Count);
        foreach (var kvp in actorToIsland)
        {
            pairs.Add($"{kvp.Key}:{kvp.Value}");
        }
        PhotonNetwork.CurrentRoom.SetCustomProperties(new Hashtable
        {
            { LobbySettingsKeys.IslandAssignments, string.Join(",", pairs) }
        });
    }

    public int GetIslandIndexForActor(int actorNumber)
    {
        if (actorToIsland.TryGetValue(actorNumber, out int idx)) return idx;
        return Mathf.Max(0, actorNumber - 1);
    }

    // ── Match Spawning ───────────────────────────────────────────────────────

    private void SpawnMatchEntities()
    {
        if (IslandManager.Instance == null || BuildingManager.Instance == null)
        {
            Debug.LogError("[GameManager] IslandManager or BuildingManager missing!");
            return;
        }

        IslandManager.Instance.GenerateIslands();

        bool isTestMode = false;
        if (PhotonNetwork.InRoom &&
            PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue("TestMode", out object tmObj) &&
            tmObj is bool tm)
        {
            isTestMode = tm;
        }

        int localActor = NetEvents.LocalActorNumber;
        LocalIslandIndex = GetIslandIndexForActor(localActor);
        LocalHomeIslandPos = IslandManager.Instance.GetIslandPosition(LocalIslandIndex);
        IslandType localIslandType = IslandManager.Instance.GetIslandType(LocalIslandIndex);

        if (ResourceManager.Instance != null)
        {
            ResourceManager.Instance.InitializeResources(localIslandType);
        }

        // Center camera on local home island
        Camera mainCam = Camera.main;
        if (mainCam != null)
        {
            mainCam.transform.position = new Vector3(LocalHomeIslandPos.x, LocalHomeIslandPos.y, -10f);
            mainCam.transform.rotation = Quaternion.identity;
        }

        if (PhotonNetwork.OfflineMode && LocalSave.Pending != null)
        {
            LocalSave.Spawn(LocalSave.Pending, this);
            hasEverHadLocalWarehouse = true;
            hasEverHadEnemyWarehouse = LocalSave.Pending.aiCount > 0;
            return;
        }

        // Determine if this client is a genuine late-joiner (match already running > 12s)
        bool isLateJoiner = false;
        if (PhotonNetwork.InRoom && !PhotonNetwork.IsMasterClient &&
            PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue(LobbySettingsKeys.GameStartTime, out object startTimeObj))
        {
            double startTime = System.Convert.ToDouble(startTimeObj);
            double elapsed = PhotonNetwork.Time - startTime;
            if (elapsed > 12.0) isLateJoiner = true;
        }

        // Spawn main warehouses for all current players (using deterministic ActorNumber -> IslandIndex!)
        if (PhotonNetwork.InRoom)
        {
            Player[] players = PhotonNetwork.PlayerList;
            foreach (Player p in players)
            {
                int idx = GetIslandIndexForActor(p.ActorNumber);
                Vector2 pos = IslandManager.Instance.GetIslandPosition(idx);
                bool isLocal = p.IsLocal;
                BuildingManager.Instance.SpawnMainWarehouse(pos, isLocal, p.ActorNumber);
            }

            int aiCount = GetConfiguredAICount();
            if (aiCount > 0)
            {
                IslandWarlordAI.SpawnWarlordsForMatch(aiCount);
            }
            else if (isTestMode && players.Length < 2)
            {
                if (!PhotonNetwork.OfflineMode)
                    TestModeBootstrap.Create();
                else
                    SpawnDummyOpponent();
            }
        }
        else
        {
            // Solo / Offline mode
            BuildingManager.Instance.SpawnMainWarehouse(LocalHomeIslandPos, true, 1);
            SpawnDummyOpponent();
        }

        // Reveal local player's starting island
        RevealLocalStartingIsland(LocalHomeIslandPos);

        // Spawn local starting population & broadcast to others
        if (VillagerManager.Instance != null)
        {
            VillagerManager.Instance.SpawnStartingPopulation(LocalIslandIndex);
        }
        BroadcastLocalPopulation();

        // Only genuine late-joiners request full world state from MasterClient
        if (isLateJoiner)
        {
            RequestWorldState();
        }
    }

    private void RevealLocalStartingIsland(Vector2 islandPos)
    {
        // Reveal ONLY the natural organic shape of the player's starting island + a clean 3-tile shoreline
        // (replaces the old giant 55-radius ocean circle that revealed empty sea & neighbor islands!)
        var islandCells = IslandManager.GetIslandCells(LocalIslandIndex);
        if (islandCells != null && islandCells.Count > 0)
        {
            foreach (Vector2Int cell in islandCells)
            {
                FogProjector.RegisterSingleCell(cell);
                // Reveal a generous 8.5-tile coastal sea margin around the home island so the bright
                // painterly turquoise ocean & wave crests are immediately visible around your shores!
                if (!IslandManager.IsLand(new Vector2(cell.x + 1, cell.y)) ||
                    !IslandManager.IsLand(new Vector2(cell.x - 1, cell.y)) ||
                    !IslandManager.IsLand(new Vector2(cell.x, cell.y + 1)) ||
                    !IslandManager.IsLand(new Vector2(cell.x, cell.y - 1)))
                {
                    FogProjector.RegisterExploration(new Vector2(cell.x, cell.y), 8.5f);
                }
            }
        }
        else
        {
            FogProjector.RegisterExploration(islandPos, 18f);
        }
    }

    private void SpawnDummyOpponent()
    {
        int dummyIdx = LocalIslandIndex == 0 ? 1 : 0;
        IslandWarlordAI.StartForSoloMatch(dummyIdx);
    }

    private static Vector2 FindSafeDummyCell(Vector2 preferred)
    {
        Vector2Int p = BuildingManager.ToGrid(preferred);
        if (IslandManager.IsLand(p) && !IslandManager.IsTerrainBlocked(p) && !BuildingManager.IsOccupied(p))
            return new Vector2(p.x, p.y);
        for (int r = 1; r <= 6; r++)
        {
            for (int dx = -r; dx <= r; dx++)
            {
                for (int dy = -r; dy <= r; dy++)
                {
                    if (Mathf.Abs(dx) != r && Mathf.Abs(dy) != r) continue;
                    Vector2Int c = new Vector2Int(p.x + dx, p.y + dy);
                    if (IslandManager.IsLand(c) && !IslandManager.IsTerrainBlocked(c) && !BuildingManager.IsOccupied(c))
                        return new Vector2(c.x, c.y);
                }
            }
        }
        return preferred;
    }

    private void BroadcastLocalPopulation()
    {
        if (!PhotonNetwork.InRoom || VillagerManager.Instance == null) return;

        int actor = NetEvents.LocalActorNumber;
        List<object> payload = new List<object> { actor };
        foreach (Villager v in VillagerManager.Instance.ActiveVillagers)
        {
            if (v == null || !v.isLocal) continue;
            payload.Add(v.netId);
            payload.Add((int)v.role);
            payload.Add(v.transform.position.x);
            payload.Add(v.transform.position.y);
        }

        if (payload.Count > 1)
        {
            NetEvents.RaiseReliable(NetEvents.VillagerSpawn, payload.ToArray());
        }
    }

    // ── Photon Event Router ──────────────────────────────────────────────────

    public void OnEvent(EventData photonEvent)
    {
        if (!isGameScene) return;

        switch (photonEvent.Code)
        {
            case NetEvents.Chat:
                if (photonEvent.CustomData is string chatMsg)
                {
                    AddChatMessage(chatMsg);
                    if (chatPanelRoot != null && !chatPanelRoot.gameObject.activeSelf)
                    {
                        unreadChatCount++;
                        UpdateUnreadBadge();
                        NotificationManager.Instance?.Notify("chat", $"Chat: {StripRichText(chatMsg)}", 2f, NotificationType.Chat);
                    }
                }
                break;

            case NetEvents.VillagerState:
                if (photonEvent.CustomData is int[] states)
                    VillagerManager.Instance?.ReceiveVillagers(photonEvent.Sender, states);
                break;

            case NetEvents.VillagerDamage:
                if (photonEvent.CustomData is object[] hit && hit.Length == 2 &&
                    hit[0] is int victim && hit[1] is float amount)
                    VillagerManager.Instance?.FindByNetId(victim)?.ApplyHit(amount, photonEvent.Sender);
                break;

            case NetEvents.VillagerSpawn:
                if (photonEvent.CustomData is object[] vData) ReceiveVillagerSpawn(vData);
                break;

            case NetEvents.VillagerDestroy:
                if (photonEvent.CustomData is object[] vdData) ReceiveVillagerDestroy(vdData);
                break;

            case NetEvents.VillagerRoleChange:
                if (photonEvent.CustomData is object[] vrData) ReceiveVillagerRoleChange(vrData);
                break;

            case NetEvents.SoldierSpawn:
                if (photonEvent.CustomData is object[] sData) ReceiveSoldierSpawn(sData);
                break;

            case NetEvents.SoldierMove:
                if (photonEvent.CustomData is object[] smData) ReceiveSoldierMove(smData);
                break;

            case NetEvents.SoldierDamage:
                if (photonEvent.CustomData is object[] sdData) ReceiveSoldierDamage(sdData);
                break;

            case NetEvents.SoldierDeath:
                if (photonEvent.CustomData is object[] sDeadData) ReceiveSoldierDeath(sDeadData);
                break;

            case NetEvents.SoldierEmbarked:
                if (photonEvent.CustomData is object[] sEmbData) ReceiveSoldierEmbarked(sEmbData);
                break;

            case NetEvents.AttackEffects:
                if (photonEvent.CustomData is object[] effects && effects.Length <= EffectsPerPacket)
                    foreach (var item in effects)
                    {
                        if (item is not object[] effect || effect.Length != 8 ||
                            effect[0] is not float || effect[1] is not float || effect[2] is not float || effect[3] is not float ||
                            effect[5] is not bool || effect[6] is not int || effect[7] is not int) continue;
                        if (effect[4] is bool) ReceiveProjectileVfx(effect);
                        else if (effect[4] is int) ReceiveMeleeSlashVfx(effect);
                    }
                break;

            case NetEvents.SoldierAttackVfx:
                if (photonEvent.CustomData is object[] svfxData) ReceiveProjectileVfx(svfxData);
                break;

            case NetEvents.SoldierHeal:
                if (photonEvent.CustomData is object[] sHealData) ReceiveSoldierHeal(sHealData);
                break;

            case NetEvents.MeleeSlashVfx:
                if (photonEvent.CustomData is object[] slashData) ReceiveMeleeSlashVfx(slashData);
                break;

            case NetEvents.SoldierModSync:
                if (photonEvent.CustomData is object[] modData && modData.Length >= 2)
                {
                    Soldier modSol = Soldier.FindByNetId(System.Convert.ToInt32(modData[0]));
                    int modTier = modData.Length >= 3 ? System.Convert.ToInt32(modData[2]) : 1;
                    if (modSol != null && !modSol.IsOwnedByLocalPlayer)
                        modSol.ApplyWeaponMod((WeaponMod)System.Convert.ToInt32(modData[1]), modTier, broadcast: false);
                }
                break;

            case NetEvents.SoldierStatusSync:
                if (photonEvent.CustomData is object[] stData && stData.Length >= 3)
                {
                    Soldier stSol = Soldier.FindByNetId(System.Convert.ToInt32(stData[0]));
                    int stTier = stData.Length >= 4 ? System.Convert.ToInt32(stData[3]) : 1;
                    if (stSol != null)
                        stSol.ApplyWeaponModStatus((WeaponMod)System.Convert.ToInt32(stData[1]), stTier, System.Convert.ToInt32(stData[2]), broadcast: false);
                }
                break;

            case NetEvents.TreasureClaim:
                if (photonEvent.CustomData is object[] tcData && tcData.Length >= 1)
                {
                    OceanTreasureSystem.ReceiveNetworkClaim(System.Convert.ToInt32(tcData[0]));
                }
                break;

            case NetEvents.BuildingDestroy:
                if (photonEvent.CustomData is object[] bData) ReceiveBuildingDestroy(bData);
                break;

            case NetEvents.BuildingDamage:
                if (photonEvent.CustomData is object[] dmgData) ReceiveBuildingDamage(dmgData);
                break;

            case NetEvents.BuildingCapture:
                if (photonEvent.CustomData is object[] capData) ReceiveBuildingCapture(capData);
                break;

            case NetEvents.BuildingUpgrade:
                if (photonEvent.CustomData is object[] upgData) ReceiveBuildingUpgrade(upgData);
                break;

            case NetEvents.BuildingRepair:
                if (photonEvent.CustomData is object[] repData) ReceiveBuildingRepair(repData);
                break;

            case NetEvents.PierLine:
                if (photonEvent.CustomData is object[] pierData) ReceivePierLine(pierData);
                break;

            case NetEvents.PierHit:
                if (photonEvent.CustomData is object[] pierHit && pierHit.Length == 2 && pierHit[0] is int px && pierHit[1] is int py)
                {
                    Steg pier = BuildingManager.PierAt(new Vector2Int(px, py));
                    if (pier != null) pier.ApplyCannonHit(photonEvent.Sender, false);
                }
                break;

            case NetEvents.PierRemove:
                if (photonEvent.CustomData is object[] prData) ReceivePierRemove(prData);
                break;

            case NetEvents.ResourceNodeRemove:
                if (photonEvent.CustomData is object[] rnData && rnData.Length >= 2)
                {
                    IslandManager.RemoveResourceNodeAt(new Vector2(System.Convert.ToSingle(rnData[0]), System.Convert.ToSingle(rnData[1])), false);
                }
                break;

            case NetEvents.ShipSync:
                if (photonEvent.CustomData is object[] shipData) ReceiveShipSync(shipData);
                break;

            case NetEvents.ShipDamage:
                if (photonEvent.CustomData is object[] shDmgData) ReceiveShipDamage(shDmgData);
                break;

            case NetEvents.ShipDestroy:
                if (photonEvent.CustomData is object[] shDeadData) ReceiveShipDestroy(shDeadData);
                break;

            case NetEvents.ShipAttackVfx:
            case NetEvents.TowerFireVfx:
                if (photonEvent.CustomData is object[] pData) ReceiveProjectileVfx(pData);
                break;

            case NetEvents.WorldStateRequest:
                if (PhotonNetwork.IsMasterClient && PhotonNetwork.CurrentRoom != null)
                {
                    Player requester = PhotonNetwork.CurrentRoom.GetPlayer(photonEvent.Sender);
                    if (requester != null) SendWorldStateToPlayer(requester);
                }
                break;

            case NetEvents.WorldStateResponse:
                if (photonEvent.CustomData is Hashtable stateData)
                {
                    ReceiveWorldState(stateData);
                }
                break;
        }
    }

    // ── Event Handlers ───────────────────────────────────────────────────────

    private void ReceiveVillagerSpawn(object[] data)
    {
        if (VillagerManager.Instance == null || data.Length < 5) return;
        int ownerActor = System.Convert.ToInt32(data[0]);
        if (ownerActor == NetEvents.LocalActorNumber) return;

        for (int i = 1; i + 3 < data.Length; i += 4)
        {
            int netId = System.Convert.ToInt32(data[i]);
            Villager.Role role = (Villager.Role)System.Convert.ToInt32(data[i + 1]);
            float vx = System.Convert.ToSingle(data[i + 2]);
            float vy = System.Convert.ToSingle(data[i + 3]);

            if (VillagerManager.Instance.FindByNetId(netId) != null) continue;
            VillagerManager.Instance.SpawnVillagerAt(new Vector2(vx, vy), role, false, ownerActor, netId);
        }
    }

    private void ReceiveVillagerDestroy(object[] data)
    {
        if (VillagerManager.Instance == null || data.Length < 1) return;
        int netId = System.Convert.ToInt32(data[0]);
        Villager v = VillagerManager.Instance.FindByNetId(netId);
        if (v == null || v.isLocal) return;
        if (data.Length >= 6) v.ApplyNetworkDeath(data);
        else Destroy(v.gameObject); // Conversion or transport removal.
    }

    private void ReceiveVillagerRoleChange(object[] data)
    {
        if (VillagerManager.Instance == null || data.Length < 2) return;
        int netId = System.Convert.ToInt32(data[0]);
        Villager.Role role = (Villager.Role)System.Convert.ToInt32(data[1]);
        Villager v = VillagerManager.Instance.FindByNetId(netId);
        if (v != null && !v.isLocal) v.role = role;
    }

    private void ReceiveSoldierSpawn(object[] data)
    {
        if (data.Length < 6) return;
        int netId = System.Convert.ToInt32(data[0]);
        SoldierType type = (SoldierType)System.Convert.ToInt32(data[1]);
        WeaponMaterial mat = (WeaponMaterial)System.Convert.ToInt32(data[2]);
        int ownerActor = System.Convert.ToInt32(data[3]);
        float px = System.Convert.ToSingle(data[4]);
        float py = System.Convert.ToSingle(data[5]);
        WeaponMod mod = data.Length >= 7 ? (WeaponMod)System.Convert.ToInt32(data[6]) : WeaponMod.None;
        int modTier = data.Length >= 8 ? System.Convert.ToInt32(data[7]) : 1;

        if (Soldier.FindByNetId(netId) != null) return;
        SpawnSoldierFromNetwork(netId, type, mat, ownerActor, new Vector3(px, py, 0f), mod, modTier);
    }

    public Soldier SpawnSoldierFromNetwork(int netId, SoldierType type, WeaponMaterial mat, int ownerActor, Vector3 position, WeaponMod mod = WeaponMod.None, int modTier = 1)
    {
        bool isLocal = ownerActor == NetEvents.LocalActorNumber;
        GameObject solObj = new GameObject($"{(isLocal ? "Local" : "Remote")}_{type}_{netId}");
        solObj.transform.position = new Vector3(position.x, position.y, 0f);

        SpriteRenderer sr = solObj.AddComponent<SpriteRenderer>();
        sr.sortingOrder = 21;

        BoxCollider2D col = solObj.AddComponent<BoxCollider2D>();
        col.size = new Vector2(1.1f, 1.1f);

        Soldier s = solObj.AddComponent<Soldier>();
        s.Initialize(type, mat, isLocal ? Team.Player : Team.Enemy, ownerActor, netId, mod, modTier);

        FogRevealer fr = solObj.AddComponent<FogRevealer>();
        fr.Configure(isLocal, type == SoldierType.Bow ? 9f : 7f);

        if (!isLocal)
        {
            FogMemory.Add(solObj);
        }

        return s;
    }

    private void ReceiveSoldierMove(object[] data)
    {
        for (int i = 0; i + 2 < data.Length; i += 3)
        {
            Soldier soldier = Soldier.FindByNetId(System.Convert.ToInt32(data[i]));
            if (soldier == null || soldier.IsOwnedByLocalPlayer) continue;
            soldier.ApplyNetworkPosition(new Vector2(
                System.Convert.ToSingle(data[i + 1]), System.Convert.ToSingle(data[i + 2])));
        }
    }

    private void ReceiveSoldierDamage(object[] data)
    {
        if (data.Length < 2) return;
        int netId = System.Convert.ToInt32(data[0]);
        float amount = System.Convert.ToSingle(data[1]);
        int attackerActor = data.Length >= 3 ? System.Convert.ToInt32(data[2]) : -1;

        Soldier s = Soldier.FindByNetId(netId);
        if (s != null)
        {
            s.ApplyNetworkDamage(amount, attackerActor);
        }
    }

    private void ReceiveSoldierDeath(object[] data)
    {
        if (data.Length < 1) return;
        int netId = System.Convert.ToInt32(data[0]);
        Soldier s = Soldier.FindByNetId(netId);
        if (s != null)
        {
            s.ApplyNetworkDeath(data);
        }
    }

    private void ReceiveSoldierEmbarked(object[] data)
    {
        if (data.Length < 2) return;
        int netId = System.Convert.ToInt32(data[0]);
        bool embarked = System.Convert.ToBoolean(data[1]);
        Soldier s = Soldier.FindByNetId(netId);
        if (s != null && !s.IsOwnedByLocalPlayer)
        {
            s.SetEmbarkedVisual(embarked);
        }
    }

    private void ReceiveProjectileVfx(object[] data)
    {
        if (data.Length < 4) return;
        Vector3 from = new Vector3(System.Convert.ToSingle(data[0]), System.Convert.ToSingle(data[1]), -0.25f);
        Vector3 to = new Vector3(System.Convert.ToSingle(data[2]), System.Convert.ToSingle(data[3]), -0.25f);
        bool isCannon = data.Length >= 5 && System.Convert.ToBoolean(data[4]);
        bool isFireBolt = data.Length >= 6 && System.Convert.ToBoolean(data[5]);
        WeaponMod mod = data.Length >= 8 ? (WeaponMod)System.Convert.ToInt32(data[7]) : WeaponMod.None;
        PlayRemoteAttackAnimation(data, to);
        ArrowProjectile.SpawnVisualOnly(from, to, isCannon, isFireBolt, mod);
        if (FogProjector.IsVisible(from) || FogProjector.IsVisible(to))
        {
            if (isCannon) AudioManager.Instance?.PlayCannonSound(from);
            else AudioManager.Instance?.PlayBowSound(from);
        }
    }

    private void ReceiveSoldierHeal(object[] data)
    {
        if (data.Length < 2) return;
        int netId = System.Convert.ToInt32(data[0]);
        float newHp = System.Convert.ToSingle(data[1]);
        bool fruitBoosted = data.Length >= 3 && System.Convert.ToBoolean(data[2]);
        Soldier s = Soldier.FindByNetId(netId);
        if (s != null && !s.IsOwnedByLocalPlayer)
        {
            s.ApplyNetworkHeal(newHp, fruitBoosted);
        }
    }

    private void ReceiveMeleeSlashVfx(object[] data)
    {
        if (data.Length < 6) return;
        Vector3 from = new Vector3(System.Convert.ToSingle(data[0]), System.Convert.ToSingle(data[1]), -0.25f);
        Vector3 to = new Vector3(System.Convert.ToSingle(data[2]), System.Convert.ToSingle(data[3]), -0.25f);
        SoldierType sType = (SoldierType)System.Convert.ToInt32(data[4]);
        bool isCounter = System.Convert.ToBoolean(data[5]);
        WeaponMod mod = data.Length >= 8 ? (WeaponMod)System.Convert.ToInt32(data[7]) : WeaponMod.None;
        PlayRemoteAttackAnimation(data, to);
        CombatVFX.SpawnMeleeSlash(from, to, sType, isCounter, mod);
    }

    private static void PlayRemoteAttackAnimation(object[] data, Vector2 target)
    {
        // The unit ID is optional so existing effect events also work on their own.
        if (data.Length < 7 || data[6] is not int netId) return;
        Soldier soldier = Soldier.FindByNetId(netId);
        if (soldier != null && !soldier.IsOwnedByLocalPlayer) soldier.PlayAttackAnimation(target);
    }

    private void ReceiveBuildingDestroy(object[] data)
    {
        if (data.Length < 1) return;
        int netId = System.Convert.ToInt32(data[0]);
        BuildingInstance b = BuildingInstance.FindByNetId(netId);
        if (b != null)
        {
            b.ApplyNetworkDestroy();
        }
    }

    private void ReceiveBuildingDamage(object[] data)
    {
        if (data.Length < 2) return;
        int netId = System.Convert.ToInt32(data[0]);
        int amount = System.Convert.ToInt32(data[1]);
        int attackerActor = data.Length >= 3 ? System.Convert.ToInt32(data[2]) : -1;

        BuildingInstance b = BuildingInstance.FindByNetId(netId);
        if (b != null)
        {
            b.ApplyNetworkDamage(amount, attackerActor);
        }
    }

    private void ReceiveBuildingCapture(object[] data)
    {
        if (data.Length < 2) return;
        int warehouseNetId = System.Convert.ToInt32(data[0]);
        int newOwnerActor = System.Convert.ToInt32(data[1]);

        BuildingInstance wb = BuildingInstance.FindByNetId(warehouseNetId);
        if (wb != null)
        {
            wb.ApplyNetworkIslandCapture(newOwnerActor);
        }
    }

    private void ReceiveBuildingUpgrade(object[] data)
    {
        if (data.Length < 2) return;
        int netId = System.Convert.ToInt32(data[0]);
        int newLevel = System.Convert.ToInt32(data[1]);

        BuildingInstance b = BuildingInstance.FindByNetId(netId);
        if (b != null)
        {
            b.ApplyNetworkUpgrade(newLevel);
        }
    }

    private void ReceiveBuildingRepair(object[] data)
    {
        if (data.Length < 2) return;
        int netId = System.Convert.ToInt32(data[0]);
        int newHP = System.Convert.ToInt32(data[1]);

        BuildingInstance b = BuildingInstance.FindByNetId(netId);
        if (b != null)
        {
            b.ApplyNetworkRepair(newHP);
        }
    }

    private void ReceivePierLine(object[] data)
    {
        if (BuildingManager.Instance == null || data.Length < 1) return;
        int ownerActor = System.Convert.ToInt32(data[0]);
        for (int i = 1; i + 1 < data.Length; i += 2)
        {
            int gx = System.Convert.ToInt32(data[i]);
            int gy = System.Convert.ToInt32(data[i + 1]);
            BuildingManager.Instance.PlaceStegAt(new Vector2(gx, gy), ownerActor == NetEvents.LocalActorNumber, true, ownerActor);
        }
    }

    private void ReceivePierRemove(object[] data)
    {
        if (data.Length < 2) return;
        Vector2Int grid = new Vector2Int(System.Convert.ToInt32(data[0]), System.Convert.ToInt32(data[1]));
        BuildingManager.RemoveStegAtGrid(grid, false);
    }

    private void ReceiveShipSync(object[] data)
    {
        for (int i = 0; i + 3 < data.Length; i += 4)
        {
            Ship ship = Ship.FindByNetId(System.Convert.ToInt32(data[i]));
            if (ship == null || ship.isLocal) continue;
            Vector2 position = new Vector2(
                System.Convert.ToSingle(data[i + 1]), System.Convert.ToSingle(data[i + 2]));
            ship.ApplyNetworkTransform(position, System.Convert.ToSingle(data[i + 3]));
        }
    }

    private void ReceiveShipDamage(object[] data)
    {
        if (data.Length < 2) return;
        int shipNetId = System.Convert.ToInt32(data[0]);
        int dmg = System.Convert.ToInt32(data[1]);
        Ship ship = Ship.FindByNetId(shipNetId);
        if (ship != null) ship.ApplyNetworkDamage(dmg);
    }

    private void ReceiveShipDestroy(object[] data)
    {
        if (data.Length < 1) return;
        int shipNetId = System.Convert.ToInt32(data[0]);
        Ship ship = Ship.FindByNetId(shipNetId);
        if (ship != null) ship.ApplyNetworkDestroy();
    }

    // ── Late-Join World State Sync ───────────────────────────────────────────

    private void RequestWorldState()
    {
        Debug.Log("[GameManager] Late-joiner requesting world state from MasterClient...");
        NetEvents.RaiseReliable(NetEvents.WorldStateRequest, null, ReceiverGroup.MasterClient);
    }

    private void SendWorldStateToPlayer(Player targetPlayer)
    {
        if (targetPlayer == null) return;
        Hashtable state = new Hashtable();

        // 1. Buildings (including netId, ownerActor, HP, level, constructed state)
        List<object> buildingsList = new List<object>();
        foreach (BuildingInstance b in BuildingInstance.AllBuildings)
        {
            if (b == null || b.isPreBuiltLodging) continue;
            string bName = b.data != null ? b.data.buildingName : b.GetDisplayName();
            buildingsList.Add(b.netId);
            buildingsList.Add(b.ownerActorNumber);
            buildingsList.Add(bName);
            buildingsList.Add(b.transform.position.x);
            buildingsList.Add(b.transform.position.y);
            buildingsList.Add(Mathf.RoundToInt(b.transform.rotation.eulerAngles.z));
            buildingsList.Add(b.footprintWidthOverride);
            buildingsList.Add(b.footprintHeightOverride);
            buildingsList.Add(b.currentHP);
            buildingsList.Add(b.houseLevel);
            buildingsList.Add(b.IsConstructed());
        }
        state[(byte)0] = buildingsList.ToArray();

        // 2. Standalone Stegs
        List<object> stegsList = new List<object>();
        List<int> pierStats = new List<int>();
        foreach (Vector2Int g in BuildingManager.GetStegPositions())
        {
            stegsList.Add(g.x);
            stegsList.Add(g.y);
            Steg pier = BuildingManager.PierAt(g);
            pierStats.Add(pier.OwnerActor);
            pierStats.Add(pier.HP);
        }
        state[(byte)1] = stegsList.ToArray();
        state[(byte)6] = pierStats.ToArray();

        // 3. Villagers (excluding targetPlayer's own)
        List<object> villagersList = new List<object>();
        if (VillagerManager.Instance != null)
        {
            foreach (Villager v in VillagerManager.Instance.ActiveVillagers)
            {
                if (v == null || v.ownerActorNumber == targetPlayer.ActorNumber) continue;
                villagersList.Add(v.netId);
                villagersList.Add(v.ownerActorNumber);
                villagersList.Add((int)v.role);
                villagersList.Add(v.transform.position.x);
                villagersList.Add(v.transform.position.y);
            }
        }
        state[(byte)2] = villagersList.ToArray();

        // 4. Soldiers
        List<object> soldiersList = new List<object>();
        foreach (Soldier s in Soldier.ActiveSoldiers)
        {
            if (s == null || s.ownerActorNumber == targetPlayer.ActorNumber) continue;
            soldiersList.Add(s.netId);
            soldiersList.Add((int)s.soldierType);
            soldiersList.Add((int)s.weaponMaterial);
            soldiersList.Add(s.ownerActorNumber);
            soldiersList.Add(s.transform.position.x);
            soldiersList.Add(s.transform.position.y);
            soldiersList.Add(s.currentHealth);
        }
        state[(byte)3] = soldiersList.ToArray();

        // 5. Removed Resource Nodes
        var removedNodes = IslandManager.GetRemovedResourceNodes();
        List<object> rnList = new List<object>(removedNodes.Count * 2);
        for (int i = 0; i < removedNodes.Count; i++)
        {
            rnList.Add(removedNodes[i].x);
            rnList.Add(removedNodes[i].y);
        }
        state[(byte)4] = rnList.ToArray();

        // 6. Main Warehouses current HP & owner (in case damaged or captured before late-join!)
        List<object> mainWhList = new List<object>();
        foreach (BuildingInstance b in BuildingInstance.AllBuildings)
        {
            if (b == null || !b.isPreBuiltLodging) continue;
            mainWhList.Add(b.netId);
            mainWhList.Add(b.ownerActorNumber);
            mainWhList.Add(b.currentHP);
        }
        state[(byte)5] = mainWhList.ToArray();

        NetEvents.RaiseReliableToActor(NetEvents.WorldStateResponse, state, targetPlayer.ActorNumber);
        Debug.Log($"[GameManager] Sent full world state to late-joiner {targetPlayer.NickName}.");
    }

    private void ReceiveWorldState(Hashtable stateData)
    {
        if (worldStateApplied || stateData == null) return;
        worldStateApplied = true;
        int localActor = NetEvents.LocalActorNumber;

        // 1. Buildings
        if (stateData.TryGetValue((byte)0, out object bObj) && bObj is object[] buildings && BuildingManager.Instance != null)
        {
            for (int i = 0; i + 10 < buildings.Length; i += 11)
            {
                int netId = System.Convert.ToInt32(buildings[i]);
                int ownerActor = System.Convert.ToInt32(buildings[i + 1]);
                string bName = (string)buildings[i + 2];
                float x = System.Convert.ToSingle(buildings[i + 3]);
                float y = System.Convert.ToSingle(buildings[i + 4]);
                int rot = System.Convert.ToInt32(buildings[i + 5]);
                int w = System.Convert.ToInt32(buildings[i + 6]);
                int h = System.Convert.ToInt32(buildings[i + 7]);
                int hp = System.Convert.ToInt32(buildings[i + 8]);
                int lvl = System.Convert.ToInt32(buildings[i + 9]);
                bool constructed = System.Convert.ToBoolean(buildings[i + 10]);

                if (BuildingInstance.FindByNetId(netId) != null) continue;
                BuildingData bData = BuildingManager.Instance.GetBuildingDataByName(bName);
                if (bData == null) continue;

                BuildingInstance bi = BuildingManager.Instance.SpawnBuilding(
                    bData, new Vector2(x, y), ownerActor == localActor, rot, w, h, ownerActor, netId, constructed);
                if (bi != null)
                {
                    // Apply house upgrade FIRST so maxHP includes the upgrade bonus before clamping HP!
                    if (lvl > 1) bi.ApplyNetworkUpgrade(lvl);
                    bi.currentHP = Mathf.Clamp(hp, 1, bi.maxHP);
                    bi.UpdateHealthBar();
                }
            }
        }

        // 2. Stegs
        if (stateData.TryGetValue((byte)1, out object stObj) && stObj is object[] stegs && BuildingManager.Instance != null)
        {
            stateData.TryGetValue((byte)6, out object stats);
            int[] pierStats = stats as int[];
            for (int i = 0; i + 1 < stegs.Length; i += 2)
            {
                int gx = System.Convert.ToInt32(stegs[i]);
                int gy = System.Convert.ToInt32(stegs[i + 1]);
                bool hasStats = pierStats != null && i + 1 < pierStats.Length;
                int owner = hasStats ? pierStats[i] : 0;
                int hp = hasStats ? pierStats[i + 1] : Steg.MaxHP;
                Steg existing = BuildingManager.PierAt(new Vector2Int(gx, gy));
                if (existing != null) existing.SetState(owner, hp);
                else BuildingManager.Instance.PlaceStegAt(new Vector2(gx, gy), owner == NetEvents.LocalActorNumber, true, owner, hp);
            }
        }

        // 3. Villagers
        if (stateData.TryGetValue((byte)2, out object vObj) && vObj is object[] villagers && VillagerManager.Instance != null)
        {
            for (int i = 0; i + 4 < villagers.Length; i += 5)
            {
                int netId = System.Convert.ToInt32(villagers[i]);
                int ownerActor = System.Convert.ToInt32(villagers[i + 1]);
                Villager.Role role = (Villager.Role)System.Convert.ToInt32(villagers[i + 2]);
                float x = System.Convert.ToSingle(villagers[i + 3]);
                float y = System.Convert.ToSingle(villagers[i + 4]);
                if (ownerActor == localActor || VillagerManager.Instance.FindByNetId(netId) != null) continue;
                VillagerManager.Instance.SpawnVillagerAt(new Vector2(x, y), role, false, ownerActor, netId);
            }
        }

        // 4. Soldiers
        if (stateData.TryGetValue((byte)3, out object sObj) && sObj is object[] soldiers)
        {
            for (int i = 0; i + 6 < soldiers.Length; i += 7)
            {
                int netId = System.Convert.ToInt32(soldiers[i]);
                SoldierType type = (SoldierType)System.Convert.ToInt32(soldiers[i + 1]);
                WeaponMaterial mat = (WeaponMaterial)System.Convert.ToInt32(soldiers[i + 2]);
                int ownerActor = System.Convert.ToInt32(soldiers[i + 3]);
                float x = System.Convert.ToSingle(soldiers[i + 4]);
                float y = System.Convert.ToSingle(soldiers[i + 5]);
                float hp = System.Convert.ToSingle(soldiers[i + 6]);
                if (ownerActor == localActor || Soldier.FindByNetId(netId) != null) continue;

                Soldier s = SpawnSoldierFromNetwork(netId, type, mat, ownerActor, new Vector3(x, y, 0f));
                if (s != null) s.SetHealthDirect(hp);
            }
        }

        // 5. Removed Resource Nodes
        if (stateData.TryGetValue((byte)4, out object rnObj) && rnObj is object[] rns)
        {
            for (int i = 0; i + 1 < rns.Length; i += 2)
            {
                IslandManager.RemoveResourceNodeAt(new Vector2(System.Convert.ToSingle(rns[i]), System.Convert.ToSingle(rns[i + 1])), false);
            }
        }

        // 6. Main Warehouses HP & owner sync
        if (stateData.TryGetValue((byte)5, out object mwhObj) && mwhObj is object[] mwhs)
        {
            for (int i = 0; i + 2 < mwhs.Length; i += 3)
            {
                int mNetId = System.Convert.ToInt32(mwhs[i]);
                int mOwner = System.Convert.ToInt32(mwhs[i + 1]);
                int mHp = System.Convert.ToInt32(mwhs[i + 2]);
                BuildingInstance mbi = BuildingInstance.FindByNetId(mNetId);
                if (mbi != null)
                {
                    bool newLocal = mOwner == localActor;
                    mbi.ownerActorNumber = mOwner;
                    mbi.isLocal = newLocal;
                    mbi.currentHP = Mathf.Clamp(mHp, 1, mbi.maxHP);
                    Warehouse wh = mbi.GetComponent<Warehouse>();
                    if (wh != null)
                    {
                        wh.currentHealth = mbi.currentHP;
                        wh.SetOwner(newLocal, mOwner);
                    }
                    FogRevealer fr = mbi.GetComponent<FogRevealer>();
                    if (fr != null) fr.Configure(newLocal, fr.radius > 0f ? fr.radius : 16f);
                    FogMemory fm = mbi.GetComponent<FogMemory>();
                    if (newLocal && fm != null) Destroy(fm);
                    else if (!newLocal && fm == null) FogMemory.Add(mbi.gameObject);
                    mbi.ApplyOwnerVisualTint();
                    mbi.UpdateHealthBar();
                }
            }
        }
    }

    // ── Victory / Defeat Evaluation ──────────────────────────────────────────

    private void CheckVictoryDefeatState()
    {
        if (WarehouseManager.Instance == null || IsMatchEnded) return;
        int localWarehouses = WarehouseManager.Instance.GetLocalWarehouseCount();
        int enemyWarehouses = WarehouseManager.Instance.GetEnemyWarehouseCount();

        if (localWarehouses > 0) hasEverHadLocalWarehouse = true;
        if (enemyWarehouses > 0) hasEverHadEnemyWarehouse = true;

        // Only evaluate defeat/victory once warehouses actually existed (never false-triggers on startup!)
        if (hasEverHadLocalWarehouse && localWarehouses <= 0)
        {
            TriggerMatchEnd(false, "Alle deine Lagerhäuser wurden zerstört oder erobert!");
        }
        else if (hasEverHadEnemyWarehouse && enemyWarehouses <= 0)
        {
            TriggerMatchEnd(true, "Du hast alle feindlichen Inseln erobert!");
        }
    }

    private bool IsTestModeRoom()
    {
        return PhotonNetwork.InRoom &&
               PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue("TestMode", out object v) &&
               v is bool b && b;
    }

    public void TriggerMatchEnd(bool victory, string reason)
    {
        if (IsMatchEnded) return;
        IsMatchEnded = true;
        Player_UI.Instance?.ShowGameOverModal(victory, reason);
    }

    // ── Photon Room Callbacks ────────────────────────────────────────────────

    public override void OnPlayerEnteredRoom(Player newPlayer)
    {
        if (!isGameScene) return;
        VillagerManager.Instance?.RefreshVillagerSnapshots();
        UpdateStatusText();
        NotificationManager.Instance?.Notify("player_join", $"{newPlayer.NickName} ist dem Spiel beigetreten.", 3f, NotificationType.Info);

        if (!actorToIsland.ContainsKey(newPlayer.ActorNumber))
        {
            int idx = GetNextFreeIslandIndex();
            actorToIsland[newPlayer.ActorNumber] = idx;
            if (PhotonNetwork.IsMasterClient) SaveIslandAssignments();
        }

        if (IslandManager.Instance != null && IslandManager.Instance.IsGenerated && BuildingManager.Instance != null)
        {
            int idx = actorToIsland[newPlayer.ActorNumber];
            Vector2 pos = IslandManager.Instance.GetIslandPosition(idx);
            BuildingManager.Instance.SpawnMainWarehouse(pos, false, newPlayer.ActorNumber);
        }

        Player_UI.Instance?.RefreshScoreboard();
    }

    public override void OnPlayerLeftRoom(Player otherPlayer)
    {
        if (!isGameScene) return;
        UpdateStatusText();
        NotificationManager.Instance?.Notify("player_left", $"{otherPlayer.NickName} hat das Spiel verlassen.", 4f, NotificationType.Warning);
        Player_UI.Instance?.RefreshScoreboard();
    }

    public override void OnMasterClientSwitched(Player newMasterClient)
    {
        if (!isGameScene) return;
        IslandWarlordAI.TakeOverAsMasterClient();
        NotificationManager.Instance?.Notify("host_switch", $"Neuer Host: {newMasterClient.NickName}", 4f, NotificationType.Info);
        Player_UI.Instance?.RefreshScoreboard();
    }

    public void ReturnToMenu()
    {
        Time.timeScale = 1f;
        MainMenu.PendingLeaveRoomOnStart = true;
        if (PhotonNetwork.InRoom)
        {
            PhotonNetwork.LeaveRoom(false);
        }
        else if (PhotonNetwork.IsConnected)
        {
            PhotonNetwork.Disconnect();
        }
        else
        {
            MainMenu.PendingLeaveRoomOnStart = false;
            SceneManager.LoadScene(SceneNames.StartMenuScene);
        }
    }

    public override void OnLeftRoom()
    {
        if (!isGameScene) return;
        Time.timeScale = 1f;
        MainMenu.PendingLeaveRoomOnStart = false;
        SceneManager.LoadScene(SceneNames.StartMenuScene);
    }

    public override void OnDisconnected(DisconnectCause cause)
    {
        if (!isGameScene) return;
        Time.timeScale = 1f;
        MainMenu.PendingLeaveRoomOnStart = false;
        MainMenu.LastNoticeMessage = $"Verbindung im Spiel getrennt ({cause}).";
        SceneManager.LoadScene(SceneNames.StartMenuScene);
    }

    private void UpdateStatusText()
    {
        if (gameStatusText != null)
        {
            int count = PhotonNetwork.InRoom ? PhotonNetwork.CurrentRoom.PlayerCount : 1;
            gameStatusText.text = $"Spieler: {count}";
        }
    }

    // ── Polished In-Game Chat UI ─────────────────────────────────────────────

    private void TryBuildGameChatUI()
    {
        if (chatBuilt) return;
        Transform hudParent = Player_UI.Instance != null ? Player_UI.Instance.LayerHUD : null;
        if (hudParent == null)
        {
            Canvas canvas = FindAnyObjectByType<Canvas>();
            if (canvas == null) return;
            hudParent = canvas.transform;
        }
        chatBuilt = true;

        // Chat Panel (Bottom-Left, safely above BottomCommandDock on all resolutions!)
        chatPanelRoot = UITheme.CreateRect("GameChatPanel", hudParent);
        chatPanelRoot.anchorMin = new Vector2(0f, 0f);
        chatPanelRoot.anchorMax = new Vector2(0f, 0f);
        chatPanelRoot.pivot = new Vector2(0f, 0f);
        chatPanelRoot.anchoredPosition = new Vector2(16f, 84f);
        chatPanelRoot.sizeDelta = new Vector2(390f, 250f);
        UITheme.ApplyPanelStyle(chatPanelRoot.gameObject, UITheme.PanelBg, UITheme.BorderGoldSoft);

        // Header
        TextMeshProUGUI title = UITheme.CreateText(chatPanelRoot, "Title", "Chat  <size=11><color=#94A3B8>[T]</color></size>", 14f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        title.rectTransform.anchorMin = new Vector2(0f, 1f);
        title.rectTransform.anchorMax = new Vector2(1f, 1f);
        title.rectTransform.pivot = new Vector2(0.5f, 1f);
        title.rectTransform.anchoredPosition = new Vector2(0f, -8f);
        title.rectTransform.sizeDelta = new Vector2(-24f, 24f);

        Button closeBtn = UITheme.CreateButton(chatPanelRoot, "CloseChat", "×", UITheme.ButtonNeutral, UITheme.BorderSubtle, 13f, CloseChatPanel);
        RectTransform cRT = closeBtn.GetComponent<RectTransform>();
        cRT.anchorMin = new Vector2(1f, 1f);
        cRT.anchorMax = new Vector2(1f, 1f);
        cRT.pivot = new Vector2(1f, 1f);
        cRT.anchoredPosition = new Vector2(-8f, -6f);
        cRT.sizeDelta = new Vector2(26f, 26f);

        // Scroll log
        RectTransform scrollRT = UITheme.CreateRect("ChatScroll", chatPanelRoot);
        scrollRT.anchorMin = new Vector2(0f, 0f);
        scrollRT.anchorMax = new Vector2(1f, 1f);
        scrollRT.offsetMin = new Vector2(12f, 52f);
        scrollRT.offsetMax = new Vector2(-12f, -38f);
        UITheme.ApplyPanelStyle(scrollRT.gameObject, UITheme.PanelBgDeep, UITheme.BorderSubtle, true);
        scrollRT.gameObject.AddComponent<RectMask2D>();

        chatScrollRect = scrollRT.gameObject.AddComponent<ScrollRect>();
        UITheme.ConfigureScrollRect(chatScrollRect);

        RectTransform contentRT = UITheme.CreateRect("Content", scrollRT);
        contentRT.anchorMin = new Vector2(0f, 1f);
        contentRT.anchorMax = new Vector2(1f, 1f);
        contentRT.pivot = new Vector2(0.5f, 1f);
        contentRT.offsetMin = new Vector2(8f, 0f);
        contentRT.offsetMax = new Vector2(-8f, 0f);
        contentRT.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        chatLogText = contentRT.gameObject.AddComponent<TextMeshProUGUI>();
        chatLogText.fontSize = 13f;
        chatLogText.color = UITheme.TextPrimary;
        chatLogText.alignment = TextAlignmentOptions.TopLeft;
        chatLogText.textWrappingMode = TextWrappingModes.Normal;
        chatLogText.raycastTarget = false;

        chatScrollRect.viewport = scrollRT;
        chatScrollRect.content = contentRT;

        // Input Row
        RectTransform inputRow = UITheme.CreateRect("InputRow", chatPanelRoot);
        inputRow.anchorMin = new Vector2(0f, 0f);
        inputRow.anchorMax = new Vector2(1f, 0f);
        inputRow.pivot = new Vector2(0.5f, 0f);
        inputRow.anchoredPosition = new Vector2(0f, 10f);
        inputRow.sizeDelta = new Vector2(-24f, 34f);

        HorizontalLayoutGroup hlg = inputRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        hlg.spacing = 6f;
        hlg.childControlWidth = true;
        hlg.childControlHeight = true;
        hlg.childForceExpandWidth = false;

        chatInputField = UITheme.CreateInputField(inputRow, "ChatInput", "Nachricht senden...", 13f, 120);
        chatInputField.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
        chatInputField.onSubmit.AddListener(_ => SubmitChatInput());

        Button sendBtn = UITheme.CreateButton(inputRow, "SendBtn", "Senden", UITheme.ButtonPrimary, UITheme.BorderGoldSoft, 13f, SubmitChatInput);
        sendBtn.gameObject.AddComponent<LayoutElement>().preferredWidth = 76f;

        AddChatMessage("<color=#94A3B8><i>Spiel-Chat bereit. Drücke [T] zum Öffnen/Schließen.</i></color>");
        chatPanelRoot.gameObject.SetActive(false);

        // Toggle pill button
        Button toggleBtn = UITheme.CreateButton(hudParent, "ChatToggleBtn", PointerInput.Mobile ? "Chat" : "Chat [T]", UITheme.PanelBg, UITheme.BorderGoldSoft, 13f, ToggleChatPanel);
        chatToggleButtonGO = toggleBtn.gameObject;
        RectTransform tRT = toggleBtn.GetComponent<RectTransform>();
        tRT.anchorMin = new Vector2(0f, 0f);
        tRT.anchorMax = new Vector2(0f, 0f);
        tRT.pivot = new Vector2(0f, 0f);
        tRT.anchoredPosition = new Vector2(16f, 16f);
        tRT.sizeDelta = PointerInput.Mobile ? new Vector2(110, 58) : new Vector2(110f, 40f);

        // Unread badge
        RectTransform badgeRT = UITheme.CreateRect("UnreadBadge", tRT);
        chatUnreadBadgeGO = badgeRT.gameObject;
        badgeRT.anchorMin = new Vector2(1f, 1f);
        badgeRT.anchorMax = new Vector2(1f, 1f);
        badgeRT.pivot = new Vector2(0.5f, 0.5f);
        badgeRT.anchoredPosition = new Vector2(-4f, -4f);
        badgeRT.sizeDelta = new Vector2(22f, 22f);
        Image bImg = badgeRT.gameObject.AddComponent<Image>();
        bImg.sprite = UITheme.CircleSprite;
        bImg.color = UITheme.AccentRedHi;
        bImg.raycastTarget = false;

        chatUnreadCountText = UITheme.CreateText(badgeRT, "Count", "0", 11f, Color.white, TextAlignmentOptions.Center, FontStyles.Bold);
        chatUnreadCountText.rectTransform.anchorMin = Vector2.zero;
        chatUnreadCountText.rectTransform.anchorMax = Vector2.one;
        chatUnreadCountText.rectTransform.offsetMin = Vector2.zero;
        chatUnreadCountText.rectTransform.offsetMax = Vector2.zero;
        chatUnreadBadgeGO.SetActive(false);
    }

    private void ToggleChatPanel()
    {
        if (chatPanelRoot == null || chatToggleButtonGO == null) return;
        bool show = !chatPanelRoot.gameObject.activeSelf;
        chatPanelRoot.gameObject.SetActive(show);
        chatToggleButtonGO.SetActive(!show);

        if (show)
        {
            unreadChatCount = 0;
            UpdateUnreadBadge();
            if (chatInputField != null) chatInputField.ActivateInputField();
        }
    }

    private void CloseChatPanel()
    {
        if (chatPanelRoot != null) chatPanelRoot.gameObject.SetActive(false);
        if (chatToggleButtonGO != null) chatToggleButtonGO.SetActive(true);
    }

    private void UpdateUnreadBadge()
    {
        if (chatUnreadBadgeGO == null) return;
        chatUnreadBadgeGO.SetActive(unreadChatCount > 0);
        if (chatUnreadCountText != null)
            chatUnreadCountText.text = unreadChatCount > 9 ? "9+" : unreadChatCount.ToString();
    }

    private void SubmitChatInput()
    {
        if (chatInputField == null) return;
        string msg = LobbyManager.SanitizeRichText(chatInputField.text.Trim());
        if (string.IsNullOrEmpty(msg)) return;

        int actor = NetEvents.LocalActorNumber;
        string hex = PlayerColorUtility.GetHexForActor(actor, true);
        string rawName = string.IsNullOrEmpty(PhotonNetwork.NickName) ? $"Spieler {actor}" : PhotonNetwork.NickName;
        string sender = LobbyManager.SanitizeRichText(rawName);
        string formatted = $"<color=#{hex}><b>{sender}:</b></color> {msg}";

        if (PhotonNetwork.InRoom)
        {
            NetEvents.RaiseReliable(NetEvents.Chat, formatted, ReceiverGroup.All);
        }
        else
        {
            AddChatMessage(formatted);
        }

        chatInputField.text = string.Empty;
        chatInputField.ActivateInputField();
    }

    private void AddChatMessage(string msg)
    {
        chatMessages.Add(msg);
        while (chatMessages.Count > MaxChatMessages) chatMessages.RemoveAt(0);
        if (chatLogText != null)
        {
            chatLogText.text = string.Join("\n", chatMessages);
            Canvas.ForceUpdateCanvases();
            if (chatScrollRect != null) chatScrollRect.verticalNormalizedPosition = 0f;
        }
    }

    private static string StripRichText(string input)
    {
        return System.Text.RegularExpressions.Regex.Replace(input ?? "", "<.*?>", string.Empty);
    }
}
