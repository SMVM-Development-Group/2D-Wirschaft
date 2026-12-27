using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using TMPro;
using Photon.Pun;
using Photon.Realtime;
using ExitGames.Client.Photon;

/// <summary>
/// Clean, resilient Start Menu & Photon Lobby browser.
/// Fixes:
/// - Deadlock when returning from LobbyScene while already connected to Photon
/// - Conflicting non-MasterClient PhotonNetwork.LoadLevel with AutomaticallySyncScene
/// - Stale/empty player name when joining directly from room list
/// - Missing GameStarted in CustomRoomPropertiesForLobby
/// - Stale room list count & missing reconnect recovery on disconnect
/// - Time.timeScale reset when returning from accelerated matches
/// </summary>
public class MainMenu : MonoBehaviourPunCallbacks
{
    [Header("UI References (Preserved Scene Bindings)")]
    [SerializeField] private TMP_InputField playerNameInput;
    [SerializeField] private TMP_InputField roomNameInput;
    [SerializeField] private TMP_Dropdown maxPlayersDropdown;
    [SerializeField] private Button createRoomButton;
    [SerializeField] private Button joinRandomButton;
    [SerializeField] private Button joinByNameButton;
    [SerializeField] private TextMeshProUGUI statusText;
    [SerializeField] private Button testLobbyButton;

    private const string PlayerNamePrefKey = "PlayerName";
    private const int DefaultMaxPlayers = 4;

    /// <summary>Set true ONLY when user explicitly chose to leave a lobby/match.</summary>
    public static bool PendingLeaveRoomOnStart;
    /// <summary>Optional diagnostic status shown on return from Lobby/Game.</summary>
    public static string LastNoticeMessage;

    internal readonly Dictionary<string, RoomInfo> cachedRoomList = new Dictionary<string, RoomInfo>();

    // Runtime polished UI references
    private TMP_InputField runtimePlayerNameInput;
    private TMP_InputField runtimeRoomNameInput;
    private Button runtimeCreateBtn;
    private Button runtimeJoinRandomBtn;
    private Button runtimeJoinByNameBtn;
    private Button runtimeTestLobbyBtn;
    private Button runtimeOfflineBtn;
    private Button runtimeReconnectBtn;
    private Button[] maxPlayerButtons;
    private Button[] worldSizeButtons;
    private TMP_InputField roomFilterInput;
    internal string captain, voyageName = "Sunset Bay";
    internal bool hidden;
    internal int selectedMaxPlayers = DefaultMaxPlayers;
    private string selectedWorldSize = "Standard";
    private string roomFilterQuery = "";

    private TextMeshProUGUI runtimeStatusText;
    private Image statusDotImage;
    private RectTransform roomListContent;
    private TextMeshProUGUI roomListHeaderText;
    private TextMeshProUGUI roomListEmptyText;
    private bool isJoiningOrCreating;
    private bool pendingOfflineSolo;

    private void Start()
    {
        Time.timeScale = 1f;
        Application.runInBackground = true;
        PhotonNetwork.KeepAliveInBackground = 60f;
        PhotonNetwork.IsMessageQueueRunning = true;
        PhotonNetwork.AutomaticallySyncScene = PhotonNetwork.InRoom;
        PhotonNetwork.OfflineMode = false;

        LoadSavedPlayerName();
        Voyage.Show(this);
        SetConnectionActionsInteractable(false);

        InitializePhotonConnection();

        if (!string.IsNullOrEmpty(LastNoticeMessage))
        {
            Voyage.MenuError();
            SetStatus(LastNoticeMessage, UITheme.TextWarning);
            LastNoticeMessage = null;
        }
    }

    private void InitializePhotonConnection()
    {
        cachedRoomList.Clear();
        RefreshRoomListUI();

        ClientState state = PhotonNetwork.NetworkClientState;
        if (PhotonNetwork.InRoom)
        {
            if (PendingLeaveRoomOnStart)
            {
                PendingLeaveRoomOnStart = false;
                SetStatus("Verlasse vorherigen Raum...", UITheme.TextWarning);
                PhotonNetwork.LeaveRoom(false);
                return;
            }

            // Still legitimately in a room (e.g. synced while host transitioned) -> go straight to Lobby/Game instead of kicking!
            bool started = IsCurrentRoomGameStarted();
            SetStatus("Betrete Raum...", UITheme.TextPositive);
            PhotonNetwork.LoadLevel(started ? SceneNames.GameScene : SceneNames.LobbyScene);
            return;
        }
        PendingLeaveRoomOnStart = false;

        if (PhotonNetwork.InLobby)
        {
            SetStatus("Verbunden mit Photon-Lobby. Bereit!", UITheme.TextPositive);
            SetConnectionActionsInteractable(true);
            return;
        }

        if (state == ClientState.ConnectedToMasterServer)
        {
            SetStatus("Trete Lobby bei...", UITheme.TextWarning);
            if (!PhotonNetwork.JoinLobby())
            {
                SetStatus("Lobby nicht erreichbar. Bitte Reconnect wählen.", UITheme.TextNegative);
                ShowReconnectButton(true);
            }
            return;
        }

        if (state == ClientState.ConnectingToMasterServer ||
            state == ClientState.ConnectingToNameServer ||
            state == ClientState.Authenticating ||
            state == ClientState.JoiningLobby ||
            state == ClientState.DisconnectingFromGameServer)
        {
            SetStatus("Verbinde mit Photon-Server...", UITheme.TextWarning);
            return;
        }

        SetStatus("Verbinde mit Photon...", UITheme.TextWarning);
        if (!PhotonNetwork.ConnectUsingSettings())
        {
            SetStatus("Verbindung konnte nicht gestartet werden.", UITheme.TextNegative);
            ShowReconnectButton(true);
        }
    }

    private void LoadSavedPlayerName()
    {
        string saved = PlayerPrefs.GetString(PlayerNamePrefKey, "");
        if (string.IsNullOrWhiteSpace(saved))
        {
            saved = "Spieler" + Random.Range(100, 999);
        }

        if (playerNameInput != null) playerNameInput.text = saved;
        PhotonNetwork.NickName = saved;
    }

    private string GetCurrentPlayerName()
    {
        if (captain != null) return captain.Trim();
        string name = runtimePlayerNameInput != null
            ? runtimePlayerNameInput.text
            : (playerNameInput != null ? playerNameInput.text : PhotonNetwork.NickName);
        return (name ?? string.Empty).Trim();
    }

