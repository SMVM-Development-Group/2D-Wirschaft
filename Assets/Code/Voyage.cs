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

// One persistent panel keeps the painted scene in view while PUN swaps scenes.
public sealed partial class Voyage : MonoBehaviourPunCallbacks
{
    static Voyage current;
    readonly HashSet<int> readyCrew = new();
    MainMenu menu;
    LobbyManager lobby;
    PanelSettings panel;
    VisualElement root, main, section, fields, actions;
    Label heading, notice, progress, messages;
    Image title, painting;
    ScrollView browser;
    Button ready;
    string page;
    float rise;
    bool parallax = true, pendingHome;
    static Room Room => PhotonNetwork.CurrentRoom;
    static bool Host => PhotonNetwork.IsMasterClient;
    static bool IsReady(Player p) => p.IsMasterClient || p.CustomProperties["Ready"] is true;
    internal static bool AllReady() => PhotonNetwork.InRoom && PhotonNetwork.PlayerList.All(IsReady);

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
        owner.captain = PhotonNetwork.NickName;
        v.ResetVoyage();
        if (v.travel <= 0) v.Page("home");
        else v.pendingHome = true;
        if (!string.IsNullOrEmpty(MainMenu.LastNoticeMessage)) v.notice.text = MainMenu.LastNoticeMessage;
    }

    internal static void Show(LobbyManager owner)
    {
        var v = Open();
        v.pendingHome = false;
        v.lobby = owner;
        v.readyCrew.Clear();
        foreach (var player in PhotonNetwork.PlayerList)
            if (player.CustomProperties["Ready"] is true) v.readyCrew.Add(player.ActorNumber);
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
        progress = root.Q<Label>("progress");
        painting = root.Q<Image>("painting");
        painting.scaleMode = ScaleMode.StretchToFill;
        root.RegisterCallback<GeometryChangedEvent>(e => Resize(e.newRect.width));
        main.RegisterCallback<GeometryChangedEvent>(e => main.style.translate = new Translate(-e.newRect.width / 2, -e.newRect.height / 2));
        SetupStage();
        SetupSound();
    }

    void Resize(float width)
    {
        bool narrow = width <= 1080;
        float w = narrow ? width * .58f : Mathf.Min(504, width * .32f);
        main.style.left = width * (narrow ? .32f : .18f);
        main.style.width = w;
        title.style.height = w * title.image.height / title.image.width;
        fields.style.fontSize = Mathf.Min(19, w * .042f);
    }

    Button ActionButton(string text, Action run, string style = null, VisualElement parent = null)
    {
        var button = new Button(() => { Click(); run(); }) { text = text, enableRichText = style == "primary" };
        if (style != null) button.AddToClassList(style);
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

    TextField Entry(string label, string value, Action<string> change, bool enabled = true, bool delayed = false)
    {
        var input = new TextField { maxLength = 16, value = value, isDelayed = delayed };
        input.RegisterValueChangedCallback(e => change(e.newValue));
        Row(label, input, enabled);
        return input;
    }

    void Choice<T>(string label, T value, T[] values, Action<T> change, bool enabled = true)
    {
        string Format(T x) => x switch {
            true => "On", false => "Off", "Kompakt" => "Small", "Standard" => "Medium",
            "Gross" => "Large", _ => x.ToString()
        };
        var options = values.Select(Format).ToList();
        var pick = new DropdownField(options, Mathf.Max(0, Array.IndexOf(values, value)));
        pick.RegisterValueChangedCallback(e => {
            int i = options.IndexOf(e.newValue);
            if (i >= 0) { Click(true); change(values[i]); }
        });
        Row(label, pick, enabled);
    }

    void Setting<T>(string label, string key, params T[] values)
    {
        Choice(label, lobby.GetRoomSetting(key, values[0]), values, x => lobby.SetRoomSetting(key, x), Host);
    }

    static readonly int[] Sizes = { 2, 3, 4, 5, 6, 7, 8 };
    static readonly bool[] Switches = { false, true };

    void Page(string next, bool animate = true)
    {
        page = next;
        if (animate) rise = 0;
        fields.EnableInClassList("table-form", page == "room");
        fields.Clear();
        actions.Clear();
        notice.text = "";
        browser = null;
        ready = null;
        messages = null;
        title.style.display = page == "home" ? DisplayStyle.Flex : DisplayStyle.None;
        heading.style.display = page == "home" ? DisplayStyle.None : DisplayStyle.Flex;
        fields.style.display = page == "home" ? DisplayStyle.None : DisplayStyle.Flex;
        void Link(string text, string destination, string style = null) =>
            ActionButton(text, () => Page(destination), style);
        if (page == "create" || page == "find")
            Entry("Player name", menu.captain, x => menu.captain = x);
        switch (page)
        {
            case "home":
                Link("<size=70%>✦</size>   Play   <size=70%>✦</size>", "create", "primary");
                Link("Find Lobby", "find");
                Link("Settings", "prefs");
                Link("Credits", "credits");
                Link("Quit", "quit");
                return;
            case "create":
                heading.text = "New Voyage";
                Entry("Lobby name", menu.voyageName, x => menu.voyageName = x);
                Choice("Lobby size", menu.selectedMaxPlayers, Sizes, x => menu.selectedMaxPlayers = x);
                Choice("Private", menu.hidden, Switches, x => menu.hidden = x);
                ActionButton("<size=70%>✦</size>   Create Lobby   <size=70%>✦</size>", menu.OnCreateRoomButtonClicked, "primary");
                break;
            case "find":
                heading.text = "Public Lobbies";
                browser = new ScrollView();
                browser.AddToClassList("list");
                fields.Add(browser);
                RefreshBrowser();
                var roomId = Entry("Lobby name", "", _ => {});
                roomId.maxLength = 64;
                roomId.RegisterCallback<KeyDownEvent>(e => {
                    if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                        menu.JoinRoomFromList(roomId.value.Trim());
                });
                ActionButton("Join by name", () => menu.JoinRoomFromList(roomId.value.Trim()), "small");
                ActionButton("Join random", menu.OnJoinRandomButtonClicked, "small");
                ActionButton("Refresh lobbies", menu.RefreshPublicRooms, "small");
                break;
            case "prefs":
                heading.text = "Settings";
                ActionButton("Parallax · " + (parallax ? "On" : "Off"), () => { parallax = !parallax; Page("prefs", false); });
                ActionButton("Fullscreen", () => Screen.fullScreen = !Screen.fullScreen);
                ActionButton("Offline Solo", menu.OnOfflineSoloClicked, "small");
                ActionButton("Test Lobby", menu.OnTestLobbyButtonClicked, "small");
                ActionButton("Reconnect", menu.OnReconnectClicked, "small");
                break;
            case "credits":
                heading.text = "Credits";
                fields.Add(new Label("Isles of Wealth\n\nOriginal illustrations · OpenAI\nCinzel · Natanael Gama"));
                break;
            case "quit":
                heading.text = "Leave the Isles?";
                ActionButton("Quit", menu.OnQuitClicked);
                break;
            case "chat":
                heading.text = "Crew · " + Room.Name;
                heading.enableRichText = false;
                messages = new Label();
                messages.style.whiteSpace = WhiteSpace.Normal;
                messages.style.fontSize = 17;
                fields.Add(messages);
                var input = Entry("Message", "", _ => {});
                input.maxLength = 140;
                void Send()
                {
                    if (!string.IsNullOrWhiteSpace(input.value)) lobby.SendChat(input.value.Trim());
                    input.value = "";
                    input.Focus();
                }
                ActionButton("Send", Send);
                Link("Back", "room");
                return;
            case "room":
                heading.text = "Captain’s Table";
                Entry("Lobby name", lobby.GetRoomSetting("Display", Room.Name), x => {
                    if (!string.IsNullOrWhiteSpace(x)) lobby.SetRoomSetting("Display", x.Trim());
                }, Host, true);
                Choice("Maximum players", (int)Room.MaxPlayers, Sizes.Where(n => n >= Room.PlayerCount).ToArray(),
                    n => { if (Host && n >= Room.PlayerCount) Room.MaxPlayers = (byte)n; }, Host);
                Setting("Island size", Keys.WorldSize, "Kompakt", "Standard", "Gross");
                Setting("Starting builders", Keys.StartWorkers, 1, 2, 3, 4, 5, 6);
                Setting("Starting villagers", Keys.StartVillagers, 6, 10, 16);
                Setting("Starting gold", "Gold", 10, 250, 500, 1000);
                Setting("Starting resources", "Timber", 25, 50, 100, 200);
                Setting("Resource abundance", "Abundance", "Normal", "Low", "High");
                Entry("World seed", lobby.GetRoomSetting(Keys.MapSeed, 1).ToString(), x => {
                    if (int.TryParse(x, out int seed)) lobby.SetRoomSetting(Keys.MapSeed, seed);
                    else Page("room", false);
                }, Host, true);
                Setting("Game speed", Keys.GameSpeed, .5f, 1f, 1.5f, 2f);
                Setting("Day length", Keys.DayLength, 60f, 90f, 150f);
                Choice("Private lobby", !Room.IsVisible, Switches, x => { if (Host) Room.IsVisible = !x; }, Host);
                Setting("Debug mode", Keys.DebugMode, false, true);
                ready = ActionButton("", () => {
                    if (Host) lobby.OnStartGameClicked();
                    else PhotonNetwork.LocalPlayer.SetCustomProperties(new Props { { "Ready", !IsReady(PhotonNetwork.LocalPlayer) } });
                }, "primary");
                Link("Crew chat", "chat", "small");
                ActionButton("Leave Lobby", lobby.OnLeaveLobbyClicked);
                SyncReady();
                return;
        }
        Link("Back", "home");
        if ((page == "find" || page == "create") && !PhotonNetwork.InLobby)
            notice.text = PhotonNetwork.NetworkClientState.ToString();
    }

    internal static void Status(string text)
    {
        if (current && current.page != "home") current.notice.text = text;
    }

    internal static void RefreshBrowser()
    {
        if (!current || !current.menu || current.browser == null || current.page != "find") return;
        var list = current.browser;
        var scroll = list.scrollOffset;
        list.Clear();
        foreach (var r in current.menu.cachedRoomList.Values)
        {
            if ((r.MaxPlayers > 0 && r.PlayerCount >= r.MaxPlayers) || r.CustomProperties[Keys.GameStarted] is true) continue;
            var name = r.CustomProperties["Display"] ?? r.Name;
            var host = r.CustomProperties["Captain"] ?? "";
            current.ActionButton($"{name}\n{host}  ·  {r.PlayerCount} / {r.MaxPlayers}",
                () => current.menu.JoinRoomFromList(r.Name), null, list);
        }
        if (list.contentContainer.childCount == 0)
            list.Add(new Label(PhotonNetwork.InLobby ? $"No open lobbies · {PhotonNetwork.CloudRegion}" : "Connecting to lobby…"));
        else list.scrollOffset = scroll;
    }

    void SyncReady()
    {
        if (ready == null || !PhotonNetwork.InRoom) return;
        ready.text = "<size=70%>✦</size>   " + (Host ? "Start Game" : IsReady(PhotonNetwork.LocalPlayer) ? "Unready" : "Ready") + "   <size=70%>✦</size>";
        ready.SetEnabled(!Host || AllReady());
    }

    void RefreshTable()
    {
        if (!lobby || !PhotonNetwork.InRoom || Loading) return;
        SyncCast();
        if (page == "room" && travel >= 1) Page("room", false);
    }

    public override void OnPlayerPropertiesUpdate(Player p, Props changed)
    {
        if (!lobby || Loading) return;
        if (!p.IsMasterClient && changed["Ready"] is bool isReady)
        {
            bool transition = isReady ? readyCrew.Add(p.ActorNumber) : readyCrew.Remove(p.ActorNumber);
            if (transition) NotifyCrew(isReady ? Signal.Ready : Signal.Unready);
        }
        SyncReady();
        SyncCast();
    }
    public override void OnPlayerEnteredRoom(Player p)
    {
        if (lobby && !p.IsLocal) NotifyCrew(Signal.Join);
        RefreshTable();
    }

    public override void OnPlayerLeftRoom(Player p)
    {
        readyCrew.Remove(p.ActorNumber);
        if (lobby && !p.IsLocal) NotifyCrew(Signal.Leave);
        RefreshTable();
    }
    public override void OnMasterClientSwitched(Player p) => RefreshTable();
    public override void OnRoomPropertiesUpdate(Props changed) => RefreshTable();
}
