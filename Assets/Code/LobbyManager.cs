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
/// Clean, race-free Lobby scene controller driven by Voyage Captain's Table.
/// Preserves legacy serialized scene fields so LobbyScene.unity has zero missing references.
/// Fixes:
/// - Eliminates duplicate PhotonNetwork.AddCallbackTarget registration
/// - Sanitizes chat rich-text tags (prevents <size=999> injection)
/// - Guards OnMasterClientSwitched against double LoadLevel during launch
/// - Guards OnLeaveLobbyClicked when LeaveRoom returns false
/// - Unifies all default LobbySettingsKeys (Gold, Timber, Abundance, StartWorkers, Display, Captain)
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
    private const int MaxChatMessages = 40;

    private bool isStartingGame;
    private bool pendingStartAfterPropSync;
    private bool loadCoroutineStarted;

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
            ExitGames.Client.Photon.Hashtable props = PhotonNetwork.CurrentRoom.CustomProperties;
            if (props == null || !props.TryGetValue("curScn", out object scnObj) || !SceneNames.LobbyScene.Equals(scnObj))
            {
                PhotonNetwork.CurrentRoom.SetCustomProperties(new ExitGames.Client.Photon.Hashtable { { "curScn", SceneNames.LobbyScene } });
            }
        }

        PhotonNetwork.AutomaticallySyncScene = true;

        Voyage.Show(this);
        string dispName = GetRoomSetting(LobbySettingsKeys.DisplayName, PhotonNetwork.CurrentRoom.Name);
        AddSystemChatMessage($"Willkommen in „{SanitizeRichText(dispName)}“.");
    }

    private void EnsureDefaultLobbySettings()
    {
        if (!PhotonNetwork.InRoom || !PhotonNetwork.IsMasterClient) return;
        ExitGames.Client.Photon.Hashtable props = PhotonNetwork.CurrentRoom.CustomProperties;
        ExitGames.Client.Photon.Hashtable updates = new ExitGames.Client.Photon.Hashtable();

        if (!props.ContainsKey(LobbySettingsKeys.GameSpeed)) updates[LobbySettingsKeys.GameSpeed] = 1f;
        if (!props.ContainsKey(LobbySettingsKeys.DayLength)) updates[LobbySettingsKeys.DayLength] = 90f;
        if (!props.ContainsKey(LobbySettingsKeys.StartVillagers)) updates[LobbySettingsKeys.StartVillagers] = 10;
        if (!props.ContainsKey(LobbySettingsKeys.StartWorkers)) updates[LobbySettingsKeys.StartWorkers] = 3;
        if (!props.ContainsKey(LobbySettingsKeys.WorldSize)) updates[LobbySettingsKeys.WorldSize] = "Standard";
        if (!props.ContainsKey(LobbySettingsKeys.MapSeed)) updates[LobbySettingsKeys.MapSeed] = Random.Range(1, 9999999);
        if (!props.ContainsKey(LobbySettingsKeys.StartGold)) updates[LobbySettingsKeys.StartGold] = 500;
        if (!props.ContainsKey(LobbySettingsKeys.StartTimber)) updates[LobbySettingsKeys.StartTimber] = 100;
        if (!props.ContainsKey(LobbySettingsKeys.ResourceAbundance)) updates[LobbySettingsKeys.ResourceAbundance] = "Normal";
        if (!props.ContainsKey(LobbySettingsKeys.AICount)) updates[LobbySettingsKeys.AICount] = 0;
        if (!props.ContainsKey(LobbySettingsKeys.DisplayName)) updates[LobbySettingsKeys.DisplayName] = PhotonNetwork.CurrentRoom.Name;
        if (!props.ContainsKey(LobbySettingsKeys.CaptainName)) updates[LobbySettingsKeys.CaptainName] = PhotonNetwork.NickName;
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
               PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue(LobbySettingsKeys.TestMode, out object v) &&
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

        Player[] sortedPlayers = PhotonNetwork.PlayerList;
        int aiCount = Mathf.Clamp(GetRoomSetting(LobbySettingsKeys.AICount, 0), 0, 3);
        List<string> pairs = new List<string>(sortedPlayers.Length + aiCount);
        for (int i = 0; i < sortedPlayers.Length; i++)
        {
            pairs.Add($"{sortedPlayers[i].ActorNumber}:{i}");
        }
        // Assign deterministic starting islands to configured AI Warlords (Actors 99, 98, 97)
        for (int a = 0; a < aiCount; a++)
        {
            int aiActor = IslandWarlordAI.GetActorForSlot(a);
            pairs.Add($"{aiActor}:{sortedPlayers.Length + a}");
        }
        string assignmentStr = string.Join(",", pairs);

        int initialPlayers = Mathf.Max(sortedPlayers.Length + aiCount, IsTestMode() ? 2 : sortedPlayers.Length + aiCount);

        ExitGames.Client.Photon.Hashtable props = new ExitGames.Client.Photon.Hashtable
        {
            { LobbySettingsKeys.GameStarted, true },
            { LobbySettingsKeys.InitialPlayerCount, initialPlayers },
            { LobbySettingsKeys.IslandAssignments, assignmentStr },
            { LobbySettingsKeys.GameStartTime, PhotonNetwork.Time + 8.0 }
        };

        if (!PhotonNetwork.CurrentRoom.CustomProperties.ContainsKey(LobbySettingsKeys.MapSeed))
        {
            props[LobbySettingsKeys.MapSeed] = Random.Range(1, 9999999);
        }

        PhotonNetwork.CurrentRoom.SetCustomProperties(props);
        AddSystemChatMessage("Starte Seefahrt und synchronisiere Welt-Einstellungen …");

        StartCoroutine(FallbackStartTimeout());
    }

    private IEnumerator FallbackStartTimeout()
    {
        yield return new WaitForSecondsRealtime(1.5f);
        if (pendingStartAfterPropSync && PhotonNetwork.IsMasterClient && PhotonNetwork.InRoom)
        {
            pendingStartAfterPropSync = false;
            TriggerLoadAtChartOnce();
        }
    }

    private void TriggerLoadAtChartOnce()
    {
        if (loadCoroutineStarted) return;
        loadCoroutineStarted = true;
        isStartingGame = true;
        StartCoroutine(LoadAtChart());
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
            if (!PhotonNetwork.LeaveRoom(false))
            {
                MainMenu.PendingLeaveRoomOnStart = false;
                SceneManager.LoadScene(SceneNames.StartMenuScene);
            }
        }
        else
        {
            SceneManager.LoadScene(SceneNames.StartMenuScene);
        }
    }

    // ── Photon Callbacks ─────────────────────────────────────────────────────

    public override void OnPlayerEnteredRoom(Player newPlayer)
    {
        if (newPlayer != null)
            AddSystemChatMessage($"{SanitizeRichText(newPlayer.NickName)} ist der Crew beigetreten.");
    }

    public override void OnPlayerLeftRoom(Player otherPlayer)
    {
        if (otherPlayer != null)
            AddSystemChatMessage($"{SanitizeRichText(otherPlayer.NickName)} hat die Lobby verlassen.");
    }

    public override void OnMasterClientSwitched(Player newMasterClient)
    {
        if (PhotonNetwork.IsMasterClient)
        {
            EnsureDefaultLobbySettings();
            if (!isStartingGame && !Voyage.Loading)
            {
                SetRoomSetting(LobbySettingsKeys.CaptainName, PhotonNetwork.NickName);
            }
            if (GetRoomSetting(LobbySettingsKeys.GameStarted, false) && !loadCoroutineStarted)
            {
                TriggerLoadAtChartOnce();
            }
        }
        if (newMasterClient != null)
            AddSystemChatMessage($"Neuer Kapitän: {SanitizeRichText(newMasterClient.NickName)}");
    }

    public override void OnRoomPropertiesUpdate(ExitGames.Client.Photon.Hashtable propertiesThatChanged)
    {
        if (GetRoomSetting(LobbySettingsKeys.GameStarted, false)) Voyage.Begin();

        if (pendingStartAfterPropSync &&
            PhotonNetwork.IsMasterClient &&
            propertiesThatChanged != null &&
            propertiesThatChanged.ContainsKey(LobbySettingsKeys.GameStarted) &&
            propertiesThatChanged[LobbySettingsKeys.GameStarted] is bool started && started)
        {
            pendingStartAfterPropSync = false;
            TriggerLoadAtChartOnce();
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
            AppendChatMessage(msg);
            if (photonEvent.Sender != NetEvents.LocalActorNumber) Voyage.IncomingChat();
        }
    }

    internal void SendChat(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        int actor = NetEvents.LocalActorNumber;
        string hex = PlayerColorUtility.GetHexForActor(actor, true);
        string nick = SanitizeRichText(string.IsNullOrEmpty(PhotonNetwork.NickName) ? "Kapitän" : PhotonNetwork.NickName);
        string safeText = SanitizeRichText(text);
        string formatted = $"<color=#{hex}><b>{nick}:</b></color> {safeText}";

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
    }

    public static string SanitizeRichText(string raw)
    {
        if (string.IsNullOrEmpty(raw)) return string.Empty;
        return raw.Replace("<", "\u200B<");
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
}