    private string GetCurrentRoomName()
    {
        if (voyageName != null) return voyageName.Trim();
        string name = runtimeRoomNameInput != null
            ? runtimeRoomNameInput.text
            : (roomNameInput != null ? roomNameInput.text : string.Empty);
        return (name ?? string.Empty).Trim();
    }

    private bool PreparePlayerName()
    {
        string name = GetCurrentPlayerName();
        if (string.IsNullOrEmpty(name))
        {
            SetStatus("Bitte gib zuerst einen Spielernamen ein.", UITheme.TextNegative);
            return false;
        }

        PhotonNetwork.NickName = name;
        PlayerPrefs.SetString(PlayerNamePrefKey, name);
        PlayerPrefs.Save();

        if (playerNameInput != null) playerNameInput.text = name;
        return true;
    }

    // ── Photon Callbacks ─────────────────────────────────────────────────────

    public override void OnConnectedToMaster()
    {
        isJoiningOrCreating = false;
        ShowReconnectButton(false);
        SetStatus("Mit Master-Server verbunden. Trete Lobby bei...", UITheme.TextWarning);
        if (!PhotonNetwork.InLobby)
        {
            if (!PhotonNetwork.JoinLobby())
            {
                SetStatus("Lobby nicht erreichbar. Bitte Reconnect wählen.", UITheme.TextNegative);
                ShowReconnectButton(true);
            }
        }
    }

    private bool refreshingRooms;
    internal void RefreshPublicRooms()
    {
        if (refreshingRooms || isJoiningOrCreating) return;
        if (!PhotonNetwork.InLobby)
        {
            if (!PhotonNetwork.InRoom) InitializePhotonConnection();
            return;
        }
        // Photon sends a fresh full list on lobby entry, then only deltas.
        refreshingRooms = PhotonNetwork.LeaveLobby();
        if (refreshingRooms) SetStatus("Aktualisiere Raumliste ...", UITheme.TextWarning);
        else SetStatus("Aktualisierung fehlgeschlagen. Bitte erneut versuchen.", UITheme.TextNegative);
    }

    public override void OnLeftLobby()
    {
        if (!refreshingRooms) return;
        refreshingRooms = false;
        InitializePhotonConnection();
    }

    public override void OnJoinedLobby()
    {
        isJoiningOrCreating = false;
        cachedRoomList.Clear();
        RefreshRoomListUI();
        ShowReconnectButton(false);
        SetStatus("Bereit! Erstelle eine Lobby oder tritt einer bei.", UITheme.TextPositive);
        SetConnectionActionsInteractable(true);
    }

    public override void OnLeftRoom()
    {
        cachedRoomList.Clear();
        RefreshRoomListUI();
        if (PhotonNetwork.NetworkClientState == ClientState.ConnectedToMasterServer)
        {
            if (!PhotonNetwork.JoinLobby())
            {
                SetStatus("Lobby nicht erreichbar. Bitte Reconnect wählen.", UITheme.TextNegative);
                ShowReconnectButton(true);
            }
        }
    }

    public override void OnDisconnected(DisconnectCause cause)
    {
        refreshingRooms = false;
        isJoiningOrCreating = false;
        cachedRoomList.Clear();
        RefreshRoomListUI();
        SetConnectionActionsInteractable(false);

        if (pendingOfflineSolo)
        {
            pendingOfflineSolo = false;
            StartOfflineSoloRoomNow();
            return;
        }

        if (cause == DisconnectCause.DisconnectByClientLogic)
        {
            SetStatus("Getrennt. Klicke 'Neu verbinden' für Online-Spiele.", UITheme.TextSecondary);
        }
        else
        {
            SetStatus($"Verbindung getrennt ({cause}).", UITheme.TextNegative);
        }

        ShowReconnectButton(true);
    }

    public override void OnRoomListUpdate(List<RoomInfo> roomList)
    {
        if (roomList == null) return;

        foreach (RoomInfo room in roomList)
        {
            if (room.RemovedFromList || !room.IsOpen || !room.IsVisible)
            {
                cachedRoomList.Remove(room.Name);
            }
            else
            {
                cachedRoomList[room.Name] = room;
            }
        }

        RefreshRoomListUI();
    }

    private static bool IsCurrentRoomGameStarted()
    {
        if (PhotonNetwork.CurrentRoom != null &&
            PhotonNetwork.CurrentRoom.CustomProperties != null &&
            PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue(LobbySettingsKeys.GameStarted, out object startedObj))
        {
            return startedObj is bool b && b;
        }
        return false;
    }

    public override void OnJoinedRoom()
    {
        isJoiningOrCreating = false;
        PendingLeaveRoomOnStart = false;
        SetStatus($"Raum '{PhotonNetwork.CurrentRoom.Name}' beigetreten!", UITheme.TextPositive);

        PhotonNetwork.LocalPlayer.SetCustomProperties(new Hashtable { { "Ready", false } });
        PhotonNetwork.AutomaticallySyncScene = true;
        bool gameStarted = IsCurrentRoomGameStarted();

        // With AutomaticallySyncScene = true, MasterClient sets the room scene via LoadLevel.
        // Non-MasterClients normally follow via PUN2's LoadLevelIfSynced(), plus a safe fallback
        // coroutine in case the room's "curScn" property hadn't arrived yet!
        if (PhotonNetwork.IsMasterClient)
        {
            PhotonNetwork.LoadLevel(gameStarted ? SceneNames.GameScene : SceneNames.LobbyScene);
        }
        else
        {
            SetStatus("Trete Lobby bei...", UITheme.TextGold);
            StartCoroutine(EnsureGuestEntersRoomScene(gameStarted));
        }
    }

    private System.Collections.IEnumerator EnsureGuestEntersRoomScene(bool gameStarted)
    {
        yield return new WaitForSecondsRealtime(0.7f);
        if (PhotonNetwork.InRoom && PhotonNetwork.IsMessageQueueRunning && SceneManager.GetActiveScene().name == SceneNames.StartMenuScene)
        {
            bool startedNow = IsCurrentRoomGameStarted() || gameStarted;
            PhotonNetwork.LoadLevel(startedNow ? SceneNames.GameScene : SceneNames.LobbyScene);
        }
    }

    public override void OnCreateRoomFailed(short returnCode, string message)
    {
        isJoiningOrCreating = false;
        SetStatus($"Raum konnte nicht erstellt werden: {message}", UITheme.TextNegative);
        SetConnectionActionsInteractable(true);
    }

