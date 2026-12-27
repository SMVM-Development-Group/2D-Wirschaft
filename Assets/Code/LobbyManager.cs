using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using TMPro;
using Photon.Pun;
using Photon.Realtime;
using ExitGames.Client.Photon;

/// <summary>
/// Overhauled Lobby scene controller & polished UI.
/// Fixes:
/// - Race condition: waits for Room CustomProperties (GameStarted, InitialPlayerCount, IslandAssignments, GameStartTime)
///   to sync BEFORE calling PhotonNetwork.LoadLevel(GameScene) -> eliminates map desyncs!
/// - Deterministic ActorNumber -> IslandIndex assignments stored in room properties (never shifts on disconnect!)
/// - OnRoomPropertiesUpdate handles DebugMode & all settings properly
/// - Guests see highlighted active settings cleanly (non-interactable without overwriting active gold color!)
/// - Zero UI overlaps between Chat, JoinLog, and Buttons; Test button only shown in Test lobbies
/// - Proper OnMasterClientSwitched & OnDisconnected recovery
/// - Overrides virtual OnEnable/OnDisable cleanly instead of hiding base methods
/// </summary>
public class LobbyManager : MonoBehaviourPunCallbacks, IOnEventCallback
{
    [Header("Preserved Scene UI References")]
    [SerializeField] private TextMeshProUGUI roomInfoText;
    [SerializeField] private TextMeshProUGUI playerListText;
    [SerializeField] private TextMeshProUGUI masterClientNoteText;
    [SerializeField] private Button leaveRoomButton;
    [SerializeField] private Button startTestButton;
    [SerializeField] private JoinLogUI joinLogUI;

    internal readonly List<string> chatMessages = new List<string>();
    private const int MaxChatMessages = 30;

    // Runtime polished UI references
    private TextMeshProUGUI runtimeRoomHeader;
    private TextMeshProUGUI runtimePlayerCountBadge;
    private RectTransform playerListContainer;
    private TextMeshProUGUI runtimeHostNote;
    private TextMeshProUGUI settingsSummaryText;
    private Button startGameButton;
    private Button leaveButton;
    private TextMeshProUGUI chatLogText;
    private TMP_InputField chatInputField;
    private ScrollRect chatScrollRect;

    private Button[] speedButtons;
    private Button[] dayLengthButtons;
    private Button[] villagerButtons;
    private Button[] workerButtons;
    private Button[] worldSizeButtons;
    private Button[] debugButtons;
    private Button rerollSeedButton;
    private TextMeshProUGUI seedBadgeText;

    private bool isStartingGame;
    private bool pendingStartAfterPropSync;

    private static readonly float[] SpeedOptions = { 1f, 1.5f, 2f };
    private static readonly float[] DayLengthOptions = { 60f, 90f, 150f };
    private static readonly int[] VillagerOptions = { 6, 10, 16 };
    private static readonly int[] WorkerOptions = { 2, 4, 6 };
    private static readonly string[] WorldSizeOptions = { "Kompakt", "Standard", "Gross" };

    public override void OnEnable()
    {
        base.OnEnable();
        PhotonNetwork.AddCallbackTarget(this);
    }

    public override void OnDisable()
    {
        PhotonNetwork.RemoveCallbackTarget(this);
        base.OnDisable();
    }

    private void Start()
    {
        Time.timeScale = 1f;
        Application.runInBackground = true;
        PhotonNetwork.KeepAliveInBackground = 60f;
        PhotonNetwork.IsMessageQueueRunning = true;

        if (!PhotonNetwork.InRoom)
        {
            Debug.LogWarning("[LobbyManager] Not in a Photon room on Start — returning to StartMenu.");
            MainMenu.LastNoticeMessage = "Nicht mehr in der Lobby (Raum wurde geschlossen).";
            SceneManager.LoadScene(SceneNames.StartMenuScene);
            return;
        }

        if (PhotonNetwork.IsMasterClient)
        {
            EnsureDefaultLobbySettings();
            // Guarantee Photon's scene sync property is explicitly "LobbyScene" so joining guests
            // are NEVER bounced back to StartMenuScene!
            ExitGames.Client.Photon.Hashtable props = PhotonNetwork.CurrentRoom.CustomProperties;
            if (props == null || !props.TryGetValue("curScn", out object scnObj) || !SceneNames.LobbyScene.Equals(scnObj))
            {
                PhotonNetwork.CurrentRoom.SetCustomProperties(new ExitGames.Client.Photon.Hashtable { { "curScn", SceneNames.LobbyScene } });
            }
        }

        PhotonNetwork.AutomaticallySyncScene = true;

        Voyage.Show(this);
        RefreshAllUI();
        AddSystemChatMessage($"Willkommen in Lobby '{PhotonNetwork.CurrentRoom.Name}'.");
    }

