using System.Collections.Generic;
using UnityEngine;
using Photon.Pun;
using Photon.Realtime;
using ExitGames.Client.Photon;

/// <summary>
/// Live second Photon client ("TESTBOT") for testing real multiplayer sync inside a Test Lobby.
/// Migrated cleanly to NetEvents protocol (2, 11, 12, 14, 15, 16, 26) with zero event collisions
/// and self-attack bug fixed!
/// </summary>
public class TestBotClient : MonoBehaviour
{
    private LoadBalancingClient botClient;
    private BotCallbacks callbacks;
    private bool isConnectedAndInRoom;
    private int botActorNumber;
    private int botNetSeq = 1;
    private string statusLine = "Verbinde Bot...";

    private bool baseBuilt;
    private float actionTimer;
    private Vector2 botIslandCenter;
    private Vector2 playerIslandCenter;
    private readonly List<BotSoldier> botSoldiers = new List<BotSoldier>();
    private int botShipNetId;
    private Vector2 botShipPos;

    private class BotSoldier
    {
        public int netId;
        public SoldierType type;
        public Vector2 pos;
    }

    private int AllocBotNetId() => botActorNumber * 100000 + (botNetSeq++);

    public string GetStatusLine() => statusLine;

    private void Start()
    {
        if (!PhotonNetwork.InRoom || PhotonNetwork.OfflineMode)
        {
            statusLine = "Offline (Bot inaktiv)";
            enabled = false;
            return;
        }

        botClient = new LoadBalancingClient();
        callbacks = new BotCallbacks(this);
        botClient.AddCallbackTarget(callbacks);
        botClient.NickName = "TESTBOT";

        AppSettings settings = new AppSettings();
        PhotonNetwork.PhotonServerSettings.AppSettings.CopyTo(settings);
        settings.AppVersion = PhotonNetwork.AppVersion;
        if (!string.IsNullOrEmpty(PhotonNetwork.CloudRegion))
        {
            settings.FixedRegion = PhotonNetwork.CloudRegion;
        }

        statusLine = "Verbinde mit Photon...";
        botClient.ConnectUsingSettings(settings);
    }

    private void Update()
    {
        if (botClient == null) return;
        botClient.Service();

        if (!isConnectedAndInRoom || Voyage.Loading) return;
        if (IslandManager.Instance == null || !IslandManager.Instance.IsGenerated) return;

        actionTimer += Time.deltaTime;
        if (!baseBuilt && actionTimer >= 2.0f)
        {
            actionTimer = 0f;
            BuildBotBaseAndArmy();
            baseBuilt = true;
            return;
        }

        if (baseBuilt && actionTimer >= 0.45f)
        {
            actionTimer = 0f;
            StepBotUnitsAndCombat();
        }
    }

    private void OnDestroy()
    {
        Shutdown();
    }

    public void Shutdown()
    {
        if (botClient != null)
        {
            if (callbacks != null) botClient.RemoveCallbackTarget(callbacks);
            if (botClient.IsConnected) botClient.Disconnect();
            botClient = null;
        }
        isConnectedAndInRoom = false;
    }

    internal void OnBotConnectedToMaster()
    {
        if (!PhotonNetwork.InRoom || PhotonNetwork.CurrentRoom == null) return;
        statusLine = "Trete Raum bei...";
        EnterRoomParams p = new EnterRoomParams { RoomName = PhotonNetwork.CurrentRoom.Name };
        botClient.OpJoinRoom(p);
    }

    internal void OnBotJoinedRoom()
    {
        isConnectedAndInRoom = true;
        botActorNumber = botClient.LocalPlayer.ActorNumber;
        statusLine = $"Aktiv (Actor #{botActorNumber})";

        if (IslandManager.Instance != null)
        {
            playerIslandCenter = IslandManager.Instance.GetIslandPosition(0);
            botIslandCenter = IslandManager.Instance.GetIslandPosition(1);
        }
    }