    public override void OnJoinRoomFailed(short returnCode, string message)
    {
        isJoiningOrCreating = false;
        SetStatus($"Beitritt fehlgeschlagen: {message}", UITheme.TextNegative);
        SetConnectionActionsInteractable(true);
    }

    public override void OnJoinRandomFailed(short returnCode, string message)
    {
        Voyage.MenuError();
        isJoiningOrCreating = false;
        SetStatus("Kein offener Raum gefunden. Erstelle einfach einen neuen!", UITheme.TextWarning);
        SetConnectionActionsInteractable(true);
    }

    // ── Public Button Callbacks (Scene-Wired Compatible) ─────────────────────

    public void OnCreateRoomButtonClicked()
    {
        if (!CanMatchmake()) return;
        if (!PreparePlayerName()) return;

        string roomName = GetCurrentRoomName();
        if (string.IsNullOrEmpty(roomName))
        {
            roomName = "Insel_" + Random.Range(1000, 9999);
            if (runtimeRoomNameInput != null) runtimeRoomNameInput.text = roomName;
        }

        int maxPlayers = Mathf.Clamp(selectedMaxPlayers, 2, 8);
        RoomOptions opts = new RoomOptions
        {
            MaxPlayers = (byte)maxPlayers,
            IsVisible = !hidden,
            IsOpen = true,
            CleanupCacheOnLeave = true,
            CustomRoomProperties = new Hashtable
            {
                { LobbySettingsKeys.WorldSize, selectedWorldSize },
                { LobbySettingsKeys.MapSeed, Random.Range(1, 9999999) },
                { LobbySettingsKeys.GameSpeed, 1f },
                { LobbySettingsKeys.DayLength, 90f },
                { LobbySettingsKeys.StartVillagers, 10 },
                { LobbySettingsKeys.StartWorkers, 3 },
                { "Display", roomName }, { "Captain", PhotonNetwork.NickName },
                { "Gold", 500 }, { "Timber", 100 }, { "Abundance", "Normal" },
                { LobbySettingsKeys.DebugMode, false },
                { LobbySettingsKeys.GameStarted, false }
            },
            CustomRoomPropertiesForLobby = new[]
            {
                "Display", "Captain", LobbySettingsKeys.WorldSize,
                LobbySettingsKeys.GameStarted
            }
        };

        isJoiningOrCreating = true;
        SetConnectionActionsInteractable(false);
        SetStatus($"Erstelle Lobby '{roomName}'...", UITheme.TextGold);
        CheckDispatch(PhotonNetwork.CreateRoom(roomName, opts, TypedLobby.Default));
    }

    public void OnJoinRandomButtonClicked()
    {
        if (!CanMatchmake()) return;
        if (!PreparePlayerName()) return;

        isJoiningOrCreating = true;
        SetConnectionActionsInteractable(false);
        SetStatus("Suche zufällige Lobby...", UITheme.TextGold);
        CheckDispatch(PhotonNetwork.JoinRandomRoom(new Hashtable { { LobbySettingsKeys.GameStarted, false } }, 0));
    }

    private bool CanMatchmake()
    {
        if (isJoiningOrCreating || refreshingRooms) return false;
        if (PhotonNetwork.InLobby && PhotonNetwork.IsConnectedAndReady) return true;
        SetStatus(PhotonNetwork.IsConnected ? "Verbindung wird aufgebaut. Bitte kurz warten." :
            "Keine Verbindung. Öffne Settings und wähle Reconnect.", UITheme.TextWarning);
        return false;
    }

    private void CheckDispatch(bool accepted)
    {
        if (accepted) return;
        isJoiningOrCreating = false;
        SetConnectionActionsInteractable(true);
        SetStatus("Anfrage konnte nicht gesendet werden. Bitte erneut versuchen.", UITheme.TextNegative);
    }

    public void OnJoinByNameButtonClicked()
    {
        if (!CanMatchmake()) return;
        if (!PreparePlayerName()) return;

        string roomName = GetCurrentRoomName();
        if (string.IsNullOrEmpty(roomName))
        {
            SetStatus("Bitte gib einen Raumnamen ein.", UITheme.TextNegative);
            return;
        }

        isJoiningOrCreating = true;
        SetConnectionActionsInteractable(false);
        SetStatus($"Trete '{roomName}' bei...", UITheme.TextGold);
        CheckDispatch(PhotonNetwork.JoinRoom(roomName));
    }

    public void OnTestLobbyButtonClicked()
    {
        if (!CanMatchmake()) return;
        if (!PreparePlayerName()) return;

        string roomName = "Test_" + Random.Range(1000, 9999);
        RoomOptions opts = new RoomOptions
        {
            MaxPlayers = 4,
            IsVisible = false,
            IsOpen = true,
            CleanupCacheOnLeave = true,
            CustomRoomProperties = new Hashtable
            {
                { "TestMode", true },
                { LobbySettingsKeys.WorldSize, selectedWorldSize },
                { LobbySettingsKeys.MapSeed, Random.Range(1, 9999999) },
                { LobbySettingsKeys.GameSpeed, 1f },
                { LobbySettingsKeys.DayLength, 90f },
                { LobbySettingsKeys.StartVillagers, 10 },
                { LobbySettingsKeys.StartWorkers, 2 },
                { LobbySettingsKeys.DebugMode, true },
                { LobbySettingsKeys.GameStarted, false }
            },
            CustomRoomPropertiesForLobby = new[]
            {
                LobbySettingsKeys.WorldSize,
                LobbySettingsKeys.GameStarted
            }
        };

        isJoiningOrCreating = true;
        SetConnectionActionsInteractable(false);
        SetStatus("Starte Test-Lobby (mit Debug-Ressourcen & Dummy-Gegner)...", UITheme.TextGold);
        CheckDispatch(PhotonNetwork.CreateRoom(roomName, opts, TypedLobby.Default));
    }

    public void OnOfflineSoloClicked()
    {
        if (!PreparePlayerName()) return;
        if (PhotonNetwork.IsConnected)
        {
            pendingOfflineSolo = true;
            SetConnectionActionsInteractable(false);
            SetStatus("Wechsle in den Solo-Offline-Modus...", UITheme.TextGold);
            PhotonNetwork.Disconnect();
            return;
        }

        StartOfflineSoloRoomNow();
    }

