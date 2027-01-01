using System;
using System.Collections.Generic;
using System.Linq;
using Photon.Pun;
using Photon.Realtime;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Props = ExitGames.Client.Photon.Hashtable;
using Keys = LobbySettingsKeys;

// Persistent painted maritime Start Menu & Captain's Table Lobby built on UI Toolkit.
public sealed partial class Voyage : MonoBehaviourPunCallbacks
{
    static Voyage current;
    MainMenu menu;
    LobbyManager lobby;
    PanelSettings panel;
    VisualElement root, main, section, fields, actions;
    Label heading, notice, progress, messages;
    ScrollView browser, chatScroll;
    Image title, painting;
    Button startMatch, chatButton;
    string page;
    string lobbySearchQuery = "";
    string pendingNoticeText;
    float rise;
    bool parallax = true, pendingHome;
    int unreadChatCount;
    int lastRenderedChatCount = -1;

    // Live in-place room controls so Photon property updates NEVER wipe active edits or close dropdowns!
    TextField roomDisplayField, roomSeedField;
    DropdownField roomMaxPlayersDropdown, roomWorldSizeDropdown, roomWorkersDropdown, roomVillagersDropdown;
    DropdownField roomGoldDropdown, roomTimberDropdown, roomAbundanceDropdown, roomAIDropdown, roomSpeedDropdown, roomDayDropdown;
    DropdownField roomPrivateDropdown, roomDebugDropdown;
    bool suppressControlCallbacks;

    static Room Room => PhotonNetwork.CurrentRoom;
    static bool Host => PhotonNetwork.IsMasterClient;

    static Voyage Open()
    {
        foreach (var canvas in FindObjectsByType<Canvas>())
            if (canvas.gameObject.scene == SceneManager.GetActiveScene()) canvas.enabled = false;
        if (!current) current = new GameObject("Voyage").AddComponent<Voyage>();
        return current;
    }

    internal static void Show(MainMenu owner)
    {
        var v = Open();
        v.menu = owner;
        v.lobby = null;
        v.unreadChatCount = 0;
        owner.captain = PhotonNetwork.NickName;
        v.ResetVoyage();

        string carryNotice = !string.IsNullOrEmpty(MainMenu.LastNoticeMessage) ? MainMenu.LastNoticeMessage : null;
        if (v.travel <= 0)
        {
            v.Page("home");
            if (!string.IsNullOrEmpty(carryNotice)) v.SetNoticeText(carryNotice);
        }
        else
        {
            v.pendingHome = true;
            v.pendingNoticeText = carryNotice;
            if (!string.IsNullOrEmpty(carryNotice)) v.SetNoticeText(carryNotice);
        }
    }

    internal static void Show(LobbyManager owner)
    {
        var v = Open();
        v.pendingHome = false;
        v.pendingNoticeText = null;
        v.lobby = owner;
        v.unreadChatCount = 0;
        v.lastRenderedChatCount = -1;
        v.NotifyCrew(Signal.Join);
        v.menu = null;
        if (v.travel >= 1) v.Page("room");
        v.SyncCast();
    }

    static T Asset<T>(string id) where T : UnityEngine.Object => Resources.Load<T>("Voyage/" + id);

    void Awake()
    {
        DontDestroyOnLoad(gameObject);
        panel = ScriptableObject.CreateInstance<PanelSettings>();
        panel.themeStyleSheet = Asset<ThemeStyleSheet>("Sea");
        panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
        panel.referenceResolution = new Vector2Int(1600, 900);
        panel.match = 1;
        panel.sortingOrder = 32000;
        var document = gameObject.AddComponent<UIDocument>();
        document.panelSettings = panel;
        document.visualTreeAsset = Asset<VisualTreeAsset>("Voyage");
        root = document.rootVisualElement;
        main = root.Q("main");
        fields = root.Q("fields");
        actions = root.Q("actions");
        section = root.Q("section");
        title = root.Q<Image>("title");
        title.image = Asset<Texture2D>("Title");
        title.scaleMode = ScaleMode.StretchToFill;
        heading = root.Q<Label>("heading");
        notice = root.Q<Label>("notice");
        notice.enableRichText = false;
        SetNoticeText("");
        progress = root.Q<Label>("progress");
        painting = root.Q<Image>("painting");
        painting.scaleMode = ScaleMode.ScaleAndCrop;
        root.RegisterCallback<GeometryChangedEvent>(e => Resize(e.newRect.width));
        main.RegisterCallback<GeometryChangedEvent>(e => main.style.translate = new Translate(-e.newRect.width / 2, -e.newRect.height / 2));
        SetupStage();
        SetupSound();
    }

