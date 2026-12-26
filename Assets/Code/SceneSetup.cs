using UnityEngine;

/// <summary>
/// Guarantees that every core gameplay manager exists in GameScene on Awake().
/// Unified list matching GameManager so no manager is ever missing or duplicated.
/// </summary>
public class SceneSetup : MonoBehaviour
{
    private void Awake()
    {
        EnsureManager<GridManager>("GridManager");
        EnsureManager<IslandManager>("IslandManager");
        EnsureManager<BuildingManager>("BuildingManager");
        EnsureManager<ResourceManager>("ResourceManager");
        EnsureManager<PlacementManager>("PlacementManager");
        EnsureManager<FogProjector>("FogProjector");
        EnsureManager<SelectionManager>("SelectionManager");
        EnsureManager<VillagerManager>("VillagerManager");
        EnsureManager<NotificationManager>("NotificationManager");
        EnsureManager<AudioManager>("AudioManager");
        EnsureManager<WarehouseManager>("WarehouseManager");
        EnsureManager<DayNightManager>("DayNightManager");
        EnsureManager<TradingManager>("TradingManager");
        EnsureManager<TradingUI>("TradingUI");
        EnsureManager<BuildingInfoPanel>("BuildingInfoPanel");
        EnsureManager<ShipCargoUI>("ShipCargoUI");
        EnsureManager<ShipSailingMode>("ShipSailingMode");
    }

    private static T EnsureManager<T>(string name) where T : MonoBehaviour
    {
        T instance = FindAnyObjectByType<T>();
        if (instance == null)
        {
            GameObject obj = new GameObject(name);
            instance = obj.AddComponent<T>();
        }
        return instance;
    }
}