    private void StartOfflineSoloRoomNow()
    {
        PhotonNetwork.OfflineMode = true;
        RoomOptions opts = new RoomOptions
        {
            MaxPlayers = 1,
            CustomRoomProperties = new Hashtable
            {
                { "TestMode", true },
                { LobbySettingsKeys.WorldSize, selectedWorldSize },
                { LobbySettingsKeys.MapSeed, Random.Range(1, 9999999) },
                { LobbySettingsKeys.GameSpeed, 1f },
                { LobbySettingsKeys.DayLength, 90f },
                { LobbySettingsKeys.StartVillagers, 10 },
                { LobbySettingsKeys.StartWorkers, 2 },
                { LobbySettingsKeys.DebugMode, false },
                { LobbySettingsKeys.GameStarted, true },
                { LobbySettingsKeys.InitialPlayerCount, 2 }
            }
        };
        PhotonNetwork.CreateRoom("Solo_Offline", opts);
    }

    internal void JoinRoomFromList(string roomName)
    {
        if (string.IsNullOrWhiteSpace(roomName))
        {
            SetStatus("Bitte den Namen der Lobby eingeben.", UITheme.TextWarning);
            return;
        }
        if (!cachedRoomList.ContainsKey(roomName))
        {
            foreach (var name in cachedRoomList.Keys)
            {
                if (!string.Equals(name, roomName, System.StringComparison.OrdinalIgnoreCase)) continue;
                roomName = name;
                break;
            }
        }
        if (!CanMatchmake()) return;
        if (!PreparePlayerName()) return;

        isJoiningOrCreating = true;
        SetConnectionActionsInteractable(false);
        SetStatus($"Trete '{roomName}' bei...", UITheme.TextGold);
        CheckDispatch(PhotonNetwork.JoinRoom(roomName));
    }

    internal void OnReconnectClicked()
    {
        ShowReconnectButton(false);
        InitializePhotonConnection();
    }

    // ── Procedural Polished UI Construction ──────────────────────────────────