    void Resize(float width)
    {
        if (width <= 0f) return;
        bool narrow = width <= 1080f;
        float margin = 32f;
        float w = narrow ? width * .62f : Mathf.Min(532f, width * .34f);
        w = Mathf.Min(w, Mathf.Max(260f, width - margin * 2f));
        if (PointerInput.Mobile)
        {
            float inset = Screen.safeArea.xMin * width / Mathf.Max(Screen.width, 1);
            w = Mathf.Min(554, width * .84f);
            float minLeft = inset + w * .5f + 24f;
            main.style.left = Mathf.Clamp(Mathf.Min(width * .5f, minLeft + 8f), minLeft, Mathf.Max(minLeft, width - w * .5f - 24f));
        }
        else
        {
            float desired = width * (narrow ? .34f : .205f);
            float minLeft = w * .5f + margin;
            float maxLeft = Mathf.Max(minLeft, width - w * .5f - margin);
            main.style.left = Mathf.Clamp(desired, minLeft, maxLeft);
        }
        main.style.width = w;
        if (title != null && title.image != null && title.image.width > 0)
            title.style.height = w * title.image.height / title.image.width;
        fields.style.fontSize = Mathf.Min(18f, w * .038f);
    }

    void SetNoticeText(string text)
    {
        if (notice == null) return;
        string clean = text ?? "";
        notice.text = clean;
        notice.EnableInClassList("empty-notice", string.IsNullOrWhiteSpace(clean));
    }

    Button ActionButton(string text, Action run, string style = null, VisualElement parent = null)
    {
        var button = new Button(() => { Click(); run(); }) { text = text, enableRichText = true };
        if (!string.IsNullOrEmpty(style))
        {
            foreach (string cls in style.Split(' '))
                if (!string.IsNullOrEmpty(cls)) button.AddToClassList(cls);
        }
        (parent ?? actions).Add(button);
        return button;
    }

    VisualElement Row(string label, VisualElement control, bool enabled)
    {
        var row = new VisualElement();
        row.AddToClassList("row");
        row.Add(new Label(label));
        control.SetEnabled(enabled);
        row.Add(control);
        fields.Add(row);
        return row;
    }

    TextField Entry(string label, string value, Action<string> change, bool enabled = true, bool delayed = false, int maxLen = 18)
    {
        var input = new TextField { maxLength = maxLen, value = value ?? "", isDelayed = delayed };
        input.RegisterValueChangedCallback(e => { if (!suppressControlCallbacks) change(e.newValue); });
        Row(label, input, enabled);
        return input;
    }

    static string FormatOption<T>(T x) => x switch
    {
        true => "An",
        false => "Aus",
        "Kompakt" => "Kompakt",
        "Standard" => "Standard",
        "Gross" => "Groß",
        "Low" => "Wenig",
        "Normal" => "Normal",
        "High" => "Reichlich",
        float f when Mathf.Approximately(f, 0.5f) => "0.5x",
        float f when Mathf.Approximately(f, 1f) => "1.0x",
        float f when Mathf.Approximately(f, 1.5f) => "1.5x",
        float f when Mathf.Approximately(f, 2f) => "2.0x",
        float f when f >= 30f => $"{Mathf.RoundToInt(f)} Sek.",
        _ => x?.ToString() ?? ""
    };

    DropdownField Choice<T>(string label, T value, T[] values, Action<T> change, bool enabled = true)
    {
        var options = values.Select(FormatOption).ToList();
        var pick = new DropdownField(options, Mathf.Max(0, Array.IndexOf(values, value)));
        pick.RegisterValueChangedCallback(e =>
        {
            if (suppressControlCallbacks) return;
            int i = options.IndexOf(e.newValue);
            if (i >= 0 && i < values.Length) { Click(true); change(values[i]); }
        });
        Row(label, pick, enabled);
        return pick;
    }

    static readonly string[] AICountLabels = { "Aus", "1 KI", "2 KI", "3 KI" };

    DropdownField AICountChoice(string label, int value, Action<int> change, bool enabled = true)
    {
        int clamped = Mathf.Clamp(value, 0, AICountLabels.Length - 1);
        var options = new List<string>(AICountLabels);
        var pick = new DropdownField(options, clamped);
        pick.RegisterValueChangedCallback(e =>
        {
            if (suppressControlCallbacks) return;
            int i = options.IndexOf(e.newValue);
            if (i >= 0 && i < AICountValues.Length) { Click(true); change(AICountValues[i]); }
        });
        Row(label, pick, enabled);
        return pick;
    }

    DropdownField Setting<T>(string label, string key, params T[] values)
    {
        return Choice(label, lobby.GetRoomSetting(key, values[0]), values, x => lobby.SetRoomSetting(key, x), Host);
    }

