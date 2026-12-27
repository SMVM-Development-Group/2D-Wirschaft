using UnityEngine;
using System.Collections.Generic;

/// <summary>
/// Island ownership anchor & local storage linked directly to BuildingInstance HP/capture.
/// Fixes:
/// - Single unified HP/capture pipeline via BuildingInstance (no split HP, no dead Event 10)
/// - Proper ownerActorNumber tracking for 2-8 players
/// - No 9x9 BoxCollider2D overwrite bug, no SpriteRenderer NRE on Quad warehouses
/// </summary>
public class Warehouse : MonoBehaviour
{
    [Header("Warehouse Configuration")]
    public bool isLocal = true;
    public int ownerActorNumber = 1;
    public int maxHealth = 2000;
    public int currentHealth = 2000;

    [Header("Local Island Association")]
    public Vector2 islandCenter;
    public string localIslandId;
    public int islandId = -1;
    public bool isMainWarehouse = false;

    [Header("Storage")]
    public int storageCapacity = 200;
    private readonly Dictionary<string, int> storedResources = new Dictionary<string, int>();

    public int capturingPlayerId = -1;

    public System.Action<Warehouse> OnHealthChanged;
    public System.Action<Warehouse> OnCaptured;
    public System.Action OnResourcesChanged;

    private BuildingInstance buildingInstance;

    private void Awake()
    {
        buildingInstance = GetComponent<BuildingInstance>();
    }

    private void Start()
    {
        if (buildingInstance == null) buildingInstance = GetComponent<BuildingInstance>();
        DetermineIslandAssociation();
        // Only register ownership once constructed (prevents 0% colony blueprint exploit!)
        if (buildingInstance == null || buildingInstance.IsConstructed() || buildingInstance.startPreConstructed || buildingInstance.isPreBuiltLodging)
        {
            WarehouseManager.Instance?.RegisterWarehouse(this);
        }
    }

    private void OnDestroy()
    {
        WarehouseManager.Instance?.UnregisterWarehouse(this);
    }

    private void DetermineIslandAssociation()
    {
        Vector2 pos = transform.position;
        islandId = IslandManager.GetIslandIdAt(pos);
        islandCenter = new Vector2(Mathf.Round(pos.x), Mathf.Round(pos.y));
        localIslandId = islandId >= 0 ? $"island_{islandId}" : $"island_{islandCenter.x}_{islandCenter.y}";
    }

    // ── Resource Management (Synced with global ResourceManager for local player) ──

    public int GetStoredAmount(string resourceId)
    {
        if (isLocal && ResourceManager.Instance != null)
            return Player_UI.Instance != null ? Player_UI.Instance.GetResource(resourceId) : 0;
        return storedResources.TryGetValue(resourceId, out int amount) ? amount : 0;
    }

    public bool HasResource(string resourceId, int amount) => GetStoredAmount(resourceId) >= amount;

    public int GetTotalStoredCount()
    {
        int total = 0;
        foreach (var kvp in storedResources) total += kvp.Value;
        return total;
    }

    public int GetFreeStorageSpace() => Mathf.Max(0, storageCapacity - GetTotalStoredCount());
    public bool CanStoreMore() => true;

    public bool ReceiveResource(string resourceId, int amount)
    {
        if (amount <= 0) return false;
        if (isLocal && ResourceManager.Instance != null)
        {
            ResourceManager.Instance.AddResource(resourceId, amount);
            OnResourcesChanged?.Invoke();
            return true;
        }
        storedResources[resourceId] = GetStoredAmount(resourceId) + amount;
        OnResourcesChanged?.Invoke();
        return true;
    }

    public bool SpendResource(string resourceId, int amount)
    {
        if (!HasResource(resourceId, amount)) return false;
        if (isLocal && ResourceManager.Instance != null)
        {
            ResourceManager.Instance.SpendResource(resourceId, amount);
            OnResourcesChanged?.Invoke();
            return true;
        }
        int next = GetStoredAmount(resourceId) - amount;
        if (next <= 0) storedResources.Remove(resourceId);
        else storedResources[resourceId] = next;
        OnResourcesChanged?.Invoke();
        return true;
    }

    public Dictionary<string, int> GetAllResources() => new Dictionary<string, int>(storedResources);
    public List<string> GetResourceIds() => new List<string>(storedResources.Keys);

    public void SetResource(string resourceId, int amount)
    {
        if (amount <= 0) storedResources.Remove(resourceId);
        else storedResources[resourceId] = amount;
        OnResourcesChanged?.Invoke();
    }

    // ── Health & Capture (Delegated to BuildingInstance) ─────────────────────

    public int GetHealth() => buildingInstance != null ? buildingInstance.currentHP : currentHealth;
    public int GetMaxHealth() => buildingInstance != null ? buildingInstance.maxHP : maxHealth;
    public float GetHealthPercent() => GetMaxHealth() > 0 ? (float)GetHealth() / GetMaxHealth() : 0f;

    public void TakeDamage(int damage, int attackingPlayerId = -1)
    {
        if (buildingInstance != null)
        {
            buildingInstance.TakeDamage(damage, attackingPlayerId);
            currentHealth = buildingInstance.currentHP;
            maxHealth = buildingInstance.maxHP;
            OnHealthChanged?.Invoke(this);
            return;
        }

        if (damage <= 0) return;
        currentHealth = Mathf.Max(0, currentHealth - damage);
        capturingPlayerId = attackingPlayerId;
        OnHealthChanged?.Invoke(this);
        if (currentHealth <= 0) Capture(attackingPlayerId);
    }

    public void Heal(int amount)
    {
        if (buildingInstance != null)
        {
            buildingInstance.currentHP = Mathf.Min(buildingInstance.maxHP, buildingInstance.currentHP + amount);
            buildingInstance.UpdateHealthBar();
            currentHealth = buildingInstance.currentHP;
        }
        else
        {
            currentHealth = Mathf.Min(maxHealth, currentHealth + amount);
        }
        OnHealthChanged?.Invoke(this);
    }

    public void Repair(int amount) => Heal(amount);

    public void Capture(int newOwnerPlayerId)
    {
        ownerActorNumber = newOwnerPlayerId;
        isLocal = newOwnerPlayerId == NetEvents.LocalActorNumber;
        WarehouseManager.Instance?.TransferWarehouseOwnership(this, newOwnerPlayerId);
        OnCaptured?.Invoke(this);
    }

    public void SetOwner(bool local, int newOwnerActor = -1)
    {
        if (newOwnerActor > 0) ownerActorNumber = newOwnerActor;
        isLocal = local;
        WarehouseManager.Instance?.TransferWarehouseOwnership(this, ownerActorNumber);
    }

    public bool LoadShip(Ship ship, string resourceId, int amount)
    {
        if (ship == null || !isLocal || amount <= 0) return false;
        int available = GetStoredAmount(resourceId);
        int toLoad = Mathf.Min(amount, available, ship.GetFreeCargoSpaceFor(resourceId));
        if (toLoad <= 0) return false;

        int actuallyLoaded = ship.LoadMaterialUpTo(resourceId, toLoad);
        if (actuallyLoaded <= 0) return false;
        SpendResource(resourceId, actuallyLoaded);
        return true;
    }

    public void UnloadShip(Ship ship)
    {
        if (ship == null || !isLocal) return;
        ship.UnloadToWarehouse(this);
    }

    public bool IsOnLocalIsland() => isLocal;
    public Vector2 GetPosition() => transform.position;
    public string GetDisplayName() => isLocal ? (isMainWarehouse ? "Mein Hauptlager" : "Mein Lagerhaus") : "Feindliches Lager";
}