    private void BuildPolishedMenu()
    {
        Canvas canvas = FindAnyObjectByType<Canvas>();
        if (canvas == null)
        {
            GameObject cgo = new GameObject("MenuCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas = cgo.GetComponent<Canvas>();
        }

        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        CanvasScaler scaler = UITheme.GetOrAdd<CanvasScaler>(canvas.gameObject);
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        // Hide legacy scene UI elements cleanly without breaking their serialized references
        HideLegacyChildren(canvas.transform);

        RectTransform root = UITheme.CreateRect("PolishedMainMenuRoot", canvas.transform);
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = Vector2.zero;
        root.offsetMax = Vector2.zero;

        // Aspect-ratio-preserving Cover Background (never stretches or distorts on any resolution!)
        UITheme.CreateCoverBackground(root, "Textures/background", new Color(0.52f, 0.56f, 0.64f, 1f));

        // Soft atmospheric overlay for strong UI contrast
        RectTransform vignette = UITheme.CreateRect("Vignette", root);
        vignette.anchorMin = Vector2.zero;
        vignette.anchorMax = Vector2.one;
        vignette.offsetMin = Vector2.zero;
        vignette.offsetMax = Vector2.zero;
        Image vigImg = vignette.gameObject.AddComponent<Image>();
        vigImg.color = new Color(0.03f, 0.05f, 0.09f, 0.58f);
        vigImg.raycastTarget = false;

        // Top Header Banner Card
        RectTransform header = UITheme.CreateRect("Header", root);
        header.anchorMin = new Vector2(0.045f, 0.855f);
        header.anchorMax = new Vector2(0.955f, 0.962f);
        header.offsetMin = Vector2.zero;
        header.offsetMax = Vector2.zero;

        // Gold vertical emblem accent next to title
        RectTransform crest = UITheme.CreateRect("TitleCrest", header);
        crest.anchorMin = new Vector2(0f, 0.14f);
        crest.anchorMax = new Vector2(0f, 0.88f);
        crest.pivot = new Vector2(0f, 0.5f);
        crest.anchoredPosition = Vector2.zero;
        crest.sizeDelta = new Vector2(6f, 0f);
        Image crestImg = crest.gameObject.AddComponent<Image>();
        crestImg.sprite = UITheme.RoundedSmallSprite;
        crestImg.color = UITheme.AccentGold;
        crestImg.raycastTarget = false;

        TextMeshProUGUI title = UITheme.CreateText(header, "Title", "INSELHERRSCHER", 50f, UITheme.TextGold, TextAlignmentOptions.Left, FontStyles.Bold);
        title.rectTransform.anchorMin = new Vector2(0f, 0.36f);
        title.rectTransform.anchorMax = new Vector2(0.58f, 1f);
        title.rectTransform.offsetMin = new Vector2(20f, 0f);
        title.rectTransform.offsetMax = Vector2.zero;

        TextMeshProUGUI subtitle = UITheme.CreateText(header, "Subtitle", "2D Aufbau-, Handels- & Echtzeitstrategie im Multiplayer", 17f, UITheme.TextSecondary, TextAlignmentOptions.Left);
        subtitle.rectTransform.anchorMin = new Vector2(0f, 0.02f);
        subtitle.rectTransform.anchorMax = new Vector2(0.58f, 0.38f);
        subtitle.rectTransform.offsetMin = new Vector2(20f, 0f);
        subtitle.rectTransform.offsetMax = Vector2.zero;

        // Decorative tapered gold filigree line below header
        RectTransform goldLine = UITheme.CreateRect("HeroGoldRule", root);
        goldLine.anchorMin = new Vector2(0.045f, 0.842f);
        goldLine.anchorMax = new Vector2(0.955f, 0.847f);
        goldLine.offsetMin = Vector2.zero;
        goldLine.offsetMax = Vector2.zero;
        Image glImg = goldLine.gameObject.AddComponent<Image>();
        glImg.sprite = UITheme.TaperedRuleSprite;
        glImg.color = UITheme.BorderGold;
        glImg.raycastTarget = false;

        // Status pill top-right
        RectTransform statusPill = UITheme.CreateRect("StatusPill", header);
        statusPill.anchorMin = new Vector2(0.60f, 0.22f);
        statusPill.anchorMax = new Vector2(1f, 0.80f);
        statusPill.offsetMin = Vector2.zero;
        statusPill.offsetMax = Vector2.zero;
        UITheme.ApplyPanelStyle(statusPill.gameObject, UITheme.PanelBg, UITheme.BorderGoldSoft, true);

        RectTransform dotRT = UITheme.CreateRect("StatusDot", statusPill);
        dotRT.anchorMin = new Vector2(0f, 0.5f);
        dotRT.anchorMax = new Vector2(0f, 0.5f);
        dotRT.pivot = new Vector2(0f, 0.5f);
        dotRT.anchoredPosition = new Vector2(16f, 0f);
        dotRT.sizeDelta = new Vector2(13f, 13f);
        statusDotImage = dotRT.gameObject.AddComponent<Image>();
        statusDotImage.sprite = UITheme.CircleSprite;
        statusDotImage.color = UITheme.TextWarning;

        runtimeStatusText = UITheme.CreateText(statusPill, "StatusLabel", "Verbinde...", 15f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft);
        runtimeStatusText.rectTransform.anchorMin = Vector2.zero;
        runtimeStatusText.rectTransform.anchorMax = Vector2.one;
        runtimeStatusText.rectTransform.offsetMin = new Vector2(38f, 4f);
        runtimeStatusText.rectTransform.offsetMax = new Vector2(-14f, -4f);

        // Two-column main content + crisp footer bar
        BuildLeftActionCard(root);
        BuildRightRoomBrowserCard(root);
        BuildFooterBar(root);
    }

    private void BuildFooterBar(RectTransform root)
    {
        RectTransform footer = UITheme.CreateRect("FooterBar", root);
        footer.anchorMin = new Vector2(0.045f, 0.022f);
        footer.anchorMax = new Vector2(0.955f, 0.068f);
        footer.offsetMin = Vector2.zero;
        footer.offsetMax = Vector2.zero;
        UITheme.ApplyPanelStyle(footer.gameObject, new Color(0.06f, 0.08f, 0.12f, 0.86f), UITheme.BorderSubtle, true);

        HorizontalLayoutGroup fhlg = footer.gameObject.AddComponent<HorizontalLayoutGroup>();
        fhlg.padding = new RectOffset(18, 10, 6, 6);
        fhlg.spacing = 12f;
        fhlg.childAlignment = TextAnchor.MiddleLeft;
        fhlg.childControlWidth = true;
        fhlg.childControlHeight = true;
        fhlg.childForceExpandWidth = false;

        TextMeshProUGUI tips = UITheme.CreateText(footer, "ControlsTip",
            "<color=#F2C25C>STEUERUNG:</color>  WASD / RMB ziehen: Kamera   |   Mausrad: Zoom   |   [Space]: Heimat   |   [Esc]: Menü",
            13f, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft);
        tips.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

        // Live Scroll-Speed Setting right in Main Menu footer!
        RectTransform scrollBox = UITheme.CreateRect("ScrollSettingBox", footer);
        scrollBox.gameObject.AddComponent<LayoutElement>().preferredWidth = 285f;
        HorizontalLayoutGroup shlg = scrollBox.gameObject.AddComponent<HorizontalLayoutGroup>();
        shlg.spacing = 8f;
        shlg.childAlignment = TextAnchor.MiddleLeft;
        shlg.childControlWidth = true;
        shlg.childControlHeight = true;

        TextMeshProUGUI sLbl = UITheme.CreateText(scrollBox, "SLbl", "Scroll-Tempo:", 12f, UITheme.TextGold, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
        sLbl.gameObject.AddComponent<LayoutElement>().preferredWidth = 92f;

        RectTransform sliderRT = UITheme.CreateRect("ScrollSlider", scrollBox);
        LayoutElement sle = sliderRT.gameObject.AddComponent<LayoutElement>();
        sle.flexibleWidth = 1f;
        sle.preferredHeight = 18f;
        Slider slider = sliderRT.gameObject.AddComponent<Slider>();
        slider.minValue = UITheme.MinScrollSensitivity;
        slider.maxValue = UITheme.MaxScrollSensitivity;
        slider.value = UITheme.ScrollSensitivity;

        RectTransform bg = UITheme.CreateRect("BG", sliderRT);
        bg.anchorMin = new Vector2(0f, 0.35f); bg.anchorMax = new Vector2(1f, 0.65f);
        bg.offsetMin = Vector2.zero; bg.offsetMax = Vector2.zero;
        UITheme.ApplyPanelStyle(bg.gameObject, UITheme.PanelBgDeep, UITheme.BorderSubtle, true);

        RectTransform fillArea = UITheme.CreateRect("FillArea", sliderRT);
        fillArea.anchorMin = new Vector2(0f, 0.35f); fillArea.anchorMax = new Vector2(1f, 0.65f);
        fillArea.offsetMin = Vector2.zero; fillArea.offsetMax = Vector2.zero;
        RectTransform fill = UITheme.CreateRect("Fill", fillArea);
        fill.anchorMin = Vector2.zero; fill.anchorMax = Vector2.one;
        fill.offsetMin = Vector2.zero; fill.offsetMax = Vector2.zero;
        Image fillImg = fill.gameObject.AddComponent<Image>();
        fillImg.sprite = UITheme.RoundedSmallSprite;
        fillImg.color = UITheme.AccentGold;

        RectTransform handleArea = UITheme.CreateRect("HandleArea", sliderRT);
        handleArea.anchorMin = Vector2.zero; handleArea.anchorMax = Vector2.one;
        handleArea.offsetMin = new Vector2(6f, 0f); handleArea.offsetMax = new Vector2(-6f, 0f);
        RectTransform handle = UITheme.CreateRect("Handle", handleArea);
        handle.sizeDelta = new Vector2(15f, 15f);
        Image handleImg = handle.gameObject.AddComponent<Image>();
        handleImg.sprite = UITheme.CircleSprite;
        handleImg.color = UITheme.TextPrimary;

        slider.fillRect = fill;
        slider.handleRect = handle;
        slider.targetGraphic = handleImg;

        TextMeshProUGUI sVal = UITheme.CreateText(scrollBox, "SVal", $"{UITheme.ScrollSensitivity:0.0}x", 12f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        sVal.gameObject.AddComponent<LayoutElement>().preferredWidth = 38f;

        slider.onValueChanged.AddListener(v =>
        {
            sVal.text = $"{v:0.0}x";
            UITheme.SetScrollSensitivity(v);
        });

        Button quitBtn = UITheme.CreateButton(footer, "QuitBtn", "BEENDEN", UITheme.ButtonDanger, UITheme.BorderSubtle, 13f, OnQuitClicked);
        quitBtn.gameObject.AddComponent<LayoutElement>().preferredWidth = 112f;
    }

    internal void OnQuitClicked()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private void BuildLeftActionCard(RectTransform root)
    {
        RectTransform card = UITheme.CreateRect("LeftActionCard", root);
        card.anchorMin = new Vector2(0.045f, 0.088f);
        card.anchorMax = new Vector2(0.455f, 0.824f);
        card.offsetMin = Vector2.zero;
        card.offsetMax = Vector2.zero;
        UITheme.ApplyPanelStyle(card.gameObject, UITheme.PanelBg, UITheme.BorderGold);

        VerticalLayoutGroup vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(26, 26, 22, 22);
        vlg.spacing = 12f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        // Section: Player Name
        CreateSectionLabel(card, "SPIELERPROFIL");
        runtimePlayerNameInput = UITheme.CreateInputField(card, "PlayerNameInput", "Dein Spielername...", 17f, 20);
        runtimePlayerNameInput.text = PhotonNetwork.NickName;
        runtimePlayerNameInput.gameObject.AddComponent<LayoutElement>().preferredHeight = 44f;

        UITheme.CreateDivider(card);

        // Section: Create / Join Room
        CreateSectionLabel(card, "LOBBY ERSTELLEN ODER BEITRETEN");
        runtimeRoomNameInput = UITheme.CreateInputField(card, "RoomNameInput", "Raumname (leer = zufällig)...", 16f, 24);
        runtimeRoomNameInput.gameObject.AddComponent<LayoutElement>().preferredHeight = 44f;

        // Max players selector pills (2 / 4 / 6 / 8)
        RectTransform maxRow = UITheme.CreateRect("MaxPlayersRow", card);
        maxRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 38f;
        HorizontalLayoutGroup maxHlg = maxRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        maxHlg.spacing = 8f;
        maxHlg.childControlWidth = true;
        maxHlg.childControlHeight = true;
        maxHlg.childForceExpandWidth = true;

        TextMeshProUGUI maxLbl = UITheme.CreateText(maxRow, "MaxLabel", "Max. Spieler:", 14f, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        maxLbl.gameObject.AddComponent<LayoutElement>().preferredWidth = 114f;

        int[] counts = { 2, 4, 6, 8 };
        maxPlayerButtons = new Button[counts.Length];
        for (int i = 0; i < counts.Length; i++)
        {
            int count = counts[i];
            Button b = UITheme.CreateButton(maxRow, $"Max_{count}", count.ToString(),
                count == selectedMaxPlayers ? UITheme.ButtonGold : UITheme.ButtonNeutral,
                UITheme.BorderGoldSoft, 15f, () => SelectMaxPlayers(count));
            maxPlayerButtons[i] = b;
        }

        // World Size selector pills (Kompakt / Standard / Gross)
        RectTransform sizeRow = UITheme.CreateRect("WorldSizeRow", card);
        sizeRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 38f;
        HorizontalLayoutGroup sizeHlg = sizeRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        sizeHlg.spacing = 8f;
        sizeHlg.childControlWidth = true;
        sizeHlg.childControlHeight = true;
        sizeHlg.childForceExpandWidth = true;

        TextMeshProUGUI sizeLbl = UITheme.CreateText(sizeRow, "SizeLabel", "Weltgröße:", 14f, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        sizeLbl.gameObject.AddComponent<LayoutElement>().preferredWidth = 114f;

        string[] sizes = { "Kompakt", "Standard", "Gross" };
        worldSizeButtons = new Button[sizes.Length];
        for (int i = 0; i < sizes.Length; i++)
        {
            string sz = sizes[i];
            Button b = UITheme.CreateButton(sizeRow, $"Size_{sz}", sz,
                sz == selectedWorldSize ? UITheme.ButtonGold : UITheme.ButtonNeutral,
                UITheme.BorderGoldSoft, 14f, () => SelectWorldSize(sz));
            worldSizeButtons[i] = b;
        }

        // Primary Create + Join By Name row
        RectTransform primaryRow = UITheme.CreateRect("PrimaryActions", card);
        primaryRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 50f;
        HorizontalLayoutGroup pHlg = primaryRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        pHlg.spacing = 12f;
        pHlg.childControlWidth = true;
        pHlg.childControlHeight = true;
        pHlg.childForceExpandWidth = true;

        runtimeCreateBtn = UITheme.CreateButton(primaryRow, "CreateBtn", "LOBBY ERSTELLEN", UITheme.ButtonPrimary, UITheme.BorderGold, 15f, OnCreateRoomButtonClicked);
        runtimeJoinByNameBtn = UITheme.CreateButton(primaryRow, "JoinByNameBtn", "PER NAME BEITRETEN", UITheme.AccentBlue, UITheme.BorderGoldSoft, 14f, OnJoinByNameButtonClicked);

        // Quick Join Random
        runtimeJoinRandomBtn = UITheme.CreateButton(card, "JoinRandomBtn", "ZUFÄLLIGER LOBBY BEITRETEN", UITheme.ButtonGold, UITheme.BorderGold, 15f, OnJoinRandomButtonClicked);
        runtimeJoinRandomBtn.gameObject.AddComponent<LayoutElement>().preferredHeight = 46f;

        UITheme.CreateDivider(card);

        // Test & Offline Solo Row
        CreateSectionLabel(card, "TESTEN & EINZELSPIELER");
        RectTransform testRow = UITheme.CreateRect("TestRow", card);
        testRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 46f;
        HorizontalLayoutGroup tHlg = testRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        tHlg.spacing = 12f;
        tHlg.childControlWidth = true;
        tHlg.childControlHeight = true;
        tHlg.childForceExpandWidth = true;

        runtimeTestLobbyBtn = UITheme.CreateButton(testRow, "TestLobbyBtn", "TEST-LOBBY (ONLINE)", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 14f, OnTestLobbyButtonClicked);
        runtimeOfflineBtn = UITheme.CreateButton(testRow, "SoloBtn", "SOLO / OFFLINE", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 14f, OnOfflineSoloClicked);

        // Reconnect button (hidden unless disconnected)
        runtimeReconnectBtn = UITheme.CreateButton(card, "ReconnectBtn", "NEU MIT SERVER VERBINDEN", UITheme.AccentAmber, UITheme.BorderGold, 15f, OnReconnectClicked);
        runtimeReconnectBtn.gameObject.AddComponent<LayoutElement>().preferredHeight = 44f;
        runtimeReconnectBtn.gameObject.SetActive(false);
    }

    private void BuildRightRoomBrowserCard(RectTransform root)
    {
        RectTransform card = UITheme.CreateRect("RoomBrowserCard", root);
        card.anchorMin = new Vector2(0.478f, 0.088f);
        card.anchorMax = new Vector2(0.955f, 0.824f);
        card.offsetMin = Vector2.zero;
        card.offsetMax = Vector2.zero;
        UITheme.ApplyPanelStyle(card.gameObject, UITheme.PanelBg, UITheme.BorderGold);

        // Header bar with live filter search input
        RectTransform headerBar = UITheme.CreateRect("BrowserHeader", card);
        headerBar.anchorMin = new Vector2(0f, 1f);
        headerBar.anchorMax = new Vector2(1f, 1f);
        headerBar.pivot = new Vector2(0.5f, 1f);
        headerBar.anchoredPosition = new Vector2(0f, -16f);
        headerBar.sizeDelta = new Vector2(-44f, 38f);

        HorizontalLayoutGroup hdrHlg = headerBar.gameObject.AddComponent<HorizontalLayoutGroup>();
        hdrHlg.spacing = 12f;
        hdrHlg.childAlignment = TextAnchor.MiddleLeft;
        hdrHlg.childControlWidth = true;
        hdrHlg.childControlHeight = true;
        hdrHlg.childForceExpandWidth = false;

        roomListHeaderText = UITheme.CreateText(headerBar, "RoomHeader", "OFFENE LOBBYS (0)", 19f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        roomListHeaderText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

        roomFilterInput = UITheme.CreateInputField(headerBar, "RoomFilter", "Lobby filtern...", 14f, 24);
        roomFilterInput.gameObject.AddComponent<LayoutElement>().preferredWidth = 220f;
        roomFilterInput.onValueChanged.AddListener(val =>
        {
            roomFilterQuery = (val ?? "").Trim();
            RefreshRoomListUI();
        });

        // Scroll Area
        RectTransform scrollRT = UITheme.CreateRect("RoomScroll", card);
        scrollRT.anchorMin = new Vector2(0f, 0f);
        scrollRT.anchorMax = new Vector2(1f, 1f);
        scrollRT.offsetMin = new Vector2(22f, 22f);
        scrollRT.offsetMax = new Vector2(-22f, -68f);
        UITheme.ApplyPanelStyle(scrollRT.gameObject, UITheme.PanelBgDeep, UITheme.BorderSubtle, true);
        scrollRT.gameObject.AddComponent<RectMask2D>();

        ScrollRect scroll = scrollRT.gameObject.AddComponent<ScrollRect>();
        UITheme.ConfigureScrollRect(scroll);

        roomListContent = UITheme.CreateRect("Content", scrollRT);
        roomListContent.anchorMin = new Vector2(0f, 1f);
        roomListContent.anchorMax = new Vector2(1f, 1f);
        roomListContent.pivot = new Vector2(0.5f, 1f);
        roomListContent.anchoredPosition = Vector2.zero;
        roomListContent.sizeDelta = Vector2.zero;

        VerticalLayoutGroup listVlg = roomListContent.gameObject.AddComponent<VerticalLayoutGroup>();
        listVlg.padding = new RectOffset(14, 14, 14, 14);
        listVlg.spacing = 10f;
        listVlg.childControlWidth = true;
        listVlg.childControlHeight = true;
        listVlg.childForceExpandWidth = true;
        listVlg.childForceExpandHeight = false;

        ContentSizeFitter csf = roomListContent.gameObject.AddComponent<ContentSizeFitter>();
        csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        scroll.viewport = scrollRT;
        scroll.content = roomListContent;

        roomListEmptyText = UITheme.CreateText(scrollRT, "EmptyHint",
            "Derzeit sind keine öffentlichen Lobbys offen.\nErstelle links eine neue Lobby oder starte im Solo-Modus!",
            16f, UITheme.TextMuted, TextAlignmentOptions.Center);
        roomListEmptyText.rectTransform.anchorMin = Vector2.zero;
        roomListEmptyText.rectTransform.anchorMax = Vector2.one;
        roomListEmptyText.rectTransform.offsetMin = new Vector2(30f, 30f);
        roomListEmptyText.rectTransform.offsetMax = new Vector2(-30f, -30f);
    }

    private void CreateSectionLabel(Transform parent, string text)
    {
        TextMeshProUGUI lbl = UITheme.CreateText(parent, text + "_Header", text, 13f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        lbl.gameObject.AddComponent<LayoutElement>().preferredHeight = 20f;
    }

    private void SelectMaxPlayers(int count)
    {
        selectedMaxPlayers = count;
        int[] counts = { 2, 4, 6, 8 };
        if (maxPlayerButtons == null) return;
        for (int i = 0; i < maxPlayerButtons.Length && i < counts.Length; i++)
        {
            UITheme.SetButtonBaseColor(maxPlayerButtons[i], counts[i] == selectedMaxPlayers ? UITheme.ButtonGold : UITheme.ButtonNeutral);
        }
    }

    private void SelectWorldSize(string size)
    {
        selectedWorldSize = size;
        string[] sizes = { "Kompakt", "Standard", "Gross" };
        if (worldSizeButtons == null) return;
        for (int i = 0; i < worldSizeButtons.Length && i < sizes.Length; i++)
        {
            UITheme.SetButtonBaseColor(worldSizeButtons[i], sizes[i] == selectedWorldSize ? UITheme.ButtonGold : UITheme.ButtonNeutral);
        }
    }

    private void RefreshRoomListUI()
    {
        Voyage.RefreshBrowser();
        if (roomListContent == null) return;

        for (int i = roomListContent.childCount - 1; i >= 0; i--)
        {
            Destroy(roomListContent.GetChild(i).gameObject);
        }

        int totalOpen = 0;
        int visibleCount = 0;
        foreach (RoomInfo room in cachedRoomList.Values)
        {
            if (room == null || room.RemovedFromList || !room.IsOpen || !room.IsVisible)
                continue;

            totalOpen++;
            if (!string.IsNullOrEmpty(roomFilterQuery) &&
                room.Name.IndexOf(roomFilterQuery, System.StringComparison.OrdinalIgnoreCase) < 0)
                continue;

            visibleCount++;
            CreateRoomRow(room);
        }

        if (roomListHeaderText != null)
            roomListHeaderText.text = $"OFFENE LOBBYS ({totalOpen})";

        if (roomListEmptyText != null)
        {
            roomListEmptyText.gameObject.SetActive(visibleCount == 0);
            roomListEmptyText.text = totalOpen > 0 && visibleCount == 0
                ? $"Keine Lobby passend zu \"{roomFilterQuery}\" gefunden."
                : "Derzeit sind keine öffentlichen Lobbys offen.\nErstelle links eine neue Lobby oder starte im Solo-Modus!";
        }
    }

    private void CreateRoomRow(RoomInfo room)
    {
        bool started = false;
        if (room.CustomProperties != null &&
            room.CustomProperties.TryGetValue(LobbySettingsKeys.GameStarted, out object startedObj))
        {
            started = startedObj is bool b && b;
        }

        string worldSize = "Standard";
        if (room.CustomProperties != null &&
            room.CustomProperties.TryGetValue(LobbySettingsKeys.WorldSize, out object wsObj) && wsObj != null)
        {
            worldSize = wsObj.ToString();
        }

        RectTransform row = UITheme.CreateRect("Room_" + room.Name, roomListContent);
        row.gameObject.AddComponent<LayoutElement>().preferredHeight = 68f;
        UITheme.ApplyPanelStyle(row.gameObject, UITheme.CardBg, started ? UITheme.AccentAmber : UITheme.BorderGoldSoft, true);

        HorizontalLayoutGroup hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        hlg.padding = new RectOffset(16, 14, 10, 10);
        hlg.spacing = 12f;
        hlg.childAlignment = TextAnchor.MiddleLeft;
        hlg.childControlWidth = true;
        hlg.childControlHeight = true;
        hlg.childForceExpandWidth = false;

        // Name & Info column
        RectTransform infoCol = UITheme.CreateRect("InfoCol", row);
        LayoutElement infoLe = infoCol.gameObject.AddComponent<LayoutElement>();
        infoLe.flexibleWidth = 1f;
        VerticalLayoutGroup infoVlg = infoCol.gameObject.AddComponent<VerticalLayoutGroup>();
        infoVlg.childControlWidth = true;
        infoVlg.childControlHeight = true;
        infoVlg.spacing = 2f;

        UITheme.CreateText(infoCol, "RoomName", room.Name, 18f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        string statusTag = started ? "<color=#F5B942>Läuft (Nachjoinen)</color>" : "<color=#6FE38B>In Lobby</color>";
        UITheme.CreateText(infoCol, "RoomMeta", $"Welt: {worldSize}   |   {statusTag}", 13f, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft);

        // Player count + real geometric CircleSprite slot pips (guaranteed crisp, zero missing font glyphs!)
        RectTransform countCol = UITheme.CreateRect("CountCol", row);
        countCol.gameObject.AddComponent<LayoutElement>().preferredWidth = 98f;
        VerticalLayoutGroup cvlg = countCol.gameObject.AddComponent<VerticalLayoutGroup>();
        cvlg.spacing = 4f;
        cvlg.childAlignment = TextAnchor.MiddleCenter;
        cvlg.childControlWidth = true;
        cvlg.childControlHeight = true;

        UITheme.CreateText(countCol, "Count", $"{room.PlayerCount} / {room.MaxPlayers}", 15f, UITheme.TextGold, TextAlignmentOptions.Center, FontStyles.Bold)
            .gameObject.AddComponent<LayoutElement>().preferredHeight = 20f;

        RectTransform pipRow = UITheme.CreateRect("Pips", countCol);
        pipRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 10f;
        HorizontalLayoutGroup phlg = pipRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        phlg.spacing = 4f;
        phlg.childAlignment = TextAnchor.MiddleCenter;
        phlg.childControlWidth = false;
        phlg.childControlHeight = false;

        int maxP = Mathf.Clamp(room.MaxPlayers, 1, 8);
        for (int p = 0; p < maxP; p++)
        {
            RectTransform dot = UITheme.CreateRect("Pip_" + p, pipRow);
            dot.sizeDelta = new Vector2(8f, 8f);
            Image dImg = dot.gameObject.AddComponent<Image>();
            dImg.sprite = UITheme.CircleSprite;
            dImg.color = p < room.PlayerCount ? UITheme.AccentGold : new Color(0.22f, 0.27f, 0.34f, 0.9f);
            dImg.raycastTarget = false;
        }

        // Join button
        string capturedName = room.Name;
        bool full = room.PlayerCount >= room.MaxPlayers;
        Button joinBtn = UITheme.CreateButton(row, "JoinBtn", full ? "VOLL" : "BEITRETEN",
            full ? UITheme.ButtonDisabled : UITheme.ButtonPrimary,
            UITheme.BorderGoldSoft, 14f, () => JoinRoomFromList(capturedName));
        joinBtn.interactable = !full;
        joinBtn.gameObject.AddComponent<LayoutElement>().preferredWidth = 120f;
    }

    private void SetConnectionActionsInteractable(bool interactable)
    {
        if (runtimeCreateBtn != null) runtimeCreateBtn.interactable = interactable;
        if (runtimeJoinRandomBtn != null) runtimeJoinRandomBtn.interactable = interactable;
        if (runtimeJoinByNameBtn != null) runtimeJoinByNameBtn.interactable = interactable;
        if (runtimeTestLobbyBtn != null) runtimeTestLobbyBtn.interactable = interactable;

        if (createRoomButton != null) createRoomButton.interactable = interactable;
        if (joinRandomButton != null) joinRandomButton.interactable = interactable;
        if (joinByNameButton != null) joinByNameButton.interactable = interactable;
        if (testLobbyButton != null) testLobbyButton.interactable = interactable;
    }

    private void ShowReconnectButton(bool show)
    {
        if (runtimeReconnectBtn != null) runtimeReconnectBtn.gameObject.SetActive(show);
    }

    private void SetStatus(string message, Color color)
    {
        if (color == UITheme.TextNegative) Voyage.MenuError();
        Voyage.Status(message);
        if (runtimeStatusText != null)
        {
            runtimeStatusText.text = message;
            runtimeStatusText.color = color;
        }
        if (statusDotImage != null)
        {
            statusDotImage.color = color;
        }
        if (statusText != null)
        {
            statusText.text = message;
        }
    }

    private void HideLegacyChildren(Transform canvasTransform)
    {
        for (int i = 0; i < canvasTransform.childCount; i++)
        {
            GameObject child = canvasTransform.GetChild(i).gameObject;
            if (child.name == "PolishedMainMenuRoot") continue;
            child.SetActive(false);
        }
    }
}