    void AddSliderRow(string label, float initial, float min, float max, Func<float, string> fmt, Action<float> onChange)
    {
        var row = new VisualElement();
        row.AddToClassList("slider-row");
        row.Add(new Label(label));
        var slider = new Slider(min, max) { value = Mathf.Clamp(initial, min, max) };
        var valLabel = new Label(fmt(slider.value));
        valLabel.AddToClassList("slider-val");
        slider.RegisterValueChangedCallback(e =>
        {
            valLabel.text = fmt(e.newValue);
            onChange(e.newValue);
        });
        row.Add(slider);
        row.Add(valLabel);
        fields.Add(row);
    }

    static readonly int[] Sizes = { 2, 3, 4, 5, 6, 7, 8 };
    static readonly int[] AICountValues = { 0, 1, 2, 3 };
    static readonly bool[] Switches = { false, true };
    static readonly string[] WorldSizeValues = { "Kompakt", "Standard", "Gross" };
    static readonly int[] WorkerValues = { 1, 2, 3, 4, 5, 6 };
    static readonly int[] VillagerValues = { 6, 10, 16 };
    static readonly int[] GoldValues = { 10, 250, 500, 1000 };
    static readonly int[] TimberValues = { 25, 50, 100, 200 };
    static readonly string[] AbundanceValues = { "Low", "Normal", "High" };
    static readonly float[] SpeedValues = { .5f, 1f, 1.5f, 2f };
    static readonly float[] DayValues = { 60f, 90f, 150f };

    void AddCredit(string role, params string[] names)
    {
        var card = new VisualElement();
        card.AddToClassList("credit-card");

        var roleLabel = new Label(role);
        roleLabel.AddToClassList("credit-role");
        card.Add(roleLabel);

        foreach (string name in names)
        {
            var nameLabel = new Label(name);
            nameLabel.AddToClassList("credit-name");
            card.Add(nameLabel);
        }

        fields.Add(card);
    }

    void ClearRoomControlRefs()
    {
        roomDisplayField = roomSeedField = null;
        roomMaxPlayersDropdown = roomWorldSizeDropdown = roomWorkersDropdown = roomVillagersDropdown = null;
        roomGoldDropdown = roomTimberDropdown = roomAbundanceDropdown = roomAIDropdown = roomSpeedDropdown = roomDayDropdown = null;
        roomPrivateDropdown = roomDebugDropdown = null;
        chatButton = null;
    }

