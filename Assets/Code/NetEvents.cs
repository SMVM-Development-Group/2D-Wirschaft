using Photon.Pun;
using Photon.Realtime;
using ExitGames.Client.Photon;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Centralized Photon RaiseEvent codes and globally collision-free network ID generator.
/// </summary>
public static class NetEvents
{
    public const byte Chat                = 1;
    public const byte BuildingSpawn       = 2;
    public const byte VillagerSpawn       = 11;
    public const byte SoldierSpawn        = 12;
    public const byte BuildingDestroy     = 13;
    public const byte ShipSync            = 14;
    public const byte SoldierMove         = 15;
    public const byte BuildingDamage      = 16;
    public const byte BuildingCapture     = 17;
    public const byte PierLine            = 18;
    public const byte BuildingUpgrade     = 19;
    public const byte WorldStateRequest   = 20;
    public const byte WorldStateResponse  = 21;
    public const byte PierRemove          = 22;
    public const byte ResourceNodeRemove  = 23;
    public const byte VillagerDestroy     = 24;
    public const byte VillagerRoleChange  = 25;
    public const byte SoldierDamage       = 26;
    public const byte SoldierDeath        = 27;
    public const byte SoldierAttackVfx    = 28;
    public const byte ShipDamage          = 29;
    public const byte ShipDestroy         = 30;
    public const byte ShipAttackVfx       = 31;
    public const byte TowerFireVfx        = 32;
    public const byte BuildingRepair      = 33;
    public const byte SoldierEmbarked     = 34;
    public const byte SoldierHeal         = 35;
    public const byte MeleeSlashVfx       = 36;
    public const byte ConstructionPhase   = 37;
    public const byte VillagerDamage      = 38;
    public const byte VillagerState       = 39;
    public const byte SoldierModSync      = 40;
    public const byte SoldierStatusSync   = 41;
    public const byte TreasureClaim       = 42;
    public const byte AttackEffects       = 43;
    public const byte PierHit             = 44;
    public const byte TradeActionRequest  = 97;
    public const byte TradeActionResult   = 98;
    public const byte GoldTransfer        = 99;

    private static int localSequence = 1;

    /// <summary>
    /// Resets the local sequence counter when entering a fresh match.
    /// </summary>
    public static void ResetLocalSequence()
    {
        localSequence = 1;
    }

    /// <summary>
    /// Returns the local Photon ActorNumber (or 1 in offline mode).
    /// </summary>
    public static int LocalActorNumber =>
        (PhotonNetwork.InRoom && PhotonNetwork.LocalPlayer != null)
            ? PhotonNetwork.LocalPlayer.ActorNumber
            : 1;

    /// <summary>
    /// Generates a globally unique network ID scoped to the local player's ActorNumber
    /// so IDs from different clients can NEVER collide.
    /// </summary>
    internal static void ReserveLocalId(int id)
    {
        if (id / 100000 == LocalActorNumber && id % 100000 < 99999)
            localSequence = System.Math.Max(localSequence, id % 100000 + 1);
    }
    public static int AllocateNetId()
    {
        int actor = LocalActorNumber;
        return actor * 100000 + (localSequence++);
    }

    public static void RaiseUnitDeath(byte code, int id, string facing, Vector3 position, int role = -1)
    {
        RaiseReliable(code, new object[] { id, facing ?? "Down", PhotonNetwork.ServerTimestamp,
            position.x, position.y, role });
    }

    public static float ApplyDeathPose(object[] data, Transform unit)
    {
        unit.position = new Vector3((float)data[3], (float)data[4], unit.position.z);
        int ageMs = unchecked(PhotonNetwork.ServerTimestamp - (int)data[2]);
        return Mathf.Max(0, ageMs) * 0.001f;
    }

    public static void RaiseReliable(byte code, object payload, ReceiverGroup receivers = ReceiverGroup.Others)
    {
        if (!PhotonNetwork.InRoom) return;
        RaiseEventOptions opts = new RaiseEventOptions { Receivers = receivers };
        PhotonNetwork.RaiseEvent(code, payload, opts, SendOptions.SendReliable);
    }

    public static void RaiseReliableToActor(byte code, object payload, int targetActorNumber)
    {
        if (!PhotonNetwork.InRoom) return;
        RaiseEventOptions opts = new RaiseEventOptions { TargetActors = new[] { targetActorNumber } };
        PhotonNetwork.RaiseEvent(code, payload, opts, SendOptions.SendReliable);
    }

    public static void RaiseUnreliable(byte code, object payload, ReceiverGroup receivers = ReceiverGroup.Others)
    {
        if (!PhotonNetwork.InRoom) return;
        RaiseEventOptions opts = new RaiseEventOptions { Receivers = receivers };
        PhotonNetwork.RaiseEvent(code, payload, opts, SendOptions.SendUnreliable);
    }
}

// Repeat the existing single-unit layout, keeping each event small even for large armies.
internal sealed class MovementBatch
{
    private const int MaxFields = 120;
    private readonly List<object> fields = new List<object>(MaxFields);
    private readonly byte code;
    private readonly bool reliable;

    public MovementBatch(byte code, bool reliable)
    {
        this.code = code;
        this.reliable = reliable;
    }

    public void Add(int netId, Vector2 position, float rotation = 0f)
    {
        fields.Add(netId);
        fields.Add(position.x);
        fields.Add(position.y);
        if (code == NetEvents.ShipSync) fields.Add(rotation);
        if (fields.Count >= MaxFields) Flush();
    }

    public void Flush()
    {
        if (fields.Count == 0) return;
        if (reliable) NetEvents.RaiseReliable(code, fields.ToArray());
        else NetEvents.RaiseUnreliable(code, fields.ToArray());
        fields.Clear();
    }
}
