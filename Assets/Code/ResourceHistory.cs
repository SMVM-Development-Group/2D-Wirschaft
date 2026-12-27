using UnityEngine;
using System.Collections.Generic;

[System.Serializable]
public class HistoryData
{
    public List<float> popHistory = new List<float>();
    public List<float> moodHistory = new List<float>();
    public List<float> soldierHistory = new List<float>();
    public List<float> woodIncomeHistory = new List<float>();
    public List<float> stoneIncomeHistory = new List<float>();
    public List<float> ironIncomeHistory = new List<float>();
    public List<float> goldIncomeHistory = new List<float>();
    public List<float> wheatIncomeHistory = new List<float>();
    public List<float> meatIncomeHistory = new List<float>();
    public List<float> fruitIncomeHistory = new List<float>();
}

public class ResourceHistory : MonoBehaviour
{
    public static ResourceHistory Instance;

    public HistoryData data = new HistoryData();
    private const int MaxDataPoints = 60;
    private float recordTimer = 0f;
    private const float RecordInterval = 5f;
    private bool initialSampleRecorded;

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        if (Voyage.Loading) return;
        if (!initialSampleRecorded)
        {
            if (IslandManager.Instance != null && IslandManager.Instance.IsGenerated)
            {
                initialSampleRecorded = true;
                RecordData();
            }
            return;
        }

        recordTimer += Time.deltaTime;
        if (recordTimer >= RecordInterval)
        {
            recordTimer = 0f;
            RecordData();
        }
    }

    public void RecordData()
    {
        if (Player_UI.Instance == null) return;

        AddPoint(data.popHistory, Player_UI.Instance.GetResource("bevolkerung"));
        AddPoint(data.moodHistory, VillagerManager.Instance != null ? VillagerManager.Instance.globalMood : 65f);
        AddPoint(data.soldierHistory, Player_UI.Instance.GetResource("soldaten"));

        AddPoint(data.woodIncomeHistory, GetNetRate("holz"));
        AddPoint(data.stoneIncomeHistory, GetNetRate("stein"));
        AddPoint(data.ironIncomeHistory, GetNetRate("eisen"));
        AddPoint(data.goldIncomeHistory, GetNetRate("gold"));
        AddPoint(data.wheatIncomeHistory, GetNetRate("weizen"));
        AddPoint(data.meatIncomeHistory, GetNetRate("fleisch"));
        AddPoint(data.fruitIncomeHistory, GetNetRate("wüstenfrucht"));
    }

    private float GetNetRate(string id)
    {
        Player_UI.Instance.CalculateResourceRates(id, out float prod, out float cons, null);
        return prod - cons;
    }

    private static void AddPoint(List<float> list, float val)
    {
        list.Add(val);
        if (list.Count > MaxDataPoints) list.RemoveAt(0);
    }
}