    void Page(string next, bool animate = true)
    {
        page = next;
        if (animate) rise = 0;
        ClearRoomControlRefs();
        bool isCard = page != "home";
        section.EnableInClassList("card-surface", isCard);
        section.EnableInClassList("home-menu", !isCard);
        fields.EnableInClassList("table-form", page == "room");
        fields.Clear();
        actions.Clear();
        if (!string.IsNullOrEmpty(pendingNoticeText) && page == "home")
        {
            SetNoticeText(pendingNoticeText);
            pendingNoticeText = null;
        }
        else if (page != "home")
        {
            SetNoticeText("");
        }

        browser = null;
        chatScroll = null;
        startMatch = null;
        messages = null;
        heading.enableRichText = true;
        title.style.display = page == "home" ? DisplayStyle.Flex : DisplayStyle.None;
        heading.style.display = page == "home" ? DisplayStyle.None : DisplayStyle.Flex;
        fields.style.display = page == "home" ? DisplayStyle.None : DisplayStyle.Flex;

        Button Link(string text, string destination, string style = null, VisualElement parent = null) =>
            ActionButton(text, () => Page(destination), style, parent);

        if ((page == "create" || page == "find") && menu != null)
            Entry("Kapitänsname", menu.captain, x => menu.captain = x);

        switch (page)
        {
            case "home":
                Link("Spielen", "create", "menu-item menu-primary");
                ActionButton("Einzelspieler", () => menu?.OnOfflineSoloClicked(), "menu-item");
                Link("Lobby suchen", "find", "menu-item");
                var divider = new VisualElement();
                divider.AddToClassList("menu-divider");
                actions.Add(divider);
                Link("Spielstände", "saves", "menu-item menu-subtle");
                Link("Einstellungen", "prefs", "menu-item menu-subtle");
                Link("Mitwirkende", "credits", "menu-item menu-subtle");
                if (!PointerInput.Mobile) Link("Beenden", "quit", "menu-item menu-subtle menu-quit");
                return;

            case "saves":
                heading.text = "Lokale Spielstände";
                fields.Add(new Label("Nur auf diesem Gerät gespeichert."));
                if (menu != null)
                {
                    var manual = ActionButton("Fortsetzen · " + LocalSave.Describe(false), () => menu.OnContinueLocalMatch(false), "primary");
                    manual.SetEnabled(LocalSave.HasSave(false));
                    var automatic = ActionButton("Autosave · " + LocalSave.Describe(true), () => menu.OnContinueLocalMatch(true), "small");
                    automatic.SetEnabled(LocalSave.HasSave(true));
                    var saveTools = new VisualElement();
                    saveTools.AddToClassList("action-row");
                    actions.Add(saveTools);
                    ActionButton("Exportieren", () => SetNoticeText(LocalSave.Export(!LocalSave.HasSave(false))), "small", saveTools)
                        .SetEnabled(LocalSave.HasSave(false) || LocalSave.HasSave(true));
                    ActionButton("Importieren", () =>
                    {
                        string message = LocalSave.BeginImport();
                        Page("saves", false);
                        SetNoticeText(message);
                    }, "small", saveTools);
                }
                break;
            case "create":
                heading.text = "Neue Seefahrt";
                if (menu != null)
                {
                    Entry("Lobby-Name", menu.voyageName, x => menu.voyageName = x, true, false, 24);
                    Choice("Spielerzahl", menu.selectedMaxPlayers, Sizes, x => menu.selectedMaxPlayers = x);
                    AICountChoice("KI-Gegner", menu.selectedAICount, x => menu.selectedAICount = x);
                    Choice("Kartengröße", menu.selectedWorldSize, WorldSizeValues, x => menu.selectedWorldSize = x);
                    Choice("Privat", menu.hidden, Switches, x => menu.hidden = x);
                    ActionButton("Lobby erstellen", menu.OnCreateRoomButtonClicked, "primary");
                    var altRow = new VisualElement();
                    altRow.AddToClassList("action-row");
                    actions.Add(altRow);
                    ActionButton("Solo-Spiel", menu.OnOfflineSoloClicked, "small secondary-gold", altRow);
                    ActionButton("Test-Arena (Bot)", menu.OnTestLobbyButtonClicked, "small", altRow);
                }
                break;

            case "find":
                heading.text = "Öffentliche Lobbys";
                if (menu != null)
                {
                    var search = Entry("Suchen / Filtern", lobbySearchQuery, x => { lobbySearchQuery = x ?? ""; RefreshBrowser(); }, true, false, 32);
                    browser = new ScrollView();
                    browser.AddToClassList("list");
                    fields.Add(browser);
                    RefreshBrowser();

                    var roomId = Entry("Code / Lobby-Name", "", _ => { }, true, false, 64);
                    roomId.RegisterCallback<KeyDownEvent>(e =>
                    {
                        if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                            menu.JoinRoomFromList(roomId.value.Trim());
                    });

                    var findRow = new VisualElement();
                    findRow.AddToClassList("action-row");
                    actions.Add(findRow);
                    ActionButton("Beitreten", () => menu.JoinRoomFromList(roomId.value.Trim()), "small secondary-gold", findRow);
                    ActionButton("Zufällig", menu.OnJoinRandomButtonClicked, "small", findRow);
                    ActionButton("Aktualisieren", menu.RefreshPublicRooms, "small", findRow);
                }
                break;

            case "prefs":
                heading.text = "Einstellungen";
                Link("Audio & Atmosphäre", "prefs_audio", "secondary-gold");
                Link("Grafik & Leistung", "prefs_graphics", "secondary-gold");
                Link("Steuerung & Bedienung", "prefs_controls", "secondary-gold");
                ActionButton("Neu verbinden", () => menu?.OnReconnectClicked(), "small");
                break;

            case "prefs_audio":
                heading.text = "Audio & Atmosphäre";
                AddSliderRow("Gesamtlautstärke", PlayerPrefs.GetFloat("Audio_Master", 0.85f), 0f, 1f,
                    v => $"{Mathf.RoundToInt(v * 100)}%",
                    v => { PlayerPrefs.SetFloat("Audio_Master", v); PlayerPrefs.Save(); RefreshAudioVolumes(); });
                AddSliderRow("Umgebung", PlayerPrefs.GetFloat("Audio_Ambient", 0.65f), 0f, 1f,
                    v => $"{Mathf.RoundToInt(v * 100)}%",
                    v => { PlayerPrefs.SetFloat("Audio_Ambient", v); PlayerPrefs.Save(); RefreshAudioVolumes(); });
                AddSliderRow("Effekte", PlayerPrefs.GetFloat("Audio_SFX", 0.90f), 0f, 1f,
                    v => $"{Mathf.RoundToInt(v * 100)}%",
                    v => { PlayerPrefs.SetFloat("Audio_SFX", v); PlayerPrefs.Save(); RefreshAudioVolumes(); });
                ActionButton("Audio zurücksetzen", () => {
                    PlayerPrefs.SetFloat("Audio_Master", .85f);
                    PlayerPrefs.SetFloat("Audio_Ambient", .65f);
                    PlayerPrefs.SetFloat("Audio_SFX", .90f);
                    PlayerPrefs.Save(); RefreshAudioVolumes(); Page("prefs_audio", false);
                }, "small");
                break;

            case "prefs_graphics":
                heading.text = "Grafik & Leistung";
                var qualityNames = new[] { "2D | Maximale Leistung", "3D | Niedrig", "3D | Normal", "3D | Hoch" };
                Choice("Darstellung", qualityNames[IslesView.CurrentMode], qualityNames,
                    selected => IslesView.SetMode(Array.IndexOf(qualityNames, selected)));
                var fpsNames = new[] { "Automatisch", "30 FPS", "60 FPS" };
                int fpsCurrent = PlayerPrefs.GetInt("Graphics.FPS", 0);
                Choice("Bildrate", fpsNames[fpsCurrent == 30 ? 1 : fpsCurrent == 60 ? 2 : 0], fpsNames, selected =>
                {
                    int fps = Array.IndexOf(fpsNames, selected) * 30;
                    PlayerPrefs.SetInt("Graphics.FPS", fps);
                    PlayerPrefs.Save(); Player_UI.ApplyFrameLimit();
                });
                ActionButton("Parallax: " + (parallax ? "An" : "Aus"), () => { parallax = !parallax; Page("prefs_graphics", false); }, "small");
                if (!PointerInput.Mobile)
                    ActionButton("Vollbild: " + (Screen.fullScreen ? "An" : "Aus"), () => { Screen.fullScreen = !Screen.fullScreen; Page("prefs_graphics", false); }, "small");
                break;

            case "prefs_controls":
                heading.text = "Steuerung & Bedienung";
                AddSliderRow("Scroll-Tempo", UITheme.ScrollSensitivity, UITheme.MinScrollSensitivity, UITheme.MaxScrollSensitivity,
                    v => $"{v:0.0}x", v => UITheme.SetScrollSensitivity(v));
                AddSliderRow("Kamera / Zoom", CameraController.CameraSpeed, .5f, 2f, v => $"{v:0.0}x",
                    v => { PlayerPrefs.SetFloat("Camera.Speed", v); PlayerPrefs.Save(); });
                Choice("Kamerawackeln", CameraController.ShakeEnabled, Switches, on =>
                    { PlayerPrefs.SetInt("Camera.Shake", on ? 1 : 0); PlayerPrefs.Save(); });
                if (PointerInput.Mobile)
                    Choice("3D-Drehgeste", CameraController.TouchOrbitEnabled, Switches, on =>
                        { PlayerPrefs.SetInt("Camera.TouchOrbit", on ? 1 : 0); PlayerPrefs.Save(); });
                else
                    Choice("Schulmodus", PlayerPrefs.GetInt("SchoolMode.Enabled", 0) == 1, Switches, on =>
                    {
                        PlayerPrefs.SetInt("SchoolMode.Enabled", on ? 1 : 0);
                        PlayerPrefs.Save(); SchoolModeUI.Instance?.SetEnabled(on);
                    });
                break;
            case "credits":
                heading.text = "Mitwirkende";
                var gameTitle = new Label("Isles of Wealth");
                gameTitle.AddToClassList("credits-title");
                fields.Add(gameTitle);
                var gameDescription = new Label("2D-Aufbaustrategie und Inselwirtschaft in Echtzeit");
                gameDescription.AddToClassList("credits-description");
                fields.Add(gameDescription);
                AddCredit("Gestaltung & Programmierung", "SMVM Development Team", "Isles Team");
                AddCredit("Schriftart Cinzel", "Natanael Gama");
                break;

            case "quit":
                heading.text = "Die Inseln verlassen?";
                var qLbl = new Label("Möchtest du Isles of Wealth wirklich beenden?");
                qLbl.style.whiteSpace = WhiteSpace.Normal;
                qLbl.style.fontSize = 17;
                qLbl.style.paddingBottom = 10;
                fields.Add(qLbl);
                ActionButton("Spiel beenden", () => menu?.OnQuitClicked(), "danger");
                break;

            case "chat":
                if (Room == null || lobby == null) { Page("home"); return; }
                unreadChatCount = 0;
                lastRenderedChatCount = -1;
                string dispChat = lobby.GetRoomSetting(Keys.DisplayName, Room.Name);
                heading.enableRichText = false;
                heading.text = "Crew-Chat · " + dispChat;

                chatScroll = new ScrollView();
                chatScroll.AddToClassList("chat-scroll");
                messages = new Label();
                messages.AddToClassList("chat-log");
                chatScroll.Add(messages);
                fields.Add(chatScroll);
                RefreshChatLog(force: true);

                var input = Entry("Nachricht", "", _ => { }, true, false, 140);
                void Send()
                {
                    if (!string.IsNullOrWhiteSpace(input.value)) lobby.SendChat(input.value.Trim());
                    input.value = "";
                    input.Focus();
                }
                input.RegisterCallback<KeyDownEvent>(e =>
                {
                    if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                    {
                        e.StopPropagation();
                        Send();
                    }
                });
                var chatActions = new VisualElement();
                chatActions.AddToClassList("action-row");
                actions.Add(chatActions);
                ActionButton("Senden", Send, "secondary-gold", chatActions);
                Link("Zurück", "room", "small", chatActions);
                return;

            case "room":
                if (Room == null || lobby == null) return;
                heading.text = "Kapitänskajüte";
                roomDisplayField = Entry("Lobby-Name", lobby.GetRoomSetting(Keys.DisplayName, Room.Name), x =>
                {
                    if (!string.IsNullOrWhiteSpace(x)) lobby.SetRoomSetting(Keys.DisplayName, x.Trim());
                }, Host, true, 24);
                roomMaxPlayersDropdown = Choice("Max. Spieler", (int)Room.MaxPlayers, Sizes.Where(n => n >= Room.PlayerCount).ToArray(),
                    n => { if (Host && n >= Room.PlayerCount) Room.MaxPlayers = (byte)n; }, Host);
                roomWorldSizeDropdown = Setting("Kartengröße", Keys.WorldSize, WorldSizeValues);
                roomWorkersDropdown = Setting("Start-Bauarbeiter", Keys.StartWorkers, WorkerValues);
                roomVillagersDropdown = Setting("Start-Bewohner", Keys.StartVillagers, VillagerValues);
                roomGoldDropdown = Setting("Startgold", Keys.StartGold, GoldValues);
                roomTimberDropdown = Setting("Startvorräte", Keys.StartTimber, TimberValues);
                roomAbundanceDropdown = Setting("Vorkommen", Keys.ResourceAbundance, AbundanceValues);
                roomAIDropdown = AICountChoice("KI-Gegner", lobby.GetRoomSetting(Keys.AICount, 0), x => lobby.SetRoomSetting(Keys.AICount, x), Host);

                // World Seed row with convenient Reroll button for Host
                var seedRow = new VisualElement();
                seedRow.AddToClassList("row");
                seedRow.Add(new Label("Welt-Seed"));
                var seedWrap = new VisualElement();
                seedWrap.AddToClassList("seed-wrap");
                roomSeedField = new TextField { maxLength = 9, value = lobby.GetRoomSetting(Keys.MapSeed, 1).ToString(), isDelayed = true };
                roomSeedField.SetEnabled(Host);
                roomSeedField.RegisterValueChangedCallback(e =>
                {
                    if (suppressControlCallbacks) return;
                    if (int.TryParse(e.newValue, out int seed) && seed > 0) lobby.SetRoomSetting(Keys.MapSeed, seed);
                    else SyncRoomControls();
                });
                seedWrap.Add(roomSeedField);
                if (Host)
                {
                    ActionButton("Neu", () => lobby.SetRoomSetting(Keys.MapSeed, UnityEngine.Random.Range(1, 9999999)), "seed-btn", seedWrap);
                }
                seedRow.Add(seedWrap);
                fields.Add(seedRow);

                roomSpeedDropdown = Setting("Spieltempo", Keys.GameSpeed, SpeedValues);
                roomDayDropdown = Setting("Tageslänge", Keys.DayLength, DayValues);
                roomPrivateDropdown = Choice("Private Lobby", !Room.IsVisible, Switches, x => { if (Host) Room.IsVisible = !x; }, Host);
                roomDebugDropdown = Setting("Debug-Modus", Keys.DebugMode, Switches);

                startMatch = ActionButton("Spiel starten", () => { if (Host) lobby.OnStartGameClicked(); }, "primary");

                var roomFoot = new VisualElement();
                roomFoot.AddToClassList("action-row");
                actions.Add(roomFoot);
                chatButton = Link(FormatChatButtonLabel(), "chat", "small", roomFoot);
                ActionButton("Lobby verlassen", lobby.OnLeaveLobbyClicked, "small danger", roomFoot);

                var roomTools = new VisualElement();
                roomTools.AddToClassList("action-row");
                actions.Add(roomTools);
                ActionButton("Code kopieren", () =>
                {
                    if (Room == null) return;
                    string code = Room.Name;
                    ParallelGameWindow.CopyRoomCode(code);
                    SetNoticeText($"Beitrittscode „{code}“");
                }, "small", roomTools);
                if (!PointerInput.Mobile && ParallelGameWindow.IsSupported)
                {
                    ActionButton("Neues Spielfenster", () =>
                    {
                        string error = ParallelGameWindow.Open();
                        if (error != null) SetNoticeText(error);
                    }, "small", roomTools);
                }
                SyncStartButton();
                return;
        }

        Link("Zurück", page.StartsWith("prefs_") ? "prefs" : "home", "small");
        if ((page == "find" || page == "create") && !PhotonNetwork.InLobby && string.IsNullOrEmpty(notice.text))
            SetNoticeText($"Netzwerkstatus: {PhotonNetwork.NetworkClientState}");
    }

