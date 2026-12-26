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

    private readonly Dictionary<string, RoomInfo> cachedRoomList = new Dictionary<string, RoomInfo>();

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
    private int selectedMaxPlayers = DefaultMaxPlayers;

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
        PhotonNetwork.AutomaticallySyncScene = true;
        PhotonNetwork.OfflineMode = false;

        LoadSavedPlayerName();
        BuildPolishedMenu();
        SetConnectionActionsInteractable(false);

        InitializePhotonConnection();
    }

    private void InitializePhotonConnection()
    {
        cachedRoomList.Clear();
        RefreshRoomListUI();

        ClientState state = PhotonNetwork.NetworkClientState;
        if (PhotonNetwork.InRoom)
        {
            SetStatus("Verlasse vorherigen Raum...", UITheme.TextWarning);
            PhotonNetwork.LeaveRoom();
            return;
        }

        if (PhotonNetwork.InLobby)
        {
            SetStatus("Verbunden mit Photon-Lobby. Bereit!", UITheme.TextPositive);
            SetConnectionActionsInteractable(true);
            return;
        }

        if (state == ClientState.ConnectedToMasterServer)
        {
            SetStatus("Trete Lobby bei...", UITheme.TextWarning);
            PhotonNetwork.JoinLobby();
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
        string name = runtimePlayerNameInput != null
            ? runtimePlayerNameInput.text
            : (playerNameInput != null ? playerNameInput.text : PhotonNetwork.NickName);
        return (name ?? string.Empty).Trim();
    }

    private string GetCurrentRoomName()
    {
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
            PhotonNetwork.JoinLobby();
        }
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
            PhotonNetwork.JoinLobby();
        }
    }

    public override void OnDisconnected(DisconnectCause cause)
    {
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
            if (room.RemovedFromList || !room.IsOpen || !room.IsVisible || room.PlayerCount <= 0)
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

    public override void OnJoinedRoom()
    {
        isJoiningOrCreating = false;
        SetStatus($"Raum '{PhotonNetwork.CurrentRoom.Name}' beigetreten!", UITheme.TextPositive);

        // With AutomaticallySyncScene = true, ONLY the MasterClient should trigger LoadLevel.
        // Non-MasterClients automatically follow MasterClient's current scene!
        if (PhotonNetwork.IsMasterClient)
        {
            bool gameStarted = false;
            if (PhotonNetwork.CurrentRoom.CustomProperties != null &&
                PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue(LobbySettingsKeys.GameStarted, out object startedObj))
            {
                gameStarted = startedObj is bool b && b;
            }

            PhotonNetwork.LoadLevel(gameStarted ? SceneNames.GameScene : SceneNames.LobbyScene);
        }
        else
        {
            SetStatus("Synchronisiere Szene mit Host...", UITheme.TextGold);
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
        isJoiningOrCreating = false;
        SetStatus("Kein offener Raum gefunden. Erstelle einfach einen neuen!", UITheme.TextWarning);
        SetConnectionActionsInteractable(true);
    }

    // ── Public Button Callbacks (Scene-Wired Compatible) ─────────────────────

    public void OnCreateRoomButtonClicked()
    {
        if (isJoiningOrCreating || !PhotonNetwork.IsConnectedAndReady) return;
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
            IsVisible = true,
            IsOpen = true,
            CleanupCacheOnLeave = true,
            CustomRoomProperties = new Hashtable
            {
                { LobbySettingsKeys.WorldSize, "Standard" },
                { LobbySettingsKeys.MapSeed, Random.Range(1, 9999999) },
                { LobbySettingsKeys.GameSpeed, 1f },
                { LobbySettingsKeys.DayLength, 90f },
                { LobbySettingsKeys.StartVillagers, 10 },
                { LobbySettingsKeys.StartWorkers, 2 },
                { LobbySettingsKeys.DebugMode, false },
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
        SetStatus($"Erstelle Lobby '{roomName}'...", UITheme.TextGold);
        PhotonNetwork.CreateRoom(roomName, opts, TypedLobby.Default);
    }

    public void OnJoinRandomButtonClicked()
    {
        if (isJoiningOrCreating || !PhotonNetwork.IsConnectedAndReady) return;
        if (!PreparePlayerName()) return;

        isJoiningOrCreating = true;
        SetConnectionActionsInteractable(false);
        SetStatus("Suche zufällige Lobby...", UITheme.TextGold);
        PhotonNetwork.JoinRandomRoom();
    }

    public void OnJoinByNameButtonClicked()
    {
        if (isJoiningOrCreating || !PhotonNetwork.IsConnectedAndReady) return;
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
        PhotonNetwork.JoinRoom(roomName);
    }

    public void OnTestLobbyButtonClicked()
    {
        if (isJoiningOrCreating || !PhotonNetwork.IsConnectedAndReady) return;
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
                { LobbySettingsKeys.WorldSize, "Standard" },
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
        PhotonNetwork.CreateRoom(roomName, opts, TypedLobby.Default);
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
                { LobbySettingsKeys.WorldSize, "Standard" },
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

    private void JoinRoomFromList(string roomName)
    {
        if (isJoiningOrCreating || !PhotonNetwork.IsConnectedAndReady) return;
        if (!PreparePlayerName()) return;

        isJoiningOrCreating = true;
        SetConnectionActionsInteractable(false);
        SetStatus($"Trete '{roomName}' bei...", UITheme.TextGold);
        PhotonNetwork.JoinRoom(roomName);
    }

    private void OnReconnectClicked()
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
        CanvasScaler scaler = canvas.GetComponent<CanvasScaler>() ?? canvas.gameObject.AddComponent<CanvasScaler>();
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

        // Background
        Image bg = root.gameObject.AddComponent<Image>();
        Sprite bgSprite = UITheme.LoadCachedSprite("Textures/background");
        if (bgSprite != null)
        {
            bg.sprite = bgSprite;
            bg.color = new Color(0.45f, 0.48f, 0.54f, 1f);
            bg.preserveAspect = false;
        }
        else
        {
            bg.color = new Color(0.05f, 0.08f, 0.12f, 1f);
        }

        // Soft dark vignette overlay
        RectTransform vignette = UITheme.CreateRect("Vignette", root);
        vignette.anchorMin = Vector2.zero;
        vignette.anchorMax = Vector2.one;
        vignette.offsetMin = Vector2.zero;
        vignette.offsetMax = Vector2.zero;
        Image vigImg = vignette.gameObject.AddComponent<Image>();
        vigImg.color = new Color(0.03f, 0.05f, 0.08f, 0.58f);
        vigImg.raycastTarget = false;

        // Header banner
        RectTransform header = UITheme.CreateRect("Header", root);
        header.anchorMin = new Vector2(0.05f, 0.85f);
        header.anchorMax = new Vector2(0.95f, 0.96f);
        header.offsetMin = Vector2.zero;
        header.offsetMax = Vector2.zero;

        TextMeshProUGUI title = UITheme.CreateText(header, "Title", "INSELHERRSCHER", 52f, UITheme.TextGold, TextAlignmentOptions.Left, FontStyles.Bold);
        title.rectTransform.anchorMin = new Vector2(0f, 0.35f);
        title.rectTransform.anchorMax = new Vector2(0.65f, 1f);
        title.rectTransform.offsetMin = Vector2.zero;
        title.rectTransform.offsetMax = Vector2.zero;

        TextMeshProUGUI subtitle = UITheme.CreateText(header, "Subtitle", "2D Aufbau-, Handels- & Echtzeitstrategie im Multiplayer", 18f, UITheme.TextSecondary, TextAlignmentOptions.Left);
        subtitle.rectTransform.anchorMin = new Vector2(0f, 0f);
        subtitle.rectTransform.anchorMax = new Vector2(0.65f, 0.38f);
        subtitle.rectTransform.offsetMin = Vector2.zero;
        subtitle.rectTransform.offsetMax = Vector2.zero;

        // Decorative tapered gold filigree line below header
        RectTransform goldLine = UITheme.CreateRect("HeroGoldRule", root);
        goldLine.anchorMin = new Vector2(0.05f, 0.838f);
        goldLine.anchorMax = new Vector2(0.95f, 0.843f);
        goldLine.offsetMin = Vector2.zero;
        goldLine.offsetMax = Vector2.zero;
        Image glImg = goldLine.gameObject.AddComponent<Image>();
        glImg.sprite = UITheme.TaperedRuleSprite;
        glImg.color = UITheme.BorderGold;
        glImg.raycastTarget = false;

        // Status pill top-right
        RectTransform statusPill = UITheme.CreateRect("StatusPill", header);
        statusPill.anchorMin = new Vector2(0.58f, 0.2f);
        statusPill.anchorMax = new Vector2(1f, 0.82f);
        statusPill.offsetMin = Vector2.zero;
        statusPill.offsetMax = Vector2.zero;
        UITheme.ApplyPanelStyle(statusPill.gameObject, UITheme.PanelBg, UITheme.BorderGoldSoft, true);

        RectTransform dotRT = UITheme.CreateRect("StatusDot", statusPill);
        dotRT.anchorMin = new Vector2(0f, 0.5f);
        dotRT.anchorMax = new Vector2(0f, 0.5f);
        dotRT.pivot = new Vector2(0f, 0.5f);
        dotRT.anchoredPosition = new Vector2(16f, 0f);
        dotRT.sizeDelta = new Vector2(14f, 14f);
        statusDotImage = dotRT.gameObject.AddComponent<Image>();
        statusDotImage.sprite = UITheme.CircleSprite;
        statusDotImage.color = UITheme.TextWarning;

        runtimeStatusText = UITheme.CreateText(statusPill, "StatusLabel", "Verbinde...", 16f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft);
        runtimeStatusText.rectTransform.anchorMin = Vector2.zero;
        runtimeStatusText.rectTransform.anchorMax = Vector2.one;
        runtimeStatusText.rectTransform.offsetMin = new Vector2(40f, 4f);
        runtimeStatusText.rectTransform.offsetMax = new Vector2(-14f, -4f);

        // Two-column main content
        BuildLeftActionCard(root);
        BuildRightRoomBrowserCard(root);
    }

    private void BuildLeftActionCard(RectTransform root)
    {
        RectTransform card = UITheme.CreateRect("LeftActionCard", root);
        card.anchorMin = new Vector2(0.05f, 0.08f);
        card.anchorMax = new Vector2(0.45f, 0.82f);
        card.offsetMin = Vector2.zero;
        card.offsetMax = Vector2.zero;
        UITheme.ApplyPanelStyle(card.gameObject, UITheme.PanelBg, UITheme.BorderGold);

        VerticalLayoutGroup vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(28, 28, 26, 26);
        vlg.spacing = 14f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        // Section: Player Name
        CreateSectionLabel(card, "SPIELERPROFIL");
        runtimePlayerNameInput = UITheme.CreateInputField(card, "PlayerNameInput", "Dein Spielername...", 18f, 20);
        runtimePlayerNameInput.text = PhotonNetwork.NickName;
        runtimePlayerNameInput.gameObject.AddComponent<LayoutElement>().preferredHeight = 46f;

        UITheme.CreateDivider(card);

        // Section: Create / Join Room
        CreateSectionLabel(card, "LOBBY ERSTELLEN ODER BEITRETEN");
        runtimeRoomNameInput = UITheme.CreateInputField(card, "RoomNameInput", "Raumname (leer = zufällig)...", 17f, 24);
        runtimeRoomNameInput.gameObject.AddComponent<LayoutElement>().preferredHeight = 46f;

        // Max players selector pills (2 / 4 / 6 / 8)
        RectTransform maxRow = UITheme.CreateRect("MaxPlayersRow", card);
        maxRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 42f;
        HorizontalLayoutGroup maxHlg = maxRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        maxHlg.spacing = 8f;
        maxHlg.childControlWidth = true;
        maxHlg.childControlHeight = true;
        maxHlg.childForceExpandWidth = true;

        TextMeshProUGUI maxLbl = UITheme.CreateText(maxRow, "MaxLabel", "Max. Spieler:", 15f, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        maxLbl.gameObject.AddComponent<LayoutElement>().preferredWidth = 120f;

        int[] counts = { 2, 4, 6, 8 };
        maxPlayerButtons = new Button[counts.Length];
        for (int i = 0; i < counts.Length; i++)
        {
            int count = counts[i];
            Button b = UITheme.CreateButton(maxRow, $"Max_{count}", count.ToString(),
                count == selectedMaxPlayers ? UITheme.ButtonGold : UITheme.ButtonNeutral,
                UITheme.BorderGoldSoft, 16f, () => SelectMaxPlayers(count));
            maxPlayerButtons[i] = b;
        }

        // Primary Create + Join By Name row
        RectTransform primaryRow = UITheme.CreateRect("PrimaryActions", card);
        primaryRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 54f;
        HorizontalLayoutGroup pHlg = primaryRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        pHlg.spacing = 12f;
        pHlg.childControlWidth = true;
        pHlg.childControlHeight = true;
        pHlg.childForceExpandWidth = true;

        runtimeCreateBtn = UITheme.CreateButton(primaryRow, "CreateBtn", "LOBBY ERSTELLEN", UITheme.ButtonPrimary, UITheme.BorderGold, 16f, OnCreateRoomButtonClicked);
        runtimeJoinByNameBtn = UITheme.CreateButton(primaryRow, "JoinByNameBtn", "PER NAME BEITRETEN", UITheme.AccentBlue, UITheme.BorderGoldSoft, 15f, OnJoinByNameButtonClicked);

        // Quick Join Random
        runtimeJoinRandomBtn = UITheme.CreateButton(card, "JoinRandomBtn", "ZUFÄLLIGER LOBBY BEITRETEN", UITheme.ButtonGold, UITheme.BorderGold, 16f, OnJoinRandomButtonClicked);
        runtimeJoinRandomBtn.gameObject.AddComponent<LayoutElement>().preferredHeight = 48f;

        UITheme.CreateDivider(card);

        // Test & Offline Solo Row
        CreateSectionLabel(card, "TESTEN & EINZELSPIELER");
        RectTransform testRow = UITheme.CreateRect("TestRow", card);
        testRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 48f;
        HorizontalLayoutGroup tHlg = testRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        tHlg.spacing = 12f;
        tHlg.childControlWidth = true;
        tHlg.childControlHeight = true;
        tHlg.childForceExpandWidth = true;

        runtimeTestLobbyBtn = UITheme.CreateButton(testRow, "TestLobbyBtn", "TEST-LOBBY (ONLINE)", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 14f, OnTestLobbyButtonClicked);
        runtimeOfflineBtn = UITheme.CreateButton(testRow, "SoloBtn", "SOLO / OFFLINE", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 14f, OnOfflineSoloClicked);

        // Reconnect button (hidden unless disconnected)
        runtimeReconnectBtn = UITheme.CreateButton(card, "ReconnectBtn", "NEU MIT SERVER VERBINDEN", UITheme.AccentAmber, UITheme.BorderGold, 15f, OnReconnectClicked);
        runtimeReconnectBtn.gameObject.AddComponent<LayoutElement>().preferredHeight = 46f;
        runtimeReconnectBtn.gameObject.SetActive(false);
    }

    private void BuildRightRoomBrowserCard(RectTransform root)
    {
        RectTransform card = UITheme.CreateRect("RoomBrowserCard", root);
        card.anchorMin = new Vector2(0.48f, 0.08f);
        card.anchorMax = new Vector2(0.95f, 0.82f);
        card.offsetMin = Vector2.zero;
        card.offsetMax = Vector2.zero;
        UITheme.ApplyPanelStyle(card.gameObject, UITheme.PanelBg, UITheme.BorderGold);

        // Header bar
        RectTransform headerBar = UITheme.CreateRect("BrowserHeader", card);
        headerBar.anchorMin = new Vector2(0f, 1f);
        headerBar.anchorMax = new Vector2(1f, 1f);
        headerBar.pivot = new Vector2(0.5f, 1f);
        headerBar.anchoredPosition = new Vector2(0f, -18f);
        headerBar.sizeDelta = new Vector2(-48f, 36f);

        roomListHeaderText = UITheme.CreateText(headerBar, "RoomHeader", "OFFENE LOBBYS (0)", 20f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        roomListHeaderText.rectTransform.anchorMin = Vector2.zero;
        roomListHeaderText.rectTransform.anchorMax = Vector2.one;
        roomListHeaderText.rectTransform.offsetMin = Vector2.zero;
        roomListHeaderText.rectTransform.offsetMax = Vector2.zero;

        // Scroll Area
        RectTransform scrollRT = UITheme.CreateRect("RoomScroll", card);
        scrollRT.anchorMin = new Vector2(0f, 0f);
        scrollRT.anchorMax = new Vector2(1f, 1f);
        scrollRT.offsetMin = new Vector2(24f, 24f);
        scrollRT.offsetMax = new Vector2(-24f, -68f);
        UITheme.ApplyPanelStyle(scrollRT.gameObject, UITheme.PanelBgDeep, UITheme.BorderSubtle, true);
        scrollRT.gameObject.AddComponent<RectMask2D>();

        ScrollRect scroll = scrollRT.gameObject.AddComponent<ScrollRect>();
        scroll.horizontal = false;
        scroll.vertical = true;
        scroll.scrollSensitivity = 32f;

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

    private void RefreshRoomListUI()
    {
        if (roomListContent == null) return;

        for (int i = roomListContent.childCount - 1; i >= 0; i--)
        {
            Destroy(roomListContent.GetChild(i).gameObject);
        }

        int visibleCount = 0;
        foreach (RoomInfo room in cachedRoomList.Values)
        {
            if (room == null || room.RemovedFromList || !room.IsOpen || !room.IsVisible || room.PlayerCount <= 0)
                continue;

            visibleCount++;
            CreateRoomRow(room);
        }

        if (roomListHeaderText != null)
            roomListHeaderText.text = $"OFFENE LOBBYS ({visibleCount})";

        if (roomListEmptyText != null)
            roomListEmptyText.gameObject.SetActive(visibleCount == 0);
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