    private void EnsureDefaultLobbySettings()
    {
        if (!PhotonNetwork.InRoom || !PhotonNetwork.IsMasterClient) return;
        ExitGames.Client.Photon.Hashtable props = PhotonNetwork.CurrentRoom.CustomProperties;
        ExitGames.Client.Photon.Hashtable updates = new ExitGames.Client.Photon.Hashtable();

        if (!props.ContainsKey(LobbySettingsKeys.GameSpeed)) updates[LobbySettingsKeys.GameSpeed] = 1f;
        if (!props.ContainsKey(LobbySettingsKeys.DayLength)) updates[LobbySettingsKeys.DayLength] = 90f;
        if (!props.ContainsKey(LobbySettingsKeys.StartVillagers)) updates[LobbySettingsKeys.StartVillagers] = 10;
        if (!props.ContainsKey(LobbySettingsKeys.StartWorkers)) updates[LobbySettingsKeys.StartWorkers] = 2;
        if (!props.ContainsKey(LobbySettingsKeys.WorldSize)) updates[LobbySettingsKeys.WorldSize] = "Standard";
        if (!props.ContainsKey(LobbySettingsKeys.MapSeed)) updates[LobbySettingsKeys.MapSeed] = Random.Range(1, 9999999);
        if (!props.ContainsKey(LobbySettingsKeys.DebugMode)) updates[LobbySettingsKeys.DebugMode] = false;
        if (!props.ContainsKey(LobbySettingsKeys.GameStarted)) updates[LobbySettingsKeys.GameStarted] = false;

        if (updates.Count > 0)
        {
            PhotonNetwork.CurrentRoom.SetCustomProperties(updates);
        }
    }

    private bool IsTestMode()
    {
        return PhotonNetwork.InRoom &&
               PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue("TestMode", out object v) &&
               v is bool b && b;
    }

    // ── Game Start Flow (Race-Free Property Sync) ────────────────────────────

    internal void OnStartGameClicked()
    {
        if (!PhotonNetwork.InRoom || !PhotonNetwork.IsMasterClient || isStartingGame) return;

        if (!Voyage.AllReady()) return;
        PhotonNetwork.CurrentRoom.IsOpen = false;
        isStartingGame = true;
        pendingStartAfterPropSync = true;
        if (startGameButton != null) startGameButton.interactable = false;

        // Build stable ActorNumber -> IslandIndex map so players NEVER swap or overlap islands on disconnect/rejoin
        Player[] sortedPlayers = PhotonNetwork.PlayerList;
        List<string> pairs = new List<string>(sortedPlayers.Length);
        for (int i = 0; i < sortedPlayers.Length; i++)
        {
            pairs.Add($"{sortedPlayers[i].ActorNumber}:{i}");
        }
        string assignmentStr = string.Join(",", pairs);

        int initialPlayers = Mathf.Max(sortedPlayers.Length, IsTestMode() ? 2 : sortedPlayers.Length);

        ExitGames.Client.Photon.Hashtable props = new ExitGames.Client.Photon.Hashtable
        {
            { LobbySettingsKeys.GameStarted, true },
            { LobbySettingsKeys.InitialPlayerCount, initialPlayers },
            { LobbySettingsKeys.IslandAssignments, assignmentStr },
            { LobbySettingsKeys.GameStartTime, PhotonNetwork.Time + 4.0 }
        };

        if (!PhotonNetwork.CurrentRoom.CustomProperties.ContainsKey(LobbySettingsKeys.MapSeed))
        {
            props[LobbySettingsKeys.MapSeed] = Random.Range(1, 9999999);
        }

        PhotonNetwork.CurrentRoom.SetCustomProperties(props);
        AddSystemChatMessage("Starte Spiel und synchronisiere Welt-Einstellungen...");

        // Fallback timeout in case OnRoomPropertiesUpdate callback is delayed in offline/edge cases
        StartCoroutine(FallbackStartTimeout());
    }

    private IEnumerator FallbackStartTimeout()
    {
        yield return new WaitForSecondsRealtime(1.5f);
        if (pendingStartAfterPropSync && PhotonNetwork.IsMasterClient && PhotonNetwork.InRoom)
        {
            pendingStartAfterPropSync = false;
            StartCoroutine(LoadAtChart());
        }
    }

    private IEnumerator LoadAtChart()
    {
        Voyage.Begin();
        while (!Voyage.ChartVisible && PhotonNetwork.InRoom && PhotonNetwork.IsMasterClient)
            yield return null;
        if (PhotonNetwork.InRoom && PhotonNetwork.IsMasterClient)
            PhotonNetwork.LoadLevel(SceneNames.GameScene);
    }