    string FormatChatButtonLabel() => unreadChatCount > 0 ? $"Crew-Chat ({unreadChatCount})" : "Crew-Chat";

    void OnIncomingChatMessage()
    {
        if (page == "chat")
        {
            RefreshChatLog(force: true);
        }
        else
        {
            unreadChatCount++;
            if (chatButton != null) chatButton.text = FormatChatButtonLabel();
        }
    }

    void RefreshChatLog(bool force = false)
    {
        if (messages == null || lobby == null) return;
        int count = lobby.chatMessages.Count;
        if (!force && count == lastRenderedChatCount) return;
        lastRenderedChatCount = count;
        messages.text = count == 0
            ? "<color=#94A3B8><i>Noch keine Nachrichten. Schreib deiner Crew!</i></color>"
            : string.Join("\n", lobby.chatMessages);
        if (chatScroll != null)
        {
            chatScroll.schedule.Execute(() => chatScroll.scrollOffset = new Vector2(0, 99999f));
        }
    }

    internal static void Status(string text)
    {
        if (!current) return;
        if (current.pendingHome) current.pendingNoticeText = text;
        current.SetNoticeText(text);
    }

    internal static void RefreshBrowser()
    {
        if (!current || !current.menu || current.browser == null || current.page != "find") return;
        var list = current.browser;
        var scroll = list.scrollOffset;
        list.Clear();
        string q = (current.lobbySearchQuery ?? "").Trim();

        foreach (var r in current.menu.cachedRoomList.Values)
        {
            if (r.MaxPlayers > 0 && r.PlayerCount >= r.MaxPlayers) continue;
            string disp = r.CustomProperties != null && r.CustomProperties[Keys.DisplayName] is string dn && !string.IsNullOrWhiteSpace(dn) ? dn : r.Name;
            string host = r.CustomProperties != null && r.CustomProperties[Keys.CaptainName] is string cn ? cn : "";
            string worldSz = r.CustomProperties != null && r.CustomProperties[Keys.WorldSize] is string ws ? FormatOption(ws) : "Standard";
            int aiCnt = r.CustomProperties != null && r.CustomProperties[Keys.AICount] != null ? System.Convert.ToInt32(r.CustomProperties[Keys.AICount]) : 0;
            bool started = r.CustomProperties != null && r.CustomProperties[Keys.GameStarted] is bool st && st;

            if (!string.IsNullOrEmpty(q) &&
                disp.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                host.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                r.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0)
            {
                continue;
            }

            string aiTag = aiCnt > 0 ? $"  ·  +{aiCnt} KI" : "";
            string badge = started ? "  ·  <color=#86EFAC>Läuft (Nachjoin)</color>" : "";
            string sub = string.IsNullOrEmpty(host)
                ? $"{worldSz}  ·  {r.PlayerCount} / {r.MaxPlayers}{aiTag}{badge}"
                : $"Kapitän {host}  ·  {worldSz}  ·  {r.PlayerCount} / {r.MaxPlayers}{aiTag}{badge}";
            string targetRoom = r.Name;
            bool showCode = !string.Equals(targetRoom, disp, StringComparison.Ordinal);
            string codeLine = showCode ? $"\n<size=11><color=#CBB893>{targetRoom}</color></size>" : "";
            var entry = current.ActionButton($"<b>{disp}</b>\n<size=13><color=#CBB893>{sub}</color></size>{codeLine}",
                () => current.menu.JoinRoomFromList(targetRoom), null, list);
            if (showCode) entry.style.height = 65;
        }

        if (list.contentContainer.childCount == 0)
        {
            string emptyMsg = PhotonNetwork.InLobby
                ? (string.IsNullOrEmpty(q) ? $"Keine offenen Lobbys ({PhotonNetwork.CloudRegion})" : $"Keine Lobby passt zu „{q}“")
                : "Verbinde mit Photon-Lobby …";
            var emptyLbl = new Label(emptyMsg);
            emptyLbl.style.paddingTop = 28;
            emptyLbl.style.color = new Color(0.80f, 0.74f, 0.62f);
            list.Add(emptyLbl);
        }
        else
        {
            list.scrollOffset = scroll;
        }
    }

