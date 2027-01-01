using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using TMPro;
using Photon.Pun;
using Photon.Realtime;
using ExitGames.Client.Photon;
using Random = UnityEngine.Random;

/// <summary>
/// Clean, resilient Start Menu & Photon Lobby controller driven by Voyage UI.
/// Preserves legacy scene [SerializeField] bindings so StartMenuScene.unity has zero missing fields.
/// Fixes:
/// - Unified LobbySettingsKeys defaults across Normal Create, TestLobby & OfflineSolo
/// - JoinRoomFromList matches both Room.Name and renamed DisplayName
/// - Double-click race protection on OfflineSolo & Create/Join actions
/// - Clean non-MasterClient scene sync without LoadLevel races
/// - Zero unreachable dead uGUI builder bloat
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
    private const string RoomCodePrefix = "LW-";

    /// <summary>Set true ONLY when user explicitly chose to leave a lobby/match.</summary>
    public static bool PendingLeaveRoomOnStart;
    /// <summary>Optional diagnostic status shown on return from Lobby/Game.</summary>
    public static string LastNoticeMessage;

    internal readonly Dictionary<string, RoomInfo> cachedRoomList = new Dictionary<string, RoomInfo>();

    internal string captain, voyageName = "Sonnenbucht";
    internal bool hidden;
    internal int selectedMaxPlayers = DefaultMaxPlayers;
    internal string selectedWorldSize = "Standard";
    internal int selectedAICount = 0;

    private bool isJoiningOrCreating;
    private bool pendingOfflineSolo;
    private bool refreshingRooms;

    private void Start()
    {
        Time.timeScale = 1f;
        Application.runInBackground = true;
        PhotonNetwork.KeepAliveInBackground = 60f;
        PhotonNetwork.IsMessageQueueRunning = true;
        PhotonNetwork.AutomaticallySyncScene = true;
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
        Voyage.RefreshBrowser();

        ClientState state = PhotonNetwork.NetworkClientState;
        if (PhotonNetwork.InRoom)
        {
            if (PendingLeaveRoomOnStart)
            {
                PendingLeaveRoomOnStart = false;
                SetStatus("Verlasse vorherigen Raum …", UITheme.TextWarning);
                PhotonNetwork.LeaveRoom(false);
                return;
            }

            bool started = IsCurrentRoomGameStarted();
            SetStatus("Betrete Raum …", UITheme.TextPositive);
            if (PhotonNetwork.IsMasterClient)
            {
                PhotonNetwork.LoadLevel(started ? SceneNames.GameScene : SceneNames.LobbyScene);
            }
            else
            {
                StartCoroutine(EnsureGuestEntersRoomScene(started));
            }
            return;
        }
        PendingLeaveRoomOnStart = false;

        if (PhotonNetwork.InLobby)
        {
            SetStatus("Verbunden · Bereit zur Abfahrt!", UITheme.TextPositive);
            SetConnectionActionsInteractable(true);
            return;
        }

        if (state == ClientState.ConnectedToMasterServer)
        {
            SetStatus("Trete Lobby bei …", UITheme.TextWarning);
            if (!PhotonNetwork.JoinLobby())
            {
                SetStatus("Lobby nicht erreichbar. Öffne Einstellungen → Neu verbinden.", UITheme.TextNegative);
            }
            return;
        }

        if (state == ClientState.ConnectingToMasterServer ||
            state == ClientState.ConnectingToNameServer ||
            state == ClientState.Authenticating ||
            state == ClientState.JoiningLobby ||
            state == ClientState.DisconnectingFromGameServer)
        {
            SetStatus("Verbinde mit Photon-Server …", UITheme.TextWarning);
            return;
        }

        SetStatus("Verbinde mit Photon …", UITheme.TextWarning);
        if (!PhotonNetwork.ConnectUsingSettings())
        {
            SetStatus("Verbindung konnte nicht gestartet werden.", UITheme.TextNegative);
        }
    }

    private void LoadSavedPlayerName()
    {
        string saved = PlayerPrefs.GetString(PlayerNamePrefKey, "");
        if (string.IsNullOrWhiteSpace(saved))
        {
            saved = "Kapitän" + Random.Range(100, 999);
        }

        if (playerNameInput != null) playerNameInput.text = saved;
        PhotonNetwork.NickName = saved;
        captain = saved;
    }

    private string GetCurrentPlayerName()
    {
        if (captain != null) return captain.Trim();
        string name = playerNameInput != null ? playerNameInput.text : PhotonNetwork.NickName;
        return (name ?? string.Empty).Trim();
    }

    private string GetCurrentRoomName()
    {
        if (voyageName != null) return voyageName.Trim();
        string name = roomNameInput != null ? roomNameInput.text : string.Empty;
        return (name ?? string.Empty).Trim();
    }

    private bool PreparePlayerName()
    {
        string name = GetCurrentPlayerName();
        if (string.IsNullOrEmpty(name))
        {
            SetStatus("Bitte gib zuerst einen Kapitänsnamen ein.", UITheme.TextNegative);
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
        SetStatus("Mit Server verbunden · Trete Lobby bei …", UITheme.TextWarning);
        if (!PhotonNetwork.InLobby)
        {
            if (!PhotonNetwork.JoinLobby())
            {
                SetStatus("Lobby nicht erreichbar. Öffne Einstellungen → Neu verbinden.", UITheme.TextNegative);
            }
        }
    }

    internal void RefreshPublicRooms()
    {
        if (refreshingRooms || isJoiningOrCreating) return;
        if (!PhotonNetwork.InLobby)
        {
            if (!PhotonNetwork.InRoom) InitializePhotonConnection();
            return;
        }
        refreshingRooms = PhotonNetwork.LeaveLobby();
        if (refreshingRooms) SetStatus("Aktualisiere Lobbyliste …", UITheme.TextWarning);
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
        Voyage.RefreshBrowser();
        SetStatus("Online · Bereit zur Seefahrt!", UITheme.TextPositive);
        SetConnectionActionsInteractable(true);
    }

    public override void OnLeftRoom()
    {
        cachedRoomList.Clear();
        Voyage.RefreshBrowser();
        if (PhotonNetwork.NetworkClientState == ClientState.ConnectedToMasterServer)
        {
            if (!PhotonNetwork.JoinLobby())
            {
                SetStatus("Lobby nicht erreichbar. Öffne Einstellungen → Neu verbinden.", UITheme.TextNegative);
            }
        }
    }

    public override void OnDisconnected(DisconnectCause cause)
    {
        refreshingRooms = false;
        isJoiningOrCreating = false;
        cachedRoomList.Clear();
        Voyage.RefreshBrowser();
        SetConnectionActionsInteractable(false);

        if (pendingOfflineSolo)
        {
            pendingOfflineSolo = false;
            StartOfflineSoloRoomNow();
            return;
        }

        if (cause == DisconnectCause.DisconnectByClientLogic)
        {
            SetStatus("Offline · Öffne Einstellungen → Neu verbinden für Online-Spiele.", UITheme.TextSecondary);
        }
        else
        {
            SetStatus($"Verbindung getrennt ({cause}). Einstellungen → Neu verbinden.", UITheme.TextNegative);
        }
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

        Voyage.RefreshBrowser();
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
        Room room = PhotonNetwork.CurrentRoom;
        string displayName = room.CustomProperties?[LobbySettingsKeys.DisplayName] as string ?? room.Name;
        SetStatus($"Lobby „{displayName}“ beigetreten!", UITheme.TextPositive);

        PhotonNetwork.LocalPlayer.SetCustomProperties(new Hashtable { { LobbySettingsKeys.PlayerReady, false } });
        PhotonNetwork.AutomaticallySyncScene = true;
        bool gameStarted = IsCurrentRoomGameStarted();

        if (PhotonNetwork.IsMasterClient)
        {
            PhotonNetwork.LoadLevel(gameStarted ? SceneNames.GameScene : SceneNames.LobbyScene);
        }
        else
        {
            SetStatus("Trete Kapitänskajüte bei …", UITheme.TextGold);
            StartCoroutine(EnsureGuestEntersRoomScene(gameStarted));
        }
    }

    private System.Collections.IEnumerator EnsureGuestEntersRoomScene(bool gameStarted)
    {
        yield return new WaitForSecondsRealtime(0.85f);
        if (PhotonNetwork.InRoom &&
            PhotonNetwork.IsMessageQueueRunning &&
            SceneManager.GetActiveScene().name == SceneNames.StartMenuScene)
        {
            bool startedNow = IsCurrentRoomGameStarted() || gameStarted;
            SceneManager.LoadScene(startedNow ? SceneNames.GameScene : SceneNames.LobbyScene);
        }
    }

    public override void OnCreateRoomFailed(short returnCode, string message)
    {
        LocalSave.Pending = null;
        isJoiningOrCreating = false;
        SetStatus($"Lobby konnte nicht erstellt werden: {message}", UITheme.TextNegative);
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
        SetStatus("Keine offene Lobby gefunden. Erstelle einfach eine neue!", UITheme.TextWarning);
        SetConnectionActionsInteractable(true);
    }

    // ── Public Button Callbacks (Voyage & Legacy Scene-Wired Compatible) ─────

    public void OnCreateRoomButtonClicked()
    {
        if (!CanMatchmake()) return;
        if (!PreparePlayerName()) return;

        string roomName = GetCurrentRoomName();
        if (string.IsNullOrEmpty(roomName))
        {
            roomName = "Insel_" + Random.Range(1000, 9999);
            voyageName = roomName;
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
                { LobbySettingsKeys.DisplayName, roomName },
                { LobbySettingsKeys.CaptainName, PhotonNetwork.NickName },
                { LobbySettingsKeys.StartGold, 500 },
                { LobbySettingsKeys.StartTimber, 100 },
                { LobbySettingsKeys.ResourceAbundance, "Normal" },
                { LobbySettingsKeys.AICount, Mathf.Clamp(selectedAICount, 0, 3) },
                { LobbySettingsKeys.DebugMode, false },
                { LobbySettingsKeys.GameStarted, false }
            },
            CustomRoomPropertiesForLobby = new[]
            {
                LobbySettingsKeys.DisplayName,
                LobbySettingsKeys.CaptainName,
                LobbySettingsKeys.WorldSize,
                LobbySettingsKeys.AICount,
                LobbySettingsKeys.GameStarted
            }
        };

        isJoiningOrCreating = true;
        SetConnectionActionsInteractable(false);
        SetStatus($"Erstelle Lobby „{roomName}“ …", UITheme.TextGold);
        CheckDispatch(PhotonNetwork.CreateRoom(NewRoomCode(), opts, TypedLobby.Default));
    }

    public void OnJoinRandomButtonClicked()
    {
        if (!CanMatchmake()) return;
        if (!PreparePlayerName()) return;

        isJoiningOrCreating = true;
        SetConnectionActionsInteractable(false);
        SetStatus("Suche zufällige Lobby …", UITheme.TextGold);
        CheckDispatch(PhotonNetwork.JoinRandomRoom(new Hashtable { { LobbySettingsKeys.GameStarted, false } }, 0));
    }

    public void OnJoinByNameButtonClicked()
    {
        JoinRoomFromList(GetCurrentRoomName());
    }

    public void OnTestLobbyButtonClicked()
    {
        if (!CanMatchmake()) return;
        if (!PreparePlayerName()) return;

        RoomOptions opts = new RoomOptions
        {
            MaxPlayers = 4,
            IsVisible = false,
            IsOpen = true,
            CleanupCacheOnLeave = true,
            CustomRoomProperties = new Hashtable
            {
                { LobbySettingsKeys.TestMode, true },
                { LobbySettingsKeys.WorldSize, selectedWorldSize },
                { LobbySettingsKeys.MapSeed, Random.Range(1, 9999999) },
                { LobbySettingsKeys.GameSpeed, 1f },
                { LobbySettingsKeys.DayLength, 90f },
                { LobbySettingsKeys.StartVillagers, 10 },
                { LobbySettingsKeys.StartWorkers, 3 },
                { LobbySettingsKeys.DisplayName, "Test-Arena" },
                { LobbySettingsKeys.CaptainName, PhotonNetwork.NickName },
                { LobbySettingsKeys.StartGold, 500 },
                { LobbySettingsKeys.StartTimber, 100 },
                { LobbySettingsKeys.ResourceAbundance, "Normal" },
                { LobbySettingsKeys.DebugMode, true },
                { LobbySettingsKeys.GameStarted, false }
            },
            CustomRoomPropertiesForLobby = new[]
            {
                LobbySettingsKeys.DisplayName,
                LobbySettingsKeys.CaptainName,
                LobbySettingsKeys.WorldSize,
                LobbySettingsKeys.GameStarted
            }
        };

        isJoiningOrCreating = true;
        SetConnectionActionsInteractable(false);
        SetStatus("Starte Test-Arena (mit Debug-Vorräten & Bot-Gegner) …", UITheme.TextGold);
        CheckDispatch(PhotonNetwork.CreateRoom(NewRoomCode(), opts, TypedLobby.Default));
    }

    public void OnOfflineSoloClicked() => StartLocalMatch(null);
    internal void OnContinueLocalMatch(bool automatic)
    {
        var save = LocalSave.Load(automatic);
        if (save == null) { SetStatus("Kein lesbarer Spielstand.", UITheme.TextWarning); return; }
        StartLocalMatch(save);
    }
    private void StartLocalMatch(LocalSave.Snapshot save)
    {
        if (pendingOfflineSolo || isJoiningOrCreating) return;
        if (!PreparePlayerName()) return;
        LocalSave.Pending = save;
        isJoiningOrCreating = true;
        if (PhotonNetwork.IsConnected)
        {
            pendingOfflineSolo = true;
            SetConnectionActionsInteractable(false);
            SetStatus("Wechsle in den Einzelspieler-Modus …", UITheme.TextGold);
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
                { LobbySettingsKeys.TestMode, true },
                { LobbySettingsKeys.WorldSize, selectedWorldSize },
                { LobbySettingsKeys.MapSeed, Random.Range(1, 9999999) },
                { LobbySettingsKeys.GameSpeed, 1f },
                { LobbySettingsKeys.DayLength, 90f },
                { LobbySettingsKeys.StartVillagers, 10 },
                { LobbySettingsKeys.StartWorkers, 3 },
                { LobbySettingsKeys.DisplayName, "Einzelspieler" },
                { LobbySettingsKeys.CaptainName, PhotonNetwork.NickName },
                { LobbySettingsKeys.StartGold, 500 },
                { LobbySettingsKeys.StartTimber, 100 },
                { LobbySettingsKeys.ResourceAbundance, "Normal" },
                { LobbySettingsKeys.AICount, 1 },
                { LobbySettingsKeys.DebugMode, false },
                { LobbySettingsKeys.GameStarted, true },
                { LobbySettingsKeys.InitialPlayerCount, 2 },
                { LobbySettingsKeys.IslandAssignments, "1:0,99:1" },
                { LobbySettingsKeys.GameStartTime, PhotonNetwork.Time }
            }
        };
        if (LocalSave.Pending != null) LocalSave.ApplySettings(opts.CustomRoomProperties, LocalSave.Pending);
        if (!PhotonNetwork.CreateRoom("Solo_Offline", opts))
        {
            isJoiningOrCreating = false;
            LocalSave.Pending = null;
            SetStatus("Einzelspieler-Start fehlgeschlagen.", UITheme.TextNegative);
        }
    }

    internal void JoinRoomFromList(string roomName)
    {
        if (string.IsNullOrWhiteSpace(roomName))
        {
            SetStatus("Bitte den Namen der Lobby eingeben.", UITheme.TextWarning);
            return;
        }

        if (!CanMatchmake()) return;

        string query = roomName.Trim();
        if (!cachedRoomList.TryGetValue(query, out RoomInfo room))
        {
            room = cachedRoomList.Values.FirstOrDefault(candidate =>
                string.Equals(candidate.Name, query, StringComparison.OrdinalIgnoreCase));
        }

        string resolvedRoom = room?.Name ?? query;
        if (room == null)
        {
            if (IsRoomCode(query))
            {
                resolvedRoom = query.ToUpperInvariant();
            }
            else
            {
                RoomInfo[] matches = cachedRoomList.Values.Where(candidate =>
                    string.Equals((candidate.CustomProperties?[LobbySettingsKeys.DisplayName] as string)?.Trim(),
                        query, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                if (matches.Length > 1)
                {
                    SetStatus("Mehrere Lobbys haben diesen Namen. Wähle eine aus der Liste oder gib ihren Beitrittscode ein.",
                        UITheme.TextWarning);
                    return;
                }
                room = matches.FirstOrDefault();
                resolvedRoom = room?.Name ?? query;
            }
        }

        if (!PreparePlayerName()) return;

        isJoiningOrCreating = true;
        SetConnectionActionsInteractable(false);
        string displayName = room?.CustomProperties?[LobbySettingsKeys.DisplayName] as string ?? query;
        SetStatus($"Trete „{displayName}“ bei …", UITheme.TextGold);
        CheckDispatch(PhotonNetwork.JoinRoom(resolvedRoom));
    }

    private static string NewRoomCode() =>
        RoomCodePrefix + Guid.NewGuid().ToString("N").Substring(0, 12).ToUpperInvariant();

    private static bool IsRoomCode(string value) =>
        value.Length == RoomCodePrefix.Length + 12 &&
        value.StartsWith(RoomCodePrefix, StringComparison.OrdinalIgnoreCase) &&
        value.Skip(RoomCodePrefix.Length).All(Uri.IsHexDigit);

    internal void OnReconnectClicked()
    {
        pendingOfflineSolo = false;
        LocalSave.Pending = null;
        isJoiningOrCreating = false;
        refreshingRooms = false;
        InitializePhotonConnection();
    }

    public void OnQuitClicked()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private bool CanMatchmake()
    {
        if (isJoiningOrCreating || refreshingRooms) return false;
        if (PhotonNetwork.InLobby && PhotonNetwork.IsConnectedAndReady) return true;
        SetStatus(PhotonNetwork.IsConnected
            ? "Verbindung wird aufgebaut. Bitte kurz warten."
            : "Keine Verbindung. Öffne Einstellungen → Neu verbinden.", UITheme.TextWarning);
        return false;
    }

    private void CheckDispatch(bool accepted)
    {
        if (accepted) return;
        isJoiningOrCreating = false;
        SetConnectionActionsInteractable(true);
        SetStatus("Anfrage konnte nicht gesendet werden. Bitte erneut versuchen.", UITheme.TextNegative);
    }

    private void SetConnectionActionsInteractable(bool interactable)
    {
        if (createRoomButton != null) createRoomButton.interactable = interactable;
        if (joinRandomButton != null) joinRandomButton.interactable = interactable;
        if (joinByNameButton != null) joinByNameButton.interactable = interactable;
        if (testLobbyButton != null) testLobbyButton.interactable = interactable;
    }

    private void SetStatus(string message, Color color)
    {
        if (color == UITheme.TextNegative) Voyage.MenuError();
        Voyage.Status(message);
        if (statusText != null)
        {
            statusText.text = message;
        }
    }
}