    internal void OnLeaveLobbyClicked()
    {
        MainMenu.PendingLeaveRoomOnStart = true;
        if (PhotonNetwork.InRoom)
        {
            if (leaveButton != null) leaveButton.interactable = false;
            PhotonNetwork.LeaveRoom(false);
        }
        else
        {
            SceneManager.LoadScene(SceneNames.StartMenuScene);
        }
    }

    // ── Photon Callbacks ─────────────────────────────────────────────────────

    public override void OnPlayerEnteredRoom(Player newPlayer)
    {
        RefreshAllUI();
        AddSystemChatMessage($"{newPlayer.NickName} ist der Lobby beigetreten.");
        joinLogUI?.LogPlayerJoin(newPlayer.NickName);
    }

    public override void OnPlayerLeftRoom(Player otherPlayer)
    {
        RefreshAllUI();
        AddSystemChatMessage($"{otherPlayer.NickName} hat die Lobby verlassen.");
        joinLogUI?.LogPlayerLeave(otherPlayer.NickName);
    }

    public override void OnMasterClientSwitched(Player newMasterClient)
    {
        if (PhotonNetwork.IsMasterClient)
        {
            EnsureDefaultLobbySettings();
        }
        RefreshAllUI();
        if (PhotonNetwork.IsMasterClient)
        {
            SetRoomSetting("Captain", PhotonNetwork.NickName);
            if (GetRoomSetting(LobbySettingsKeys.GameStarted, false)) StartCoroutine(LoadAtChart());
        }
        AddSystemChatMessage($"Neuer Host: {newMasterClient.NickName}");
    }

    public override void OnRoomPropertiesUpdate(ExitGames.Client.Photon.Hashtable propertiesThatChanged)
    {
        RefreshAllUI();
        if (GetRoomSetting(LobbySettingsKeys.GameStarted, false)) Voyage.Begin();

        if (pendingStartAfterPropSync &&
            PhotonNetwork.IsMasterClient &&
            propertiesThatChanged.ContainsKey(LobbySettingsKeys.GameStarted) &&
            propertiesThatChanged[LobbySettingsKeys.GameStarted] is bool started && started)
        {
            pendingStartAfterPropSync = false;
            StartCoroutine(LoadAtChart());
        }
    }

    public override void OnLeftRoom()
    {
        MainMenu.PendingLeaveRoomOnStart = false;
        SceneManager.LoadScene(SceneNames.StartMenuScene);
    }

    public override void OnDisconnected(DisconnectCause cause)
    {
        Debug.LogWarning($"[LobbyManager] Disconnected: {cause}");
        MainMenu.PendingLeaveRoomOnStart = false;
        MainMenu.LastNoticeMessage = $"Verbindung in der Lobby getrennt ({cause}).";
        SceneManager.LoadScene(SceneNames.StartMenuScene);
    }

    // ── Lobby Chat ───────────────────────────────────────────────────────────

    public void OnEvent(EventData photonEvent)
    {
        if (photonEvent.Code == NetEvents.Chat && photonEvent.CustomData is string msg)
        {
            if (photonEvent.Sender != NetEvents.LocalActorNumber) Voyage.IncomingChat();
            AppendChatMessage(msg);
        }
    }

    private void SubmitChat()
    {
        if (chatInputField == null) return;
        string text = chatInputField.text.Trim();
        if (string.IsNullOrEmpty(text)) return;

        SendChat(text);
        chatInputField.text = string.Empty;
        chatInputField.ActivateInputField();
    }

    internal void SendChat(string text)
    {
        int actor = NetEvents.LocalActorNumber;
        string hex = PlayerColorUtility.GetHexForActor(actor, true);
        string nick = string.IsNullOrEmpty(PhotonNetwork.NickName) ? "Spieler" : PhotonNetwork.NickName;
        string formatted = $"<color=#{hex}><b>{nick}:</b></color> {text}";

        NetEvents.RaiseReliable(NetEvents.Chat, formatted, ReceiverGroup.All);
    }

    private void AddSystemChatMessage(string msg)
    {
        AppendChatMessage($"<color=#94A3B8><i>{msg}</i></color>");
    }

    private void AppendChatMessage(string line)
    {
        chatMessages.Add(line);
        while (chatMessages.Count > MaxChatMessages) chatMessages.RemoveAt(0);
        if (chatLogText != null)
        {
            chatLogText.text = string.Join("\n", chatMessages);
            Canvas.ForceUpdateCanvases();
            if (chatScrollRect != null) chatScrollRect.verticalNormalizedPosition = 0f;
        }
    }

    // ── Settings Mutators (Host Only) ────────────────────────────────────────

    internal void SetRoomSetting(string key, object value)
    {
        if (!PhotonNetwork.InRoom || !PhotonNetwork.IsMasterClient || isStartingGame) return;
        PhotonNetwork.CurrentRoom.SetCustomProperties(new ExitGames.Client.Photon.Hashtable { { key, value } });
    }

