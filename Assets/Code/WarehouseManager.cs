using UnityEngine;
using System.Collections.Generic;
using System.Linq;
using Photon.Pun;
using Photon.Realtime;
using ExitGames.Client.Photon;

/// <summary>
/// Manages all warehouses and tracks accurate island ownership using O(1) IslandManager island IDs.
/// </summary>
public class WarehouseManager : MonoBehaviour, IOnEventCallback
{
    private const byte WarehouseCaptureEventCode = 10;

    public static WarehouseManager Instance { get; private set; }

    [Header("Warehouse Settings")]
    public int maxWarehousesPerPlayer = 8;

    private readonly List<Warehouse> localWarehouses = new List<Warehouse>();
    private readonly List<Warehouse> enemyWarehouses = new List<Warehouse>();

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
        }
        else
        {
            Destroy(gameObject);
            return;
        }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void OnEnable()
    {
        PhotonNetwork.AddCallbackTarget(this);
    }

    private void OnDisable()
    {
        PhotonNetwork.RemoveCallbackTarget(this);
    }

    public void OnEvent(EventData photonEvent)
    {
        // Emfänger für "Lagerhaus erobert" (vorher wurde Event 10 gesendet, aber NIE verarbeitet!)
        if (photonEvent.Code == WarehouseCaptureEventCode && photonEvent.CustomData is object[] data)
        {
            ReceiveWarehouseCapture(data);
        }
    }

    private void ReceiveWarehouseCapture(object[] data)
    {
        if (data == null || data.Length < 4) return;

        string warehouseName = (string)data[0];
        float x = (float)data[1];
        float y = (float)data[2];
        int attackerPlayerId = (int)data[3];

        Warehouse best = null;
        float bestDist = 1.5f; // Toleranz
        Vector2 targetPos = new Vector2(x, y);

        foreach (var w in localWarehouses)
        {
            if (w == null) continue;
            float d = Vector2.Distance(w.transform.position, targetPos);
            if (d < bestDist)
            {
                bestDist = d;
                best = w;
            }
        }

        if (best == null)
        {
            foreach (var w in enemyWarehouses)
            {
                if (w == null) continue;
                if (w.gameObject.name != warehouseName) continue;
                float d = Vector2.Distance(w.transform.position, targetPos);
                if (d < bestDist)
                {
                    bestDist = d;
                    best = w;
                }
            }
        }

        if (best != null)
        {
            TransferWarehouseOwnership(best, attackerPlayerId);
            best.SetOwner(false);
            Debug.Log($"[WarehouseManager] Capture received for '{warehouseName}' @{targetPos} by player {attackerPlayerId}");
        }
        else
        {
            Debug.LogWarning($"[WarehouseManager] Capture für '{warehouseName}' @{targetPos} empfangen, aber kein Warehouse gefunden.");
        }
    }

    /// <summary>Register-Zugriff auf lokale Lagerhäuser — statt FindObjectsOfType pro Frame.</summary>
    public System.Collections.Generic.IReadOnlyList<Warehouse> LocalWarehouses => localWarehouses;

    public void RegisterWarehouse(Warehouse warehouse)
    {
        if (warehouse == null) return;
        localWarehouses.Remove(warehouse);
        enemyWarehouses.Remove(warehouse);

        if (warehouse.isLocal) localWarehouses.Add(warehouse);
        else enemyWarehouses.Add(warehouse);
    }

    public void UnregisterWarehouse(Warehouse warehouse)
    {
        if (warehouse == null) return;
        localWarehouses.Remove(warehouse);
        enemyWarehouses.Remove(warehouse);
    }

    public bool IsOnLocalIsland(Vector2 position)
    {
        int targetIsland = IslandManager.GetIslandIdAt(position);
        if (targetIsland < 0) return false;

        for (int i = 0; i < localWarehouses.Count; i++)
        {
            Warehouse w = localWarehouses[i];
            if (w == null) continue;
            int wIsland = w.islandId >= 0 ? w.islandId : IslandManager.GetIslandIdAt(w.transform.position);
            if (wIsland == targetIsland) return true;
        }
        return false;
    }

    public bool IsOnEnemyIsland(Vector2 position)
    {
        int targetIsland = IslandManager.GetIslandIdAt(position);
        if (targetIsland < 0) return false;

        for (int i = 0; i < enemyWarehouses.Count; i++)
        {
            Warehouse w = enemyWarehouses[i];
            if (w == null) continue;
            int wIsland = w.islandId >= 0 ? w.islandId : IslandManager.GetIslandIdAt(w.transform.position);
            if (wIsland == targetIsland) return true;
        }
        return false;
    }

    public bool IsIslandOwnedByLocal(int islandId)
    {
        if (islandId < 0) return false;
        for (int i = 0; i < localWarehouses.Count; i++)
        {
            Warehouse w = localWarehouses[i];
            if (w == null) continue;
            int wIsland = w.islandId >= 0 ? w.islandId : IslandManager.GetIslandIdAt(w.transform.position);
            if (wIsland == islandId) return true;
        }
        return false;
    }

    public bool IsIslandOwnedByEnemy(int islandId)
    {
        if (islandId < 0) return false;
        for (int i = 0; i < enemyWarehouses.Count; i++)
        {
            Warehouse w = enemyWarehouses[i];
            if (w == null) continue;
            int wIsland = w.islandId >= 0 ? w.islandId : IslandManager.GetIslandIdAt(w.transform.position);
            if (wIsland == islandId) return true;
        }
        return false;
    }

    public Warehouse GetNearestLocalWarehouse(Vector2 position)
    {
        Warehouse nearest = null;
        float minDist = float.MaxValue;
        for (int i = 0; i < localWarehouses.Count; i++)
        {
            Warehouse w = localWarehouses[i];
            if (w == null) continue;
            float d = Vector2.Distance(position, w.transform.position);
            if (d < minDist) { minDist = d; nearest = w; }
        }
        return nearest;
    }

    public Warehouse GetNearestWarehouse(Vector2 position, bool localOnly = true)
    {
        if (localOnly) return GetNearestLocalWarehouse(position);

        Warehouse nearest = null;
        float minDist = float.MaxValue;
        foreach (Warehouse w in localWarehouses.Concat(enemyWarehouses))
        {
            if (w == null) continue;
            float d = Vector2.Distance(position, w.transform.position);
            if (d < minDist) { minDist = d; nearest = w; }
        }
        return nearest;
    }

    public List<Warehouse> GetWarehousesOnIsland(Vector2 position)
    {
        int targetIsland = IslandManager.GetIslandIdAt(position);
        List<Warehouse> result = new List<Warehouse>();
        if (targetIsland < 0) return result;

        foreach (Warehouse w in localWarehouses.Concat(enemyWarehouses))
        {
            if (w == null) continue;
            int wIsland = w.islandId >= 0 ? w.islandId : IslandManager.GetIslandIdAt(w.transform.position);
            if (wIsland == targetIsland) result.Add(w);
        }
        return result;
    }

    public int GetLocalWarehouseCount() => localWarehouses.Count(w => w != null);
    public int GetEnemyWarehouseCount() => enemyWarehouses.Count(w => w != null);

    public List<Warehouse> GetLocalWarehouses() => localWarehouses.Where(w => w != null).ToList();
    public List<Warehouse> GetAllWarehouses() => localWarehouses.Concat(enemyWarehouses).Where(w => w != null).ToList();

    public void TransferWarehouseOwnership(Warehouse warehouse, int newOwnerPlayerId)
    {
        if (warehouse == null) return;
        localWarehouses.Remove(warehouse);
        enemyWarehouses.Remove(warehouse);

        warehouse.ownerActorNumber = newOwnerPlayerId;
        warehouse.isLocal = newOwnerPlayerId == NetEvents.LocalActorNumber;

        if (warehouse.isLocal) localWarehouses.Add(warehouse);
        else enemyWarehouses.Add(warehouse);
    }
}