    private void RaiseBotEvent(byte code, object payload, bool reliable)
    {
        if (botClient == null || !isConnectedAndInRoom) return;
        RaiseEventOptions opts = new RaiseEventOptions { Receivers = ReceiverGroup.Others };
        SendOptions send = reliable ? SendOptions.SendReliable : SendOptions.SendUnreliable;
        botClient.OpRaiseEvent(code, payload, opts, send);
    }

    private static Vector2 FindSafeBotLand(Vector2 preferred)
    {
        Vector2Int p = BuildingManager.ToGrid(preferred);
        if (IslandManager.IsLand(p) && !IslandManager.IsTerrainBlocked(p) && !BuildingManager.IsOccupied(p))
            return new Vector2(p.x, p.y);
        for (int r = 1; r <= 10; r++)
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

    private void BuildBotBaseAndArmy()
    {
        if (IslandManager.Instance != null)
        {
            playerIslandCenter = IslandManager.Instance.GetIslandPosition(0);
            botIslandCenter = IslandManager.Instance.GetIslandPosition(1);
        }

        // Spawn a house, barracks, tower on guaranteed valid land cells using exact NetEvents schemas!
        SpawnBotBuilding("Kleines Haus", FindSafeBotLand(botIslandCenter + new Vector2(4f, 0f)), 1, 1);
        SpawnBotBuilding("Kaserne", FindSafeBotLand(botIslandCenter + new Vector2(-4f, 0f)), 2, 1);
        SpawnBotBuilding("Turm", FindSafeBotLand(botIslandCenter + new Vector2(0f, 5f)), 1, 1);

        // Spawn 4 bot villagers on valid land
        List<object> vPayload = new List<object> { botActorNumber };
        for (int i = 0; i < 4; i++)
        {
            Vector2 vPos = FindSafeBotLand(botIslandCenter + new Vector2((i - 1.5f) * 1.5f, -3f));
            vPayload.Add(AllocBotNetId());
            vPayload.Add((int)(i == 0 ? Villager.Role.Worker : Villager.Role.Villager));
            vPayload.Add(vPos.x);
            vPayload.Add(vPos.y);
        }
        RaiseBotEvent(NetEvents.VillagerSpawn, vPayload.ToArray(), true);

        // Spawn 4 bot soldiers on valid land
        SoldierType[] types = { SoldierType.Spear, SoldierType.Shield, SoldierType.Sword, SoldierType.Bow };
        for (int i = 0; i < types.Length; i++)
        {
            int sid = AllocBotNetId();
            Vector2 pos = FindSafeBotLand(botIslandCenter + new Vector2((i - 1.5f) * 1.8f, -5f));
            botSoldiers.Add(new BotSoldier { netId = sid, type = types[i], pos = pos });
            // Exact NetEvents.SoldierSpawn order: { netId, type, material, ownerActor, x, y }
            RaiseBotEvent(NetEvents.SoldierSpawn, new object[]
            {
                sid, (int)types[i], (int)WeaponMaterial.Stone, botActorNumber, pos.x, pos.y
            }, true);
        }

        // Spawn a constructed bot ship near shore
        Vector2Int shoreWater = BuildingManager.FindNearestWaterCell(BuildingManager.ToGrid(botIslandCenter), 60);
        botShipPos = new Vector2(shoreWater.x, shoreWater.y);
        botShipNetId = SpawnBotBuilding("Small Ship", botShipPos, 1, 2);
        statusLine = $"Basis & {botSoldiers.Count} Soldaten bereit";
    }

    private int SpawnBotBuilding(string bName, Vector2 pos, int w, int h)
    {
        int id = AllocBotNetId();
        // Exact NetEvents.BuildingSpawn schema: { name, Vector2 pos, rot, w, h, ownerActor, netId, waitForOwner }
        RaiseBotEvent(NetEvents.BuildingSpawn, new object[] { bName, pos, 0, w, h, botActorNumber, id, true }, true);
        RaiseBotEvent(NetEvents.ConstructionPhase, new object[] { id, true }, true);
        return id;
    }

    private void StepBotUnitsAndCombat()
    {
        // Patrol bot ship slightly toward player island over water (only while alive!)
        if (botShipNetId > 0)
        {
            Ship liveShip = Ship.FindByNetId(botShipNetId);
            if (liveShip == null || liveShip.currentHP <= 0)
            {
                botShipNetId = 0;
            }
            else if (liveShip.IsConstructed())
            {
                Vector2 dir = (playerIslandCenter - botShipPos).normalized;
                Vector2 next = botShipPos + dir * 0.4f;
                if (BuildingManager.IsNavigableWater(next))
                {
                    botShipPos = next;
                    float rot = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg - 90f;
                    RaiseBotEvent(NetEvents.ShipSync, new object[] { botShipNetId, botShipPos.x, botShipPos.y, rot }, false);
                }
            }
        }

        // Move surviving bot soldiers & attack nearby hostile player soldiers/buildings
        for (int i = botSoldiers.Count - 1; i >= 0; i--)
        {
            BotSoldier bs = botSoldiers[i];
            Soldier live = Soldier.FindByNetId(bs.netId);
            if (live == null || live.IsDead)
            {
                botSoldiers.RemoveAt(i);
                continue;
            }

            // Find closest player soldier
            Soldier targetSol = null;
            float bestD = 14f;
            for (int j = 0; j < Soldier.ActiveSoldiers.Count; j++)
            {
                Soldier s = Soldier.ActiveSoldiers[j];
                if (s == null || s.IsDead || s.isEmbarked || s.ownerActorNumber == botActorNumber) continue;
                float d = Vector2.Distance(bs.pos, s.Position2D);
                if (d < bestD) { bestD = d; targetSol = s; }
            }

            if (targetSol != null)
            {
                if (bestD <= (bs.type == SoldierType.Bow ? 12f : 2.0f))
                {
                    // Exact NetEvents.SoldierDamage + VFX!
                    RaiseBotEvent(NetEvents.SoldierDamage, new object[] { targetSol.netId, 6f, botActorNumber }, true);
                    if (bs.type == SoldierType.Bow)
                        RaiseBotEvent(NetEvents.SoldierAttackVfx, new object[] { bs.pos.x, bs.pos.y, targetSol.Position2D.x, targetSol.Position2D.y, false, false, bs.netId }, false);
                    else
                        RaiseBotEvent(NetEvents.MeleeSlashVfx, new object[] { bs.pos.x, bs.pos.y, targetSol.Position2D.x, targetSol.Position2D.y, (int)bs.type, false, bs.netId }, false);
                }
                else
                {
                    Vector2 step = Vector2.MoveTowards(bs.pos, targetSol.Position2D, 0.7f);
                    if (BuildingManager.IsWalkable(step))
                    {
                        bs.pos = step;
                        RaiseBotEvent(NetEvents.SoldierMove, new object[] { bs.netId, bs.pos.x, bs.pos.y }, false);
                    }
                }
            }
        }
    }

    private sealed class BotCallbacks : IConnectionCallbacks, IMatchmakingCallbacks, IOnEventCallback
    {
        private readonly TestBotClient owner;
        public BotCallbacks(TestBotClient o) => owner = o;

        public void OnConnected() { }
        public void OnConnectedToMaster() => owner.OnBotConnectedToMaster();
        public void OnDisconnected(DisconnectCause cause) => owner.statusLine = $"Getrennt ({cause})";
        public void OnRegionListReceived(RegionHandler regionHandler) { }
        public void OnCustomAuthenticationResponse(Dictionary<string, object> data) { }
        public void OnCustomAuthenticationFailed(string debugMessage) { }
        public void OnFriendListUpdate(List<FriendInfo> friendList) { }
        public void OnCreatedRoom() { }
        public void OnCreateRoomFailed(short returnCode, string message) { }
        public void OnJoinedRoom() => owner.OnBotJoinedRoom();
        public void OnJoinRoomFailed(short returnCode, string message) => owner.statusLine = $"Beitritt fehlgeschlagen: {message}";
        public void OnJoinRandomFailed(short returnCode, string message) { }
        public void OnLeftRoom() => owner.isConnectedAndInRoom = false;
        public void OnEvent(EventData photonEvent) { }
    }
}