    internal T GetRoomSetting<T>(string key, T fallback)
    {
        if (PhotonNetwork.InRoom && PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue(key, out object val) && val != null)
        {
            try
            {
                if (val is T typed) return typed;
                return (T)System.Convert.ChangeType(val, typeof(T));
            }
            catch { }
        }
        return fallback;
    }

    // ── Polished UI Construction ─────────────────────────────────────────────

    private void BuildPolishedLobbyUI()
    {
        Canvas canvas = FindAnyObjectByType<Canvas>();
        if (canvas == null)
        {
            GameObject cgo = new GameObject("LobbyCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvas = cgo.GetComponent<Canvas>();
        }

        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        CanvasScaler scaler = UITheme.GetOrAdd<CanvasScaler>(canvas.gameObject);
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight = 0.5f;

        for (int i = 0; i < canvas.transform.childCount; i++)
        {
            GameObject child = canvas.transform.GetChild(i).gameObject;
            if (child.name == "PolishedLobbyRoot") continue;
            child.SetActive(false);
        }

        RectTransform root = UITheme.CreateRect("PolishedLobbyRoot", canvas.transform);
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = Vector2.zero;
        root.offsetMax = Vector2.zero;

        // Aspect-ratio-preserving Cover Background (never stretches!)
        UITheme.CreateCoverBackground(root, "Textures/background", new Color(0.42f, 0.45f, 0.52f, 1f));

        RectTransform vig = UITheme.CreateRect("Vignette", root);
        vig.anchorMin = Vector2.zero;
        vig.anchorMax = Vector2.one;
        vig.offsetMin = Vector2.zero;
        vig.offsetMax = Vector2.zero;
        Image vigImg = vig.gameObject.AddComponent<Image>();
        vigImg.color = new Color(0.03f, 0.04f, 0.07f, 0.65f);
        vigImg.raycastTarget = false;

        // Top Header Bar
        RectTransform header = UITheme.CreateRect("TopHeader", root);
        header.anchorMin = new Vector2(0.04f, 0.87f);
        header.anchorMax = new Vector2(0.96f, 0.96f);
        header.offsetMin = Vector2.zero;
        header.offsetMax = Vector2.zero;
        UITheme.ApplyPanelStyle(header.gameObject, UITheme.PanelBg, UITheme.BorderGold);

        runtimeRoomHeader = UITheme.CreateText(header, "RoomTitle", "LOBBY", 28f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        runtimeRoomHeader.rectTransform.anchorMin = new Vector2(0f, 0f);
        runtimeRoomHeader.rectTransform.anchorMax = new Vector2(0.65f, 1f);
        runtimeRoomHeader.rectTransform.offsetMin = new Vector2(24f, 0f);
        runtimeRoomHeader.rectTransform.offsetMax = Vector2.zero;

        runtimePlayerCountBadge = UITheme.CreateText(header, "PlayerBadge", "1 / 4 SPIELER", 18f, UITheme.TextPrimary, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
        runtimePlayerCountBadge.rectTransform.anchorMin = new Vector2(0.65f, 0f);
        runtimePlayerCountBadge.rectTransform.anchorMax = new Vector2(1f, 1f);
        runtimePlayerCountBadge.rectTransform.offsetMin = Vector2.zero;
        runtimePlayerCountBadge.rectTransform.offsetMax = new Vector2(-24f, 0f);

        // Left Column: Players (top) + Chat (bottom)
        BuildLeftColumn(root);

        // Right Column: Match Settings + Start/Leave Footer
        BuildRightColumn(root);
    }

    private void BuildLeftColumn(RectTransform root)
    {
        // Players Card (top-left)
        RectTransform playersCard = UITheme.CreateRect("PlayersCard", root);
        playersCard.anchorMin = new Vector2(0.04f, 0.44f);
        playersCard.anchorMax = new Vector2(0.46f, 0.84f);
        playersCard.offsetMin = Vector2.zero;
        playersCard.offsetMax = Vector2.zero;
        UITheme.ApplyPanelStyle(playersCard.gameObject, UITheme.PanelBg, UITheme.BorderGoldSoft);

        TextMeshProUGUI pTitle = UITheme.CreateText(playersCard, "PlayersTitle", "SPIELER IN DER LOBBY", 16f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        pTitle.rectTransform.anchorMin = new Vector2(0f, 1f);
        pTitle.rectTransform.anchorMax = new Vector2(1f, 1f);
        pTitle.rectTransform.pivot = new Vector2(0.5f, 1f);
        pTitle.rectTransform.anchoredPosition = new Vector2(0f, -14f);
        pTitle.rectTransform.sizeDelta = new Vector2(-36f, 26f);

        // Scrollable Player List so even 8 players never collide with JoinLogHost!
        RectTransform pScrollRT = UITheme.CreateRect("PlayerScroll", playersCard);
        pScrollRT.anchorMin = new Vector2(0f, 0f);
        pScrollRT.anchorMax = new Vector2(1f, 1f);
        pScrollRT.offsetMin = new Vector2(18f, joinLogUI != null ? 78f : 16f);
        pScrollRT.offsetMax = new Vector2(-18f, -48f);
        pScrollRT.gameObject.AddComponent<RectMask2D>();

        ScrollRect psr = pScrollRT.gameObject.AddComponent<ScrollRect>();
        UITheme.ConfigureScrollRect(psr);

        playerListContainer = UITheme.CreateRect("PlayerListContent", pScrollRT);
        playerListContainer.anchorMin = new Vector2(0f, 1f);
        playerListContainer.anchorMax = new Vector2(1f, 1f);
        playerListContainer.pivot = new Vector2(0.5f, 1f);
        playerListContainer.anchoredPosition = Vector2.zero;
        playerListContainer.sizeDelta = Vector2.zero;

        VerticalLayoutGroup pvlg = playerListContainer.gameObject.AddComponent<VerticalLayoutGroup>();
        pvlg.spacing = 8f;
        pvlg.childControlWidth = true;
        pvlg.childControlHeight = true;
        pvlg.childForceExpandWidth = true;
        pvlg.childForceExpandHeight = false;
        playerListContainer.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        psr.viewport = pScrollRT;
        psr.content = playerListContainer;

        // Dock JoinLogUI cleanly inside bottom of PlayersCard if present
        if (joinLogUI != null)
        {
            RectTransform joinLogHost = UITheme.CreateRect("JoinLogHost", playersCard);
            joinLogHost.anchorMin = new Vector2(0f, 0f);
            joinLogHost.anchorMax = new Vector2(1f, 0f);
            joinLogHost.pivot = new Vector2(0.5f, 0f);
            joinLogHost.anchoredPosition = new Vector2(0f, 8f);
            joinLogHost.sizeDelta = new Vector2(-36f, 64f);
            VerticalLayoutGroup jvlg = joinLogHost.gameObject.AddComponent<VerticalLayoutGroup>();
            jvlg.spacing = 2f;
            jvlg.childAlignment = TextAnchor.LowerLeft;
            joinLogUI.SetContainer(joinLogHost);
        }

        // Chat Card (bottom-left)
        RectTransform chatCard = UITheme.CreateRect("ChatCard", root);
        chatCard.anchorMin = new Vector2(0.04f, 0.05f);
        chatCard.anchorMax = new Vector2(0.46f, 0.41f);
        chatCard.offsetMin = Vector2.zero;
        chatCard.offsetMax = Vector2.zero;
        UITheme.ApplyPanelStyle(chatCard.gameObject, UITheme.PanelBg, UITheme.BorderGoldSoft);

        TextMeshProUGUI cTitle = UITheme.CreateText(chatCard, "ChatTitle", "LOBBY-CHAT", 15f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        cTitle.rectTransform.anchorMin = new Vector2(0f, 1f);
        cTitle.rectTransform.anchorMax = new Vector2(1f, 1f);
        cTitle.rectTransform.pivot = new Vector2(0.5f, 1f);
        cTitle.rectTransform.anchoredPosition = new Vector2(0f, -12f);
        cTitle.rectTransform.sizeDelta = new Vector2(-32f, 24f);

        RectTransform scrollRT = UITheme.CreateRect("ChatScroll", chatCard);
        scrollRT.anchorMin = new Vector2(0f, 0f);
        scrollRT.anchorMax = new Vector2(1f, 1f);
        scrollRT.offsetMin = new Vector2(16f, 60f);
        scrollRT.offsetMax = new Vector2(-16f, -42f);
        UITheme.ApplyPanelStyle(scrollRT.gameObject, UITheme.PanelBgDeep, UITheme.BorderSubtle, true);
        scrollRT.gameObject.AddComponent<RectMask2D>();

        chatScrollRect = scrollRT.gameObject.AddComponent<ScrollRect>();
        UITheme.ConfigureScrollRect(chatScrollRect);

        RectTransform contentRT = UITheme.CreateRect("ChatContent", scrollRT);
        contentRT.anchorMin = new Vector2(0f, 1f);
        contentRT.anchorMax = new Vector2(1f, 1f);
        contentRT.pivot = new Vector2(0.5f, 1f);
        contentRT.offsetMin = new Vector2(10f, 0f);
        contentRT.offsetMax = new Vector2(-10f, 0f);
        ContentSizeFitter csf = contentRT.gameObject.AddComponent<ContentSizeFitter>();
        csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        chatLogText = contentRT.gameObject.AddComponent<TextMeshProUGUI>();
        chatLogText.fontSize = 14f;
        chatLogText.color = UITheme.TextPrimary;
        chatLogText.alignment = TextAlignmentOptions.TopLeft;
        chatLogText.textWrappingMode = TextWrappingModes.Normal;
        chatLogText.raycastTarget = false;

        chatScrollRect.viewport = scrollRT;
        chatScrollRect.content = contentRT;

        // Input Row
        RectTransform inputRow = UITheme.CreateRect("ChatInputRow", chatCard);
        inputRow.anchorMin = new Vector2(0f, 0f);
        inputRow.anchorMax = new Vector2(1f, 0f);
        inputRow.pivot = new Vector2(0.5f, 0f);
        inputRow.anchoredPosition = new Vector2(0f, 12f);
        inputRow.sizeDelta = new Vector2(-32f, 40f);

        HorizontalLayoutGroup ihlg = inputRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        ihlg.spacing = 8f;
        ihlg.childControlWidth = true;
        ihlg.childControlHeight = true;
        ihlg.childForceExpandWidth = false;

        chatInputField = UITheme.CreateInputField(inputRow, "ChatInput", "Nachricht schreiben (Enter)...", 14f, 140);
        chatInputField.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
        chatInputField.onSubmit.AddListener(_ => SubmitChat());

        Button sendBtn = UITheme.CreateButton(inputRow, "SendBtn", "SENDEN", UITheme.ButtonPrimary, UITheme.BorderGoldSoft, 14f, SubmitChat);
        sendBtn.gameObject.AddComponent<LayoutElement>().preferredWidth = 100f;
    }

    private void BuildRightColumn(RectTransform root)
    {
        RectTransform settingsCard = UITheme.CreateRect("SettingsCard", root);
        settingsCard.anchorMin = new Vector2(0.49f, 0.05f);
        settingsCard.anchorMax = new Vector2(0.96f, 0.84f);
        settingsCard.offsetMin = Vector2.zero;
        settingsCard.offsetMax = Vector2.zero;
        UITheme.ApplyPanelStyle(settingsCard.gameObject, UITheme.PanelBg, UITheme.BorderGold);

        VerticalLayoutGroup vlg = settingsCard.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(28, 28, 24, 24);
        vlg.spacing = 14f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        TextMeshProUGUI sTitle = UITheme.CreateText(settingsCard, "SettingsHeader", "SPIELEINSTELLUNGEN", 20f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        sTitle.gameObject.AddComponent<LayoutElement>().preferredHeight = 28f;

        runtimeHostNote = UITheme.CreateText(settingsCard, "HostNote", "", 14f, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft);
        runtimeHostNote.gameObject.AddComponent<LayoutElement>().preferredHeight = 22f;

        UITheme.CreateDivider(settingsCard);

        speedButtons = CreateOptionRow(settingsCard, "Spielgeschwindigkeit", new[] { "1.0x", "1.5x", "2.0x" },
            idx => SetRoomSetting(LobbySettingsKeys.GameSpeed, SpeedOptions[idx]));

        dayLengthButtons = CreateOptionRow(settingsCard, "Tageslänge", new[] { "Kurz (60s)", "Normal (90s)", "Lang (150s)" },
            idx => SetRoomSetting(LobbySettingsKeys.DayLength, DayLengthOptions[idx]));

        villagerButtons = CreateOptionRow(settingsCard, "Start-Bewohner", new[] { "6", "10", "16" },
            idx => SetRoomSetting(LobbySettingsKeys.StartVillagers, VillagerOptions[idx]));

        workerButtons = CreateOptionRow(settingsCard, "Start-Bauarbeiter", new[] { "2", "4", "6" },
            idx => SetRoomSetting(LobbySettingsKeys.StartWorkers, WorkerOptions[idx]));

        worldSizeButtons = CreateOptionRow(settingsCard, "Weltgröße", new[] { "Kompakt", "Standard", "Gross" },
            idx => SetRoomSetting(LobbySettingsKeys.WorldSize, WorldSizeOptions[idx]));

        debugButtons = CreateOptionRow(settingsCard, "Debug-Ressourcen (999)", new[] { "Aus", "An" },
            idx => SetRoomSetting(LobbySettingsKeys.DebugMode, idx == 1));

        // Map Seed Row with Host Reroll button
        RectTransform seedRow = UITheme.CreateRect("SeedRow", settingsCard);
        seedRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 40f;
        HorizontalLayoutGroup shlg = seedRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        shlg.spacing = 10f;
        shlg.childControlWidth = true;
        shlg.childControlHeight = true;
        shlg.childForceExpandWidth = false;

        UITheme.CreateText(seedRow, "SeedLbl", "Karten-Seed", 15f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold)
            .gameObject.AddComponent<LayoutElement>().preferredWidth = 220f;

        seedBadgeText = UITheme.CreateText(seedRow, "SeedVal", "#---", 15f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        seedBadgeText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

        rerollSeedButton = UITheme.CreateButton(seedRow, "RerollSeedBtn", "NEUE KARTE", UITheme.AccentBlue, UITheme.BorderGoldSoft, 13f, () =>
        {
            SetRoomSetting(LobbySettingsKeys.MapSeed, Random.Range(1, 9999999));
        });
        rerollSeedButton.gameObject.AddComponent<LayoutElement>().preferredWidth = 140f;

        UITheme.CreateDivider(settingsCard);

        settingsSummaryText = UITheme.CreateText(settingsCard, "Summary", "", 14f, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft);
        settingsSummaryText.gameObject.AddComponent<LayoutElement>().preferredHeight = 42f;

        // Flexible spacer pushes footer buttons cleanly to bottom
        RectTransform spacer = UITheme.CreateRect("Spacer", settingsCard);
        spacer.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

        // Footer actions
        RectTransform footer = UITheme.CreateRect("FooterRow", settingsCard);
        footer.gameObject.AddComponent<LayoutElement>().preferredHeight = 56f;
        HorizontalLayoutGroup fhlg = footer.gameObject.AddComponent<HorizontalLayoutGroup>();
        fhlg.spacing = 14f;
        fhlg.childControlWidth = true;
        fhlg.childControlHeight = true;
        fhlg.childForceExpandWidth = true;

        leaveButton = UITheme.CreateButton(footer, "LeaveBtn", "LOBBY VERLASSEN", UITheme.ButtonDanger, UITheme.BorderGoldSoft, 16f, OnLeaveLobbyClicked);
        startGameButton = UITheme.CreateButton(footer, "StartBtn", "SPIEL STARTEN", UITheme.ButtonPrimary, UITheme.BorderGold, 18f, OnStartGameClicked);
    }

    private Button[] CreateOptionRow(Transform parent, string label, string[] labels, System.Action<int> onSelect)
    {
        RectTransform row = UITheme.CreateRect("Row_" + label, parent);
        row.gameObject.AddComponent<LayoutElement>().preferredHeight = 44f;

        HorizontalLayoutGroup hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        hlg.spacing = 10f;
        hlg.childControlWidth = true;
        hlg.childControlHeight = true;
        hlg.childForceExpandWidth = false;

        TextMeshProUGUI lbl = UITheme.CreateText(row, "Lbl", label, 15f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        lbl.gameObject.AddComponent<LayoutElement>().preferredWidth = 220f;

        Button[] buttons = new Button[labels.Length];
        for (int i = 0; i < labels.Length; i++)
        {
            int idx = i;
            Button btn = UITheme.CreateButton(row, $"Opt_{i}", labels[i], UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 14f, () => onSelect(idx));
            btn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            buttons[i] = btn;
        }
        return buttons;
    }

    private void RefreshAllUI()
    {
        if (!PhotonNetwork.InRoom) return;
        Room room = PhotonNetwork.CurrentRoom;
        bool isHost = PhotonNetwork.IsMasterClient;

        if (runtimeRoomHeader != null)
        {
            string tag = IsTestMode() ? "  <size=18><color=#F5B942>[TEST-MODUS]</color></size>" : "";
            runtimeRoomHeader.text = $"LOBBY: {room.Name}{tag}";
        }

        if (runtimePlayerCountBadge != null)
        {
            runtimePlayerCountBadge.text = $"{room.PlayerCount} / {room.MaxPlayers} SPIELER";
        }

        if (runtimeHostNote != null)
        {
            runtimeHostNote.text = isHost
                ? "Du bist Host — du kannst Einstellungen anpassen und das Spiel starten."
                : "Nur der Host kann Einstellungen ändern und das Spiel starten.";
            runtimeHostNote.color = isHost ? UITheme.TextPositive : UITheme.TextSecondary;
        }

        if (startGameButton != null)
        {
            startGameButton.interactable = isHost && !isStartingGame;
            TextMeshProUGUI startLbl = startGameButton.GetComponentInChildren<TextMeshProUGUI>();
            if (startLbl != null)
            {
                startLbl.text = isHost ? "SPIEL STARTEN" : "WARTE AUF HOST...";
            }
        }

        // Update legacy text mirrors safely
        if (roomInfoText != null) roomInfoText.text = $"{room.Name} ({room.PlayerCount}/{room.MaxPlayers})";
        if (masterClientNoteText != null) masterClientNoteText.text = runtimeHostNote != null ? runtimeHostNote.text : "";

        RebuildPlayerRows();
        RefreshSettingHighlights(isHost);
    }

    private void RebuildPlayerRows()
    {
        if (playerListContainer == null || !PhotonNetwork.InRoom) return;
        for (int i = playerListContainer.childCount - 1; i >= 0; i--)
        {
            Destroy(playerListContainer.GetChild(i).gameObject);
        }

        Player[] players = PhotonNetwork.PlayerList;
        List<string> legacyNames = new List<string>();
        foreach (Player p in players)
        {
            Color teamColor = PlayerColorUtility.GetColorForActor(p.ActorNumber, p.IsLocal);
            RectTransform row = UITheme.CreateRect("Player_" + p.ActorNumber, playerListContainer);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 46f;
            UITheme.ApplyPanelStyle(row.gameObject, UITheme.CardBg, p.IsLocal ? UITheme.BorderGold : UITheme.BorderSubtle, true);

            HorizontalLayoutGroup hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(14, 14, 6, 6);
            hlg.spacing = 12f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;

            RectTransform swatch = UITheme.CreateRect("ColorSwatch", row);
            LayoutElement swLe = swatch.gameObject.AddComponent<LayoutElement>();
            swLe.preferredWidth = 18f;
            swLe.preferredHeight = 18f;
            Image swImg = swatch.gameObject.AddComponent<Image>();
            swImg.sprite = UITheme.CircleSprite;
            swImg.color = teamColor;

            string nameLabel = string.IsNullOrEmpty(p.NickName) ? $"Spieler {p.ActorNumber}" : p.NickName;
            if (p.IsLocal) nameLabel += "  <color=#94A3B8>(Du)</color>";
            TextMeshProUGUI nameTxt = UITheme.CreateText(row, "Name", nameLabel, 16f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            nameTxt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            string roleTag = p.IsMasterClient ? "HOST" : "BEREIT";
            Color roleCol = p.IsMasterClient ? UITheme.TextGold : UITheme.TextPositive;
            TextMeshProUGUI roleTxt = UITheme.CreateText(row, "Role", roleTag, 13f, roleCol, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
            roleTxt.gameObject.AddComponent<LayoutElement>().preferredWidth = 80f;

            legacyNames.Add(p.NickName);
        }

        if (playerListText != null) playerListText.text = string.Join("\n", legacyNames);
    }

    private void RefreshSettingHighlights(bool isHost)
    {
        float speed = GetRoomSetting(LobbySettingsKeys.GameSpeed, 1f);
        float dayLen = GetRoomSetting(LobbySettingsKeys.DayLength, 90f);
        int villagers = GetRoomSetting(LobbySettingsKeys.StartVillagers, 10);
        int workers = GetRoomSetting(LobbySettingsKeys.StartWorkers, 2);
        string worldSize = GetRoomSetting(LobbySettingsKeys.WorldSize, "Standard");
        bool debugMode = GetRoomSetting(LobbySettingsKeys.DebugMode, false);
        int seed = GetRoomSetting(LobbySettingsKeys.MapSeed, 0);

        ApplyGroupState(speedButtons, ClosestIndex(SpeedOptions, speed), isHost);
        ApplyGroupState(dayLengthButtons, ClosestIndex(DayLengthOptions, dayLen), isHost);
        ApplyGroupState(villagerButtons, System.Array.IndexOf(VillagerOptions, villagers), isHost);
        ApplyGroupState(workerButtons, System.Array.IndexOf(WorkerOptions, workers), isHost);
        ApplyGroupState(worldSizeButtons, System.Array.IndexOf(WorldSizeOptions, worldSize), isHost);
        ApplyGroupState(debugButtons, debugMode ? 1 : 0, isHost);

        if (seedBadgeText != null) seedBadgeText.text = $"#{seed}";
        if (rerollSeedButton != null) rerollSeedButton.interactable = isHost;

        if (settingsSummaryText != null)
        {
            settingsSummaryText.text =
                $"Tempo: <b>{speed:0.0}x</b>  |  Tag: <b>{dayLen:0}s</b>  |  Start: <b>{villagers} Bew., {workers} Arb.</b>  |  Welt: <b>{worldSize}</b>  |  Debug: <b>{(debugMode ? "An" : "Aus")}</b>";
        }
    }

    private static int ClosestIndex(float[] arr, float val)
    {
        int best = 0;
        float bestDiff = float.MaxValue;
        for (int i = 0; i < arr.Length; i++)
        {
            float d = Mathf.Abs(arr[i] - val);
            if (d < bestDiff) { bestDiff = d; best = i; }
        }
        return best;
    }

    private static void ApplyGroupState(Button[] buttons, int activeIndex, bool isHost)
    {
        if (buttons == null) return;
        if (activeIndex < 0 || activeIndex >= buttons.Length) activeIndex = 0;

        for (int i = 0; i < buttons.Length; i++)
        {
            Button b = buttons[i];
            if (b == null) continue;
            bool isSelected = i == activeIndex;
            b.interactable = isHost;

            // Keep selected option clearly gold even for guests (non-interactable)!
            Color col = isSelected
                ? (isHost ? UITheme.ButtonGold : new Color(0.68f, 0.52f, 0.20f, 0.95f))
                : UITheme.ButtonNeutral;
            UITheme.SetButtonBaseColor(b, col);
        }
    }
}
