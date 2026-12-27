using UnityEngine;
using Photon.Pun;

public class ResourceManager : MonoBehaviour
{
    public static ResourceManager Instance;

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

    public void InitializeResources(IslandType type)
    {
        if (Player_UI.Instance == null) return;

        bool debugMode = false;
        if (PhotonNetwork.InRoom &&
            PhotonNetwork.CurrentRoom != null &&
            PhotonNetwork.CurrentRoom.CustomProperties.TryGetValue(LobbySettingsKeys.DebugMode, out object debugVal) &&
            debugVal is bool b)
        {
            debugMode = b;
        }

        if (debugMode)
        {
            Player_UI.Instance.SetResource("holz", 999);
            Player_UI.Instance.SetResource("stein", 999);
            Player_UI.Instance.SetResource("eisen", 999);
            Player_UI.Instance.SetResource("gold", 999);
            Player_UI.Instance.SetResource("weizen", 999);
            Player_UI.Instance.SetResource("fleisch", 999);
            Player_UI.Instance.SetResource("wüstenfrucht", 999);
            return;
        }

        int wood = 25;
        int stone = 15;
        int wheat = 25;

        switch (type)
        {
            case IslandType.Plains: wood = 25; stone = 15; wheat = 30; break;
            case IslandType.Desert: wood = 20; stone = 15; wheat = 20; break;
            case IslandType.Jungle: wood = 40; stone = 10; wheat = 20; break;
            case IslandType.Stone:  wood = 15; stone = 35; wheat = 20; break;
        }

        var settings = PhotonNetwork.CurrentRoom?.CustomProperties;
        Player_UI.Instance.SetResource("holz", settings?["Timber"] is int timber ? timber : wood);
        Player_UI.Instance.SetResource("stein", stone);
        Player_UI.Instance.SetResource("weizen", wheat);
        Player_UI.Instance.SetResource("eisen", 5);
        Player_UI.Instance.SetResource("gold", settings?["Gold"] is int gold ? gold : 10);
        Player_UI.Instance.SetResource("fleisch", 10);
        Player_UI.Instance.SetResource("wüstenfrucht", 10);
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
