using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Sleek Collapsible Top-Left Imperial Milestone Tracker ("REICHS-AUFTRÄGE"):
/// - Gives players clear escalating goals from Minute 0 to Endgame Victory with instant resource rewards!
/// - Docks cleanly at Top-Left (16, -74) mirroring ClockPanel on Top-Right, collapsible to a slim header bar.
/// </summary>
public class ImperialQuestTracker : MonoBehaviour
{
    public static ImperialQuestTracker Instance { get; private set; }

    private int currentStage;
    private bool collapsed;
    private float checkTimer;

    private RectTransform panelRT;
    private GameObject bodyGO;
    private TextMeshProUGUI titleTxt;
    private TextMeshProUGUI descTxt;
    private TextMeshProUGUI rewardTxt;
    private TextMeshProUGUI collapseBtnTxt;
    private Image progressFill;

    private const int TotalStages = 7;

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        BuildUI();
    }

    internal void CaptureLocalState(LocalSave.Snapshot s) { s.questStage=currentStage; s.questCollapsed=collapsed; }
    internal void RestoreLocalState(LocalSave.Snapshot s) { currentStage=Mathf.Clamp(s.questStage,0,TotalStages); if(collapsed!=s.questCollapsed)ToggleCollapse(); }
    private void Update()
    {
        if (Voyage.Loading) return;
        if (panelRT == null) BuildUI();
        if (panelRT == null) return;

        checkTimer -= Time.unscaledDeltaTime;
        if (checkTimer > 0f) return;
        checkTimer = 0.6f;

        EvaluateCurrentStage();
    }

    private void EvaluateCurrentStage()
    {
        if (currentStage >= TotalStages)
        {
            UpdateDisplay("INSELKAISER", "Alle Meilensteine erfüllt! Erobere das Archipel!", "Ruhm & Ehre", 1f);
            return;
        }

        switch (currentStage)
        {
            case 0:
            {
                int prodCount = CountLocalProductionBuildings();
                UpdateDisplay("1/7 · INSEL-PIONIER", $"Baue 3 Produktionsgebäude ({prodCount}/3)", "Belohnung: +40 Holz, +25 Stein", prodCount / 3f);
                if (prodCount >= 3) CompleteStage("Insel-Pionier abgeschlossen! +40 Holz, +25 Stein", () =>
                {
                    ResourceManager.Instance?.AddResource("holz", 40);
                    ResourceManager.Instance?.AddResource("stein", 25);
                });
                break;
            }
            case 1:
            {
                int pop = Player_UI.Instance != null ? Player_UI.Instance.GetResource("bevolkerung") : 0;
                UpdateDisplay("2/7 · WACHSENDE SIEDLUNG", $"Erreiche 14 Bewohner ({pop}/14)", "Belohnung: +65 Gold, +25 Weizen", pop / 14f);
                if (pop >= 14) CompleteStage("Siedlung blüht auf! +65 Gold, +25 Weizen", () =>
                {
                    ResourceManager.Instance?.AddResource("gold", 65);
                    ResourceManager.Instance?.AddResource("weizen", 25);
                });
                break;
            }
            case 2:
            {
                int unlocked = CountUnlockedWeaponPaths();
                UpdateDisplay("3/7 · WAFFENSCHMIEDE", $"Erforsche 1 Waffen-Pfad ({unlocked}/1)", "Belohnung: +35 Eisen, +55 Gold", unlocked);
                if (unlocked >= 1) CompleteStage("Kriegsschmiede eingeweiht! +35 Eisen, +55 Gold", () =>
                {
                    ResourceManager.Instance?.AddResource("eisen", 35);
                    ResourceManager.Instance?.AddResource("gold", 55);
                });
                break;
            }
            case 3:
            {
                int ships = CountLocalShips();
                int treasures = OceanTreasureSystem.TreasuresClaimedByLocal;
                float prog = (Mathf.Min(1, ships) + Mathf.Min(1, treasures)) * 0.5f;
                UpdateDisplay("4/7 · SCHATZSUCHER", $"Schiff ({Mathf.Min(1, ships)}/1) & Meeresschatz ({Mathf.Min(1, treasures)}/1)", "Belohnung: +95 Gold, +30 Eisen", prog);
                if (ships >= 1 && treasures >= 1) CompleteStage("Herr der Meere! +95 Gold, +30 Eisen", () =>
                {
                    ResourceManager.Instance?.AddResource("gold", 95);
                    ResourceManager.Instance?.AddResource("eisen", 30);
                });
                break;
            }
            case 4:
            {
                int wh = WarehouseManager.Instance != null ? WarehouseManager.Instance.GetLocalWarehouseCount() : 1;
                UpdateDisplay("5/7 · KOLONIALMACHT", $"Besiedle eine 2. Insel ({wh}/2 Lager)", "Belohnung: +120 Gold, +40 Eisen", Mathf.Clamp01((wh - 1f) / 1f));
                if (wh >= 2) CompleteStage("Kolonie gegründet! +120 Gold, +40 Eisen, +30 Holz", () =>
                {
                    ResourceManager.Instance?.AddResource("gold", 120);
                    ResourceManager.Instance?.AddResource("eisen", 40);
                    ResourceManager.Instance?.AddResource("holz", 30);
                });
                break;
            }
            case 5:
            {
                int maxTier = GetHighestUnlockedWeaponTier();
                UpdateDisplay("6/7 · MEISTERSCHMIED", $"Upgrade eine Waffe auf Stufe III ({maxTier}/3)", "Belohnung: +150 Gold, +15% Stimmung", maxTier / 3f);
                if (maxTier >= 3) CompleteStage("Legendäre Stufe-III-Waffe! +150 Gold, +15% Stimmung", () =>
                {
                    ResourceManager.Instance?.AddResource("gold", 150);
                    if (Player_UI.Instance != null)
                        Player_UI.Instance.SetResource("stimmung", Mathf.Min(100, Player_UI.Instance.GetResource("stimmung") + 15));
                });
                break;
            }
            case 6:
            {
                int enemyWh = CountEnemyWarehouses();
                string txt = enemyWh > 0 ? $"Zerstöre alle feindlichen Inseln ({enemyWh} übrig)" : "Sieg zum Greifen nah!";
                UpdateDisplay("7/7 · INSELKAISER", txt, "Finales Ziel: Gesamtsieg!", enemyWh == 0 ? 1f : 0.25f);
                if (GameManager.Instance != null && GameManager.Instance.IsMatchEnded)
                {
                    currentStage = TotalStages;
                }
                break;
            }
        }
    }

    private void CompleteStage(string toast, System.Action grantReward)
    {
        currentStage++;
        grantReward?.Invoke();
        NotificationManager.Instance?.Notify("quest_done_" + currentStage, toast, 4f, NotificationType.Success);
        AudioManager.Instance?.PlayCompleteSound(Vector3.zero);
    }

    private void UpdateDisplay(string title, string desc, string reward, float progress)
    {
        if (titleTxt != null) titleTxt.text = title;
        if (descTxt != null) descTxt.text = desc;
        if (rewardTxt != null) rewardTxt.text = reward;
        if (progressFill != null) progressFill.fillAmount = Mathf.Clamp01(progress);
    }

    private static int CountLocalProductionBuildings()
    {
        int c = 0;
        for (int i = 0; i < BuildingInstance.AllBuildings.Count; i++)
        {
            var b = BuildingInstance.AllBuildings[i];
            if (b != null && b.isLocal && b.IsConstructed() && !b.IsHouse && !b.isPreBuiltLodging && b.data != null &&
                !string.IsNullOrEmpty(b.data.productionResourceId) && b.data.productionAmount > 0)
                c++;
        }
        return c;
    }

    private static int CountUnlockedWeaponPaths()
    {
        int c = 0;
        SoldierType[] types = { SoldierType.Spear, SoldierType.Shield, SoldierType.Sword, SoldierType.Bow };
        for (int i = 0; i < types.Length; i++)
            if (WeaponUpgradeSystem.GetCommittedMod(types[i]) != WeaponMod.None) c++;
        return c;
    }

    private static int GetHighestUnlockedWeaponTier()
    {
        int best = 0;
        SoldierType[] types = { SoldierType.Spear, SoldierType.Shield, SoldierType.Sword, SoldierType.Bow };
        for (int i = 0; i < types.Length; i++)
        {
            var m = WeaponUpgradeSystem.GetCommittedMod(types[i]);
            if (m != WeaponMod.None) best = Mathf.Max(best, WeaponUpgradeSystem.GetLevel(m));
        }
        return best;
    }

    private static int CountLocalShips()
    {
        int c = 0;
        for (int i = 0; i < Ship.ActiveShips.Count; i++)
            if (Ship.ActiveShips[i] != null && Ship.ActiveShips[i].isLocal && Ship.ActiveShips[i].IsConstructed()) c++;
        return c;
    }

    private static int CountEnemyWarehouses()
    {
        if (WarehouseManager.Instance == null) return 0;
        int c = 0;
        foreach (var w in WarehouseManager.Instance.GetAllWarehouses())
            if (w != null && !w.isLocal) c++;
        return c;
    }

    private void ToggleCollapse()
    {
        collapsed = !collapsed;
        if (bodyGO != null) bodyGO.SetActive(!collapsed);
        if (collapseBtnTxt != null) collapseBtnTxt.text = collapsed ? "+" : "-";
        if (panelRT != null) panelRT.sizeDelta = new Vector2(264f, collapsed ? 30f : 96f);
    }

    private void BuildUI()
    {
        if (panelRT != null || Player_UI.Instance == null || Player_UI.Instance.LayerHUD == null) return;

        panelRT = UITheme.CreateRect("ImperialQuestTracker", Player_UI.Instance.LayerHUD);
        panelRT.anchorMin = new Vector2(0f, 1f);
        panelRT.anchorMax = new Vector2(0f, 1f);
        panelRT.pivot = new Vector2(0f, 1f);
        panelRT.anchoredPosition = new Vector2(16f, -74f);
        panelRT.sizeDelta = new Vector2(264f, 96f);
        UITheme.ApplyPanelStyle(panelRT.gameObject, UITheme.PanelBg, UITheme.BorderGoldSoft, true);

        VerticalLayoutGroup vlg = panelRT.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(10, 10, 5, 7);
        vlg.spacing = 4f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        // Header Row
        RectTransform hdr = UITheme.CreateRect("Header", panelRT);
        hdr.gameObject.AddComponent<LayoutElement>().preferredHeight = 20f;
        HorizontalLayoutGroup hhlg = hdr.gameObject.AddComponent<HorizontalLayoutGroup>();
        hhlg.spacing = 6f;
        hhlg.childAlignment = TextAnchor.MiddleLeft;
        hhlg.childControlWidth = true;
        hhlg.childControlHeight = true;
        hhlg.childForceExpandWidth = false;

        titleTxt = UITheme.CreateText(hdr, "Title", "1/7 · INSEL-PIONIER", 11.5f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        var tle = titleTxt.gameObject.AddComponent<LayoutElement>();
        tle.minWidth = 0f; tle.preferredWidth = 0f; tle.flexibleWidth = 1f;
        titleTxt.enableAutoSizing = true; titleTxt.fontSizeMin = 9f; titleTxt.fontSizeMax = 11.5f;
        titleTxt.textWrappingMode = TextWrappingModes.NoWrap;

        Button colBtn = UITheme.CreateButton(hdr, "CollapseBtn", "-", UITheme.ButtonNeutral, UITheme.BorderSubtle, 11f, ToggleCollapse);
        var cle = colBtn.gameObject.AddComponent<LayoutElement>();
        cle.minWidth = 22f; cle.preferredWidth = 22f; cle.preferredHeight = 18f;
        collapseBtnTxt = colBtn.GetComponentInChildren<TextMeshProUGUI>();

        // Body
        RectTransform body = UITheme.CreateRect("Body", panelRT);
        bodyGO = body.gameObject;
        VerticalLayoutGroup bvlg = bodyGO.AddComponent<VerticalLayoutGroup>();
        bvlg.spacing = 3f;
        bvlg.childControlWidth = true;
        bvlg.childControlHeight = true;
        bvlg.childForceExpandWidth = true;
        bvlg.childForceExpandHeight = false;

        descTxt = UITheme.CreateText(body, "Desc", "Baue 3 Produktionsgebäude (0/3)", 12f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft);
        descTxt.gameObject.AddComponent<LayoutElement>().preferredHeight = 18f;
        descTxt.enableAutoSizing = true; descTxt.fontSizeMin = 9.5f; descTxt.fontSizeMax = 12f;
        descTxt.textWrappingMode = TextWrappingModes.NoWrap;

        // Sleek progress bar
        RectTransform barBg = UITheme.CreateRect("ProgBg", body);
        barBg.gameObject.AddComponent<LayoutElement>().preferredHeight = 7f;
        Image bImg = barBg.gameObject.AddComponent<Image>();
        bImg.sprite = UITheme.RoundedSmallSprite;
        bImg.type = Image.Type.Sliced;
        bImg.color = UITheme.PanelBgDeep;

        RectTransform fillRT = UITheme.CreateRect("Fill", barBg);
        fillRT.anchorMin = Vector2.zero; fillRT.anchorMax = Vector2.one;
        fillRT.offsetMin = Vector2.zero; fillRT.offsetMax = Vector2.zero;
        progressFill = fillRT.gameObject.AddComponent<Image>();
        progressFill.sprite = UITheme.GlossyBarSprite;
        progressFill.type = Image.Type.Filled;
        progressFill.fillMethod = Image.FillMethod.Horizontal;
        progressFill.color = UITheme.AccentGold;

        rewardTxt = UITheme.CreateText(body, "Reward", "Belohnung: +40 Holz, +25 Stein", 10.5f, UITheme.TextPositive, TextAlignmentOptions.MidlineLeft);
        rewardTxt.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;
        rewardTxt.enableAutoSizing = true; rewardTxt.fontSizeMin = 8.5f; rewardTxt.fontSizeMax = 10.5f;
        rewardTxt.textWrappingMode = TextWrappingModes.NoWrap;
    }
}