    void SyncStartButton()
    {
        if (startMatch == null || !PhotonNetwork.InRoom) return;
        startMatch.style.display = Host ? DisplayStyle.Flex : DisplayStyle.None;
    }

    // Updates Captain's Table fields IN-PLACE without closing open dropdowns or interrupting text input!
    void SyncRoomControls()
    {
        if (Room == null || lobby == null || page != "room") return;
        suppressControlCallbacks = true;
        try
        {
            bool isHost = Host;
            if (roomDisplayField != null)
            {
                roomDisplayField.SetEnabled(isHost);
                if (root.focusController?.focusedElement != roomDisplayField)
                    roomDisplayField.SetValueWithoutNotify(lobby.GetRoomSetting(Keys.DisplayName, Room.Name));
            }
            if (roomSeedField != null)
            {
                roomSeedField.SetEnabled(isHost);
                if (root.focusController?.focusedElement != roomSeedField)
                    roomSeedField.SetValueWithoutNotify(lobby.GetRoomSetting(Keys.MapSeed, 1).ToString());
            }
            void SyncDrop<T>(DropdownField d, T val)
            {
                if (d == null) return;
                d.SetEnabled(isHost);
                string formatted = FormatOption(val);
                if (d.choices != null && d.choices.Contains(formatted) && d.value != formatted)
                    d.SetValueWithoutNotify(formatted);
            }
            if (roomMaxPlayersDropdown != null)
            {
                roomMaxPlayersDropdown.SetEnabled(isHost);
                var allowed = Sizes.Where(n => n >= Room.PlayerCount).Select(FormatOption).ToList();
                roomMaxPlayersDropdown.choices = allowed;
                string cur = FormatOption((int)Room.MaxPlayers);
                if (allowed.Contains(cur)) roomMaxPlayersDropdown.SetValueWithoutNotify(cur);
            }
            SyncDrop(roomWorldSizeDropdown, lobby.GetRoomSetting(Keys.WorldSize, WorldSizeValues[0]));
            SyncDrop(roomWorkersDropdown, lobby.GetRoomSetting(Keys.StartWorkers, WorkerValues[0]));
            SyncDrop(roomVillagersDropdown, lobby.GetRoomSetting(Keys.StartVillagers, VillagerValues[0]));
            SyncDrop(roomGoldDropdown, lobby.GetRoomSetting(Keys.StartGold, GoldValues[0]));
            SyncDrop(roomTimberDropdown, lobby.GetRoomSetting(Keys.StartTimber, TimberValues[0]));
            SyncDrop(roomAbundanceDropdown, lobby.GetRoomSetting(Keys.ResourceAbundance, AbundanceValues[0]));
            if (roomAIDropdown != null)
            {
                roomAIDropdown.SetEnabled(isHost);
                int aiVal = Mathf.Clamp(lobby.GetRoomSetting(Keys.AICount, 0), 0, AICountLabels.Length - 1);
                string aiLabel = AICountLabels[aiVal];
                if (roomAIDropdown.value != aiLabel) roomAIDropdown.SetValueWithoutNotify(aiLabel);
            }
            SyncDrop(roomSpeedDropdown, lobby.GetRoomSetting(Keys.GameSpeed, SpeedValues[0]));
            SyncDrop(roomDayDropdown, lobby.GetRoomSetting(Keys.DayLength, DayValues[0]));
            SyncDrop(roomPrivateDropdown, !Room.IsVisible);
            SyncDrop(roomDebugDropdown, lobby.GetRoomSetting(Keys.DebugMode, false));
        }
        finally
        {
            suppressControlCallbacks = false;
        }
        SyncStartButton();
    }

    void RefreshTable(bool rebuildIfRoleChanged = false)
    {
        if (!lobby || !PhotonNetwork.InRoom || Loading) return;
        SyncCast();
        if (page == "room" && travel >= 1)
        {
            if (rebuildIfRoleChanged) Page("room", false);
            else SyncRoomControls();
        }
    }

    bool IsTypingInToolkitField()
    {
        var focused = root?.focusController?.focusedElement;
        return focused is TextField;
    }

    public override void OnPlayerPropertiesUpdate(Player p, Props changed)
    {
        if (!lobby || Loading || p == null) return;
        SyncStartButton();
        SyncCast();
    }

    public override void OnPlayerEnteredRoom(Player p)
    {
        if (lobby && p != null && !p.IsLocal) NotifyCrew(Signal.Join);
        RefreshTable();
    }

    public override void OnPlayerLeftRoom(Player p)
    {
        if (lobby && p != null && !p.IsLocal) NotifyCrew(Signal.Leave);
        RefreshTable();
    }

    public override void OnMasterClientSwitched(Player p) => RefreshTable(rebuildIfRoleChanged: true);
    public override void OnRoomPropertiesUpdate(Props changed) => RefreshTable();
}
