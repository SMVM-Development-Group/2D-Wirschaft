using UnityEngine;
using Photon.Pun;

public class ResourceManager : MonoBehaviour
{
    public static ResourceManager Instance;

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    public void InitializeResources(IslandType type)
    {
        if (Player_UI.Instance == null) return;

        var settings = (PhotonNetwork.InRoom && PhotonNetwork.CurrentRoom != null)
            ? PhotonNetwork.CurrentRoom.CustomProperties
            : null;

        int startGold = 500;
        if (settings != null && settings.TryGetValue(LobbySettingsKeys.StartGold, out object goldObj) && goldObj != null)
            startGold = Mathf.Max(0, System.Convert.ToInt32(goldObj));

        bool debugMode = settings != null &&
                         settings.TryGetValue(LobbySettingsKeys.DebugMode, out object debugVal) &&
                         debugVal is bool b && b;

        if (debugMode)
        {
            Player_UI.Instance.SetResource("holz", 999);
            Player_UI.Instance.SetResource("stein", 999);
            Player_UI.Instance.SetResource("eisen", 999);
            Player_UI.Instance.SetResource("gold", Mathf.Max(999, startGold));
            Player_UI.Instance.SetResource("weizen", 999);
            Player_UI.Instance.SetResource("fleisch", 999);
            Player_UI.Instance.SetResource("wüstenfrucht", 999);
            return;
        }

        // Biome flavor ratios scaled coherently by the Lobby "Startvorräte" (StartTimber) setting!
        int baseWood = 25, baseStone = 18, baseWheat = 30;
        switch (type)
        {
            case IslandType.Plains: baseWood = 28; baseStone = 18; baseWheat = 35; break;
            case IslandType.Desert: baseWood = 24; baseStone = 20; baseWheat = 26; break;
            case IslandType.Jungle: baseWood = 40; baseStone = 14; baseWheat = 26; break;
            case IslandType.Stone:  baseWood = 20; baseStone = 38; baseWheat = 24; break;
        }

        float supplyScale = 1f;
        int wood = baseWood;
        if (settings != null && settings.TryGetValue(LobbySettingsKeys.StartTimber, out object timberObj) && timberObj != null)
        {
            int chosen = Mathf.Clamp(System.Convert.ToInt32(timberObj), 25, 500);
            supplyScale = chosen / 50f;
            wood = Mathf.Max(chosen, Mathf.RoundToInt(baseWood * supplyScale * 0.65f));
        }

        Player_UI.Instance.SetResource("holz", wood);
        Player_UI.Instance.SetResource("stein", Mathf.Max(15, Mathf.RoundToInt(baseStone * supplyScale)));
        Player_UI.Instance.SetResource("weizen", Mathf.Max(25, Mathf.RoundToInt(baseWheat * supplyScale)));
        Player_UI.Instance.SetResource("eisen", Mathf.Max(5, Mathf.RoundToInt(6 * supplyScale)));
        Player_UI.Instance.SetResource("gold", startGold);
        Player_UI.Instance.SetResource("fleisch", Mathf.Max(10, Mathf.RoundToInt(10 * supplyScale)));
        Player_UI.Instance.SetResource("wüstenfrucht", Mathf.Max(10, Mathf.RoundToInt(10 * supplyScale)));
    }

    public bool CanAfford(int wood, int stone, int iron, int gold)
    {
        if (Player_UI.Instance == null) return false;
        return Player_UI.Instance.GetResource("holz") >= wood &&
               Player_UI.Instance.GetResource("stein") >= stone &&
               Player_UI.Instance.GetResource("eisen") >= iron &&
               Player_UI.Instance.GetResource("gold") >= gold;
    }

    public void SpendResources(int wood, int stone, int iron, int gold)
    {
        if (Player_UI.Instance == null) return;
        if (wood > 0)  Player_UI.Instance.AddResource("holz", -wood);
        if (stone > 0) Player_UI.Instance.AddResource("stein", -stone);
        if (iron > 0)  Player_UI.Instance.AddResource("eisen", -iron);
        if (gold > 0)  Player_UI.Instance.AddResource("gold", -gold);
    }

    public void AddResource(string id, int amount)
    {
        if (Player_UI.Instance == null || string.IsNullOrEmpty(id)) return;
        Player_UI.Instance.AddResource(id, amount);
    }

    public bool HasResource(string id, int amount)
    {
        if (string.IsNullOrEmpty(id)) return true;
        if (Player_UI.Instance == null) return false;
        return Player_UI.Instance.GetResource(id) >= amount;
    }

    public void SpendResource(string id, int amount)
    {
        if (Player_UI.Instance == null || string.IsNullOrEmpty(id) || amount <= 0) return;
        Player_UI.Instance.AddResource(id, -amount);
    }
}
