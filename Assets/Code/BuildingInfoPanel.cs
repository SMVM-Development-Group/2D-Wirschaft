using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using TMPro;

/// <summary>
/// Overhauled Right-Docked Building & House Inspector Panel.
/// Improvements:
/// - Clean UITheme styling with ZERO missing-glyph emoji squares!
/// - Live HP Bar + 1-click Repair button when damaged
/// - Live Construction Progress bar while building
/// - Rich House Section: Beds occupied/reserved, Comfort rating, Growth progress & status,
///   House Upgrade button (Tier 1 -> 2 -> 3 with costs & bonuses!), Builder Hut toggle!
/// - Working Production Pause & Schedule controls
/// - Polished Barracks Section: Material Tier pills (with power multipliers), 4 Unit order cards
///   with Rock-Paper-Scissors counter hints, Auto-Recruit toggle, and clickable Queue cancel!
/// - 2-click Demolish safety confirmation (hidden on Hauptlager)
/// - Auto-hides immediately if the selected building is destroyed!
/// </summary>
public class BuildingInfoPanel : MonoBehaviour
{
    public static BuildingInfoPanel Instance;

    private BuildingInstance currentBuilding;
    private RectTransform panelRoot;
    private float currentPosX;
    private float targetPosX;
    private bool isOpen;
    private bool pendingDemolishConfirm;
    private float refreshTimer;

    private const float PanelWidth = 400f;
    private const float HiddenPosX = 430f;
    private const float VisiblePosX = -16f;

    // Header & Core
    private TextMeshProUGUI txtName;
    private TextMeshProUGUI txtSubtitle;
    private Image hpFill;
    private TextMeshProUGUI txtHP;
    private Button btnRepair;
    private TextMeshProUGUI txtRepairLabel;

    // Progress Bar (Construction / Production / House Growth)
    private GameObject progressRowGO;
    private Image progressFill;
    private TextMeshProUGUI txtProgressLabel;

    // Stats block
    private TextMeshProUGUI txtStatsBody;

    // House Controls
    private GameObject houseSectionGO;
    private Button btnUpgradeHouse;
    private TextMeshProUGUI txtUpgradeHouse;
    private Button btnToggleHutType;
    private TextMeshProUGUI txtToggleHutType;

    // Production Controls
    private GameObject productionSectionGO;
    private Button btnSchedule;
    private TextMeshProUGUI txtSchedule;

    // Barracks Controls
    private GameObject barracksSectionGO;
    private Button[] matButtons;
    private Button[] orderButtons;
    private Button btnAutoRecruit;
    private TextMeshProUGUI txtAutoRecruit;
    private TextMeshProUGUI txtQueueStatus;
    private Button btnCancelQueue;

    // Footer Controls
    private Button btnPause;
    private TextMeshProUGUI txtPause;
    private Button btnDemolish;
    private TextMeshProUGUI txtDemolish;

    public bool IsVisible => isOpen;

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

    private void Start()
    {
        EnsureUI();
    }

    public void Show(BuildingInstance building)
    {
        if (building == null) return;
        EnsureUI();
        if (panelRoot == null) return;

        // Hide previous tower range ring
        SetTowerRangeVisible(currentBuilding, false);

        currentBuilding = building;
        pendingDemolishConfirm = false;
        isOpen = true;
        targetPosX = VisiblePosX;
        panelRoot.gameObject.SetActive(true);

        SetTowerRangeVisible(currentBuilding, true);
        RefreshAll();
    }

    public void Hide()
    {
        SetTowerRangeVisible(currentBuilding, false);
        currentBuilding = null;
        pendingDemolishConfirm = false;
        isOpen = false;
        targetPosX = HiddenPosX;
    }

    public void NotifyBuildingDestroyed(BuildingInstance b)
    {
        if (currentBuilding == b) Hide();
    }

    private void SetTowerRangeVisible(BuildingInstance b, bool visible)
    {
        if (b == null) return;
        DefenseTower dt = b.GetComponent<DefenseTower>();
        if (dt != null) dt.SetRangeVisible(visible);
    }

    private void Update()
    {
        if (Voyage.Loading) return;
        if (panelRoot == null) return;

        if (isOpen && currentBuilding == null)
        {
            Hide();
        }

        // Smooth slide animation using unscaledDeltaTime
        if (panelRoot.gameObject.activeSelf)
        {
            currentPosX = Mathf.Lerp(currentPosX, targetPosX, Mathf.Min(1f, Time.unscaledDeltaTime * 15f));
            panelRoot.anchoredPosition = new Vector2(currentPosX, -82f);

            if (!isOpen && Mathf.Abs(currentPosX - HiddenPosX) < 4f)
            {
                currentPosX = HiddenPosX;
                panelRoot.anchoredPosition = new Vector2(currentPosX, -82f);
                panelRoot.gameObject.SetActive(false);
                return;
            }
        }

        if (!isOpen || currentBuilding == null) return;

        // Escape closes panel if no fullscreen modal is open
        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame &&
            !UITheme.IsTypingInInputField() &&
            (Player_UI.Instance == null || !Player_UI.Instance.IsBlockingModalOpen))
        {
            Hide();
            return;
        }

        refreshTimer += Time.unscaledDeltaTime;
        if (refreshTimer >= 0.2f)
        {
            refreshTimer = 0f;
            RefreshAll();
        }
    }

    // ── UI Construction ──────────────────────────────────────────────────────

    private void EnsureUI()
    {
        if (panelRoot != null) return;

        Transform parent = Player_UI.Instance != null ? Player_UI.Instance.LayerSidePanels : null;
        if (parent == null)
        {
            Canvas canvas = FindAnyObjectByType<Canvas>();
            if (canvas == null) return;
            parent = canvas.transform;
        }

        panelRoot = UITheme.CreateRect("BuildingInfoPanel", parent);
        panelRoot.anchorMin = new Vector2(1f, 1f);
        panelRoot.anchorMax = new Vector2(1f, 1f);
        panelRoot.pivot = new Vector2(1f, 1f);
        panelRoot.sizeDelta = new Vector2(PanelWidth, 720f);
        currentPosX = HiddenPosX;
        targetPosX = HiddenPosX;
        panelRoot.anchoredPosition = new Vector2(currentPosX, -82f);

        Image bg = UITheme.ApplyPanelStyle(panelRoot.gameObject, UITheme.PanelBg, UITheme.BorderGold);
        bg.raycastTarget = true;

        // Scrollable inner container so even Barracks never clips on smaller screens!
        RectTransform scrollRT = UITheme.CreateRect("Scroll", panelRoot);
        scrollRT.anchorMin = Vector2.zero;
        scrollRT.anchorMax = Vector2.one;
        scrollRT.offsetMin = new Vector2(0f, 10f);
        scrollRT.offsetMax = new Vector2(0f, -10f);
        scrollRT.gameObject.AddComponent<RectMask2D>();

        ScrollRect sr = scrollRT.gameObject.AddComponent<ScrollRect>();
        UITheme.ConfigureScrollRect(sr);

        RectTransform content = UITheme.CreateRect("Content", scrollRT);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.anchoredPosition = Vector2.zero;
        content.sizeDelta = Vector2.zero;

        VerticalLayoutGroup vlg = content.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(18, 18, 12, 16);
        vlg.spacing = 10f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        sr.viewport = scrollRT;
        sr.content = content;

        // 1. Header Row
        RectTransform hdrRow = UITheme.CreateRect("HeaderRow", content);
        hdrRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 46f;
        HorizontalLayoutGroup hhlg = hdrRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        hhlg.spacing = 8f;
        hhlg.childControlWidth = true;
        hhlg.childControlHeight = true;

        RectTransform titleCol = UITheme.CreateRect("TitleCol", hdrRow);
        titleCol.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
        VerticalLayoutGroup tvlg = titleCol.gameObject.AddComponent<VerticalLayoutGroup>();
        tvlg.childControlWidth = true;
        tvlg.childControlHeight = true;

        txtName = UITheme.CreateText(titleCol, "Name", "Gebäude", 20f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        txtSubtitle = UITheme.CreateText(titleCol, "Sub", "Aktiv", 13f, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft);

        Button closeBtn = UITheme.CreateButton(hdrRow, "Close", "X", UITheme.ButtonNeutral, UITheme.BorderSubtle, 15f, Hide);
        closeBtn.gameObject.AddComponent<LayoutElement>().preferredWidth = 34f;

        // 2. HP Bar + Repair Row
        RectTransform hpRow = UITheme.CreateRect("HPRow", content);
        hpRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 28f;
        HorizontalLayoutGroup hphlg = hpRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        hphlg.spacing = 8f;
        hphlg.childControlWidth = true;
        hphlg.childControlHeight = true;

        RectTransform hpBarBg = UITheme.CreateRect("HPBarBG", hpRow);
        hpBarBg.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
        UITheme.ApplyPanelStyle(hpBarBg.gameObject, UITheme.PanelBgDeep, UITheme.BorderSubtle, true);

        RectTransform hpFillRT = UITheme.CreateRect("HPFill", hpBarBg);
        hpFillRT.anchorMin = Vector2.zero;
        hpFillRT.anchorMax = Vector2.one;
        hpFillRT.offsetMin = new Vector2(2f, 2f);
        hpFillRT.offsetMax = new Vector2(-2f, -2f);
        hpFill = hpFillRT.gameObject.AddComponent<Image>();
        hpFill.sprite = UITheme.GlossyBarSprite;
        hpFill.type = Image.Type.Filled;
        hpFill.fillMethod = Image.FillMethod.Horizontal;
        hpFill.color = UITheme.AccentGreen;

        txtHP = UITheme.CreateText(hpBarBg, "HPText", "100 / 100 HP", 12f, UITheme.TextPrimary, TextAlignmentOptions.Center, FontStyles.Bold);
        txtHP.rectTransform.anchorMin = Vector2.zero;
        txtHP.rectTransform.anchorMax = Vector2.one;
        txtHP.rectTransform.offsetMin = Vector2.zero;
        txtHP.rectTransform.offsetMax = Vector2.zero;

        btnRepair = UITheme.CreateButton(hpRow, "RepairBtn", "Reparieren", UITheme.ButtonPrimary, UITheme.BorderGoldSoft, 12f, OnRepairClicked);
        btnRepair.gameObject.AddComponent<LayoutElement>().preferredWidth = 126f;
        txtRepairLabel = btnRepair.GetComponentInChildren<TextMeshProUGUI>();

        // 3. Progress Bar Row
        RectTransform progBox = UITheme.CreateRect("ProgressBox", content);
        progressRowGO = progBox.gameObject;
        progBox.gameObject.AddComponent<LayoutElement>().preferredHeight = 26f;
        UITheme.ApplyPanelStyle(progBox.gameObject, UITheme.PanelBgDeep, UITheme.BorderSubtle, true);

        RectTransform progFillRT = UITheme.CreateRect("ProgFill", progBox);
        progFillRT.anchorMin = Vector2.zero;
        progFillRT.anchorMax = Vector2.one;
        progFillRT.offsetMin = new Vector2(2f, 2f);
        progFillRT.offsetMax = new Vector2(-2f, -2f);
        progressFill = progFillRT.gameObject.AddComponent<Image>();
        progressFill.sprite = UITheme.GlossyBarSprite;
        progressFill.type = Image.Type.Filled;
        progressFill.fillMethod = Image.FillMethod.Horizontal;
        progressFill.color = UITheme.AccentGold;

        txtProgressLabel = UITheme.CreateText(progBox, "ProgText", "Fortschritt: 0%", 12f, UITheme.TextPrimary, TextAlignmentOptions.Center, FontStyles.Bold);
        txtProgressLabel.rectTransform.anchorMin = Vector2.zero;
        txtProgressLabel.rectTransform.anchorMax = Vector2.one;
        txtProgressLabel.rectTransform.offsetMin = Vector2.zero;
        txtProgressLabel.rectTransform.offsetMax = Vector2.zero;

        // 4. Stats Card
        RectTransform statsCard = UITheme.CreateRect("StatsCard", content);
        UITheme.ApplyPanelStyle(statsCard.gameObject, UITheme.CardBg, UITheme.BorderSubtle, true);
        VerticalLayoutGroup svlg = statsCard.gameObject.AddComponent<VerticalLayoutGroup>();
        svlg.padding = new RectOffset(12, 12, 10, 10);
        txtStatsBody = UITheme.CreateText(statsCard, "StatsBody", "", 14f, UITheme.TextPrimary, TextAlignmentOptions.TopLeft);

        // 5. House Section (Upgrade + Hut Type)
        RectTransform houseSec = UITheme.CreateRect("HouseSection", content);
        houseSectionGO = houseSec.gameObject;
        VerticalLayoutGroup hvlg = houseSec.gameObject.AddComponent<VerticalLayoutGroup>();
        hvlg.spacing = 8f;
        hvlg.childControlWidth = true;
        hvlg.childControlHeight = true;
        hvlg.childForceExpandWidth = true;

        btnUpgradeHouse = UITheme.CreateButton(houseSec, "UpgradeHouseBtn", "HAUS AUSBAUEN", UITheme.ButtonGold, UITheme.BorderGold, 14f, OnUpgradeHouseClicked);
        btnUpgradeHouse.gameObject.AddComponent<LayoutElement>().preferredHeight = 42f;
        txtUpgradeHouse = btnUpgradeHouse.GetComponentInChildren<TextMeshProUGUI>();

        btnToggleHutType = UITheme.CreateButton(houseSec, "HutTypeBtn", "Modus: Bewohner-Haus", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 13f, OnToggleHutTypeClicked);
        btnToggleHutType.gameObject.AddComponent<LayoutElement>().preferredHeight = 36f;
        txtToggleHutType = btnToggleHutType.GetComponentInChildren<TextMeshProUGUI>();

        // 6. Production Schedule Section
        RectTransform prodSec = UITheme.CreateRect("ProdSection", content);
        productionSectionGO = prodSec.gameObject;
        VerticalLayoutGroup pvlg = prodSec.gameObject.AddComponent<VerticalLayoutGroup>();
        pvlg.spacing = 6f;
        pvlg.childControlWidth = true;
        pvlg.childControlHeight = true;
        pvlg.childForceExpandWidth = true;

        btnSchedule = UITheme.CreateButton(prodSec, "ScheduleBtn", "Arbeitszeit: Nur tagsüber", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 13f, OnCycleScheduleClicked);
        btnSchedule.gameObject.AddComponent<LayoutElement>().preferredHeight = 36f;
        txtSchedule = btnSchedule.GetComponentInChildren<TextMeshProUGUI>();

        // 7. Barracks Section
        BuildBarracksSection(content);

        UITheme.CreateDivider(content);

        // 8. Footer: Pause + Demolish
        RectTransform footerRow = UITheme.CreateRect("FooterActions", content);
        footerRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 40f;
        HorizontalLayoutGroup fhlg = footerRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        fhlg.spacing = 10f;
        fhlg.childControlWidth = true;
        fhlg.childControlHeight = true;
        fhlg.childForceExpandWidth = true;

        btnPause = UITheme.CreateButton(footerRow, "PauseBtn", "PAUSIEREN", UITheme.AccentAmber, UITheme.BorderGoldSoft, 14f, OnTogglePauseClicked);
        txtPause = btnPause.GetComponentInChildren<TextMeshProUGUI>();

        btnDemolish = UITheme.CreateButton(footerRow, "DemolishBtn", "ABREISSEN", UITheme.ButtonDanger, UITheme.BorderSubtle, 14f, OnDemolishClicked);
        txtDemolish = btnDemolish.GetComponentInChildren<TextMeshProUGUI>();

        panelRoot.gameObject.SetActive(false);
    }

    private void BuildBarracksSection(Transform parent)
    {
        RectTransform bSec = UITheme.CreateRect("BarracksSection", parent);
        barracksSectionGO = bSec.gameObject;
        VerticalLayoutGroup bvlg = bSec.gameObject.AddComponent<VerticalLayoutGroup>();
        bvlg.spacing = 8f;
        bvlg.childControlWidth = true;
        bvlg.childControlHeight = true;
        bvlg.childForceExpandWidth = true;

        UITheme.CreateText(bSec, "MatHdr", "WAFFENMATERIAL (STÄRKE-MULTIPLIKATOR)", 12f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold)
            .gameObject.AddComponent<LayoutElement>().preferredHeight = 18f;

        RectTransform matRow = UITheme.CreateRect("MatRow", bSec);
        matRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 34f;
        HorizontalLayoutGroup mhlg = matRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        mhlg.spacing = 6f;
        mhlg.childControlWidth = true;
        mhlg.childControlHeight = true;
        mhlg.childForceExpandWidth = true;

        string[] matLabels = { "Holz 0.8x", "Stein 1.0x", "Gold 1.25x", "Eisen 1.5x" };
        matButtons = new Button[4];
        for (int i = 0; i < 4; i++)
        {
            int idx = i;
            matButtons[i] = UITheme.CreateButton(matRow, "Mat_" + i, matLabels[i], UITheme.ButtonNeutral, UITheme.BorderSubtle, 11f, () =>
            {
                if (currentBuilding == null) return;
                currentBuilding.selectedResource = (BuildingInstance.BarracksResource)idx;
                RefreshAll();
            });
        }

        UITheme.CreateText(bSec, "RecruitHdr", "SOLDATEN AUSBILDEN (KONTER-SYSTEM)", 12f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold)
            .gameObject.AddComponent<LayoutElement>().preferredHeight = 18f;

        orderButtons = new Button[4];
        SoldierType[] types = { SoldierType.Spear, SoldierType.Shield, SoldierType.Sword, SoldierType.Bow };
        string[] descriptions =
        {
            "Speerkämpfer  |  Kontert Schild (+35%)",
            "Schildträger  |  Tank + Schild, -40% Bogen-Dmg",
            "Schwertkämpfer  |  Kontert Speer & Gebäude (+35%)",
            "Bogenschütze  |  Fernkampf, kontert Schwert (+25%)"
        };

        for (int i = 0; i < 4; i++)
        {
            SoldierType st = types[i];
            Button b = UITheme.CreateButton(bSec, "Order_" + st, descriptions[i], UITheme.ButtonPrimary, UITheme.BorderGoldSoft, 12f, () =>
            {
                if (currentBuilding != null && currentBuilding.OrderSoldier(st))
                {
                    RefreshAll();
                }
            });
            b.gameObject.AddComponent<LayoutElement>().preferredHeight = 36f;
            orderButtons[i] = b;
        }

        btnAutoRecruit = UITheme.CreateButton(bSec, "AutoRecruitBtn", "Auto-Rekrutierung: AUS", UITheme.ButtonNeutral, UITheme.BorderSubtle, 13f, () =>
        {
            if (currentBuilding == null) return;
            currentBuilding.autoRecruit = !currentBuilding.autoRecruit;
            RefreshAll();
        });
        btnAutoRecruit.gameObject.AddComponent<LayoutElement>().preferredHeight = 34f;
        txtAutoRecruit = btnAutoRecruit.GetComponentInChildren<TextMeshProUGUI>();

        txtQueueStatus = UITheme.CreateText(bSec, "QueueStatus", "Warteschlange: Leer", 13f, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft);
        txtQueueStatus.gameObject.AddComponent<LayoutElement>().preferredHeight = 22f;

        btnCancelQueue = UITheme.CreateButton(bSec, "CancelQueueBtn", "Letzten Auftrag abbrechen (Erstattung)", UITheme.ButtonNeutral, UITheme.BorderSubtle, 12f, () =>
        {
            if (currentBuilding != null && currentBuilding.recruitQueue.Count > 0)
            {
                currentBuilding.CancelQueuedSoldier(currentBuilding.recruitQueue.Count - 1);
                RefreshAll();
            }
        });
        btnCancelQueue.gameObject.AddComponent<LayoutElement>().preferredHeight = 30f;
    }

    // ── Refresh Logic ────────────────────────────────────────────────────────

    private void RefreshAll()
    {
        if (currentBuilding == null) return;
        BuildingInstance b = currentBuilding;
        BuildingData d = b.data;

        txtName.text = b.GetDisplayName();

        // HP & Repair
        float hpPct = Mathf.Clamp01((float)b.currentHP / Mathf.Max(1, b.maxHP));
        hpFill.fillAmount = hpPct;
        hpFill.color = Color.Lerp(UITheme.AccentRedHi, UITheme.AccentGreenHi, hpPct);
        txtHP.text = $"{b.currentHP} / {b.maxHP} HP";

        bool canRepair = b.CanRepair();
        btnRepair.gameObject.SetActive(canRepair);
        if (canRepair)
        {
            b.GetRepairCost(out int rw, out int rs);
            txtRepairLabel.text = $"Rep. ({rw} Holz{(rs > 0 ? $", {rs} Stein" : "")})";
            bool afford = ResourceManager.Instance != null && ResourceManager.Instance.CanAfford(rw, rs, 0, 0);
            btnRepair.interactable = afford;
            UITheme.SetButtonBaseColor(btnRepair, afford ? UITheme.ButtonPrimary : UITheme.ButtonDisabled);
        }

        // Construction State
        if (!b.IsConstructed())
        {
            txtSubtitle.text = $"Im Bau  ({b.GetAssignedWorkerCount()}/{(d != null ? d.requiredWorkers : 1)} Bauarbeiter)";
            txtSubtitle.color = UITheme.TextWarning;

            progressRowGO.SetActive(true);
            progressFill.fillAmount = b.ConstructionProgress;
            progressFill.color = UITheme.AccentBlueHi;
            txtProgressLabel.text = $"Baufortschritt: {Mathf.RoundToInt(b.ConstructionProgress * 100f)}%";

            txtStatsBody.text = "Warte auf Fertigstellung durch Bauarbeiter...";
            houseSectionGO.SetActive(false);
            productionSectionGO.SetActive(false);
            barracksSectionGO.SetActive(false);
            btnPause.gameObject.SetActive(false);
            btnDemolish.gameObject.SetActive(!b.isPreBuiltLodging);
            UpdateDemolishButtonText();
            return;
        }

        // House / Lodging view
        if (b.IsHouse)
        {
            int maxLvl = (d != null && d.sleepCapacity >= 4) ? 2 : 3;
            string tierStars = b.isPreBuiltLodging ? "" : ("  " + BuildTierStars(b.houseLevel, maxLvl));
            txtSubtitle.text = b.isPreBuiltLodging
                ? "Hauptquartier & Insel-Lager"
                : $"Wohnhaus Stufe {b.houseLevel}/{maxLvl}{tierStars}  |  {(b.IsProductionPaused ? "Pausiert" : "Aktiv")}";
            txtSubtitle.color = b.IsProductionPaused ? UITheme.TextWarning : UITheme.TextPositive;

            bool showGrowth = !b.isPreBuiltLodging;
            progressRowGO.SetActive(showGrowth);
            if (showGrowth)
            {
                progressFill.fillAmount = b.HouseGrowthProgress;
                progressFill.color = UITheme.AccentGreenHi;
                txtProgressLabel.text = string.IsNullOrEmpty(b.HouseGrowthStatus) ? "Bevölkerungswachstum" : b.HouseGrowthStatus;
            }

            txtStatsBody.text =
                $"<b>Schlafplätze:</b> {b.GetSleepingCount()} schlafend ({b.GetReservedCount()}/{b.GetSleepCapacity()} belegt)\n" +
                $"<b>Bevölkerungs-Bonus:</b> +{b.GetHousePopCapBonus()} Max. Bewohner, +{b.GetHouseSoldierCapBonus()} Soldaten\n" +
                $"<b>Komfort-Faktor:</b> {b.GetHouseComfortMultiplier():0.00}x  (+{b.GetSleepMoodRecovery() * 60f:0.0} Stimmung/Min Schlaf)\n" +
                $"<b>Zuwachs gesamt:</b> {b.TotalProduced} neue Bürger";

            houseSectionGO.SetActive(!b.isPreBuiltLodging);
            if (!b.isPreBuiltLodging)
            {
                bool canUpgrade = b.CanUpgradeHouse();
                btnUpgradeHouse.gameObject.SetActive(canUpgrade);
                if (canUpgrade)
                {
                    b.GetUpgradeCost(out int uw, out int us, out int ui);
                    string costStr = $"{uw} Holz, {us} Stein" + (ui > 0 ? $", {ui} Eisen" : "");
                    int bedGain = (d != null && d.sleepCapacity >= 4) ? 3 : 2;
                    txtUpgradeHouse.text = $"AUSBAU ST. {b.houseLevel + 1} (+{bedGain} Betten, +75 HP)  [{costStr}]";
                    bool afford = ResourceManager.Instance != null && ResourceManager.Instance.CanAfford(uw, us, ui, 0);
                    UITheme.SetButtonBaseColor(btnUpgradeHouse, afford ? UITheme.ButtonGold : UITheme.ButtonDisabled);
                }

                txtToggleHutType.text = b.isBuilderHut
                    ? "Ausrichtung: Bauarbeiter-Hütte (Klick zum Wechseln)"
                    : "Ausrichtung: Bürger-Haus (Klick zum Wechseln)";
            }

            productionSectionGO.SetActive(false);
            barracksSectionGO.SetActive(false);
            btnPause.gameObject.SetActive(!b.isPreBuiltLodging);
            btnDemolish.gameObject.SetActive(!b.isPreBuiltLodging);
        }
        // Barracks view
        else if (d != null && d.isBarracks)
        {
            txtSubtitle.text = b.IsProductionPaused ? "Kaserne pausiert" : "Kaserne einsatzbereit";
            txtSubtitle.color = b.IsProductionPaused ? UITheme.TextWarning : UITheme.TextPositive;

            bool training = b.currentRecruitingType.HasValue;
            progressRowGO.SetActive(training);
            if (training)
            {
                progressFill.fillAmount = b.RecruitProgress;
                progressFill.color = UITheme.AccentGold;
                txtProgressLabel.text = $"Bildet aus: {Soldier.GetGermanTypeName(b.currentRecruitingType.Value)} ({Mathf.RoundToInt(b.RecruitProgress * 100f)}%)";
            }

            int curSol = Player_UI.Instance != null ? Player_UI.Instance.GetResource("soldaten") : 0;
            int maxSol = Player_UI.Instance != null ? Player_UI.Instance.GetMaxResource("soldaten") : 5;
            txtStatsBody.text =
                $"<b>Armee-Kapazität:</b> {curSol} / {maxSol} Soldaten\n" +
                $"<b>Freie Bewohner zum Ausbilden:</b> {(Player_UI.Instance != null ? Player_UI.Instance.GetResource("dorfbewohner") : 0)}";

            houseSectionGO.SetActive(false);
            productionSectionGO.SetActive(false);
            barracksSectionGO.SetActive(true);
            RefreshBarracksControls(b);
            btnPause.gameObject.SetActive(true);
            btnDemolish.gameObject.SetActive(true);
        }
        // Production / Defense Tower / Colony Warehouse view
        else
        {
            bool isTower = d != null && d.isDefenseTower;
            bool isColonyWh = d != null && d.isWarehouseType;
            int workers = b.GetOperatingWorkerCount();
            int needed = d != null ? d.workersNeeded : 0;

            if (b.IsProductionPaused)
            {
                txtSubtitle.text = "Betrieb pausiert";
                txtSubtitle.color = UITheme.TextWarning;
            }
            else if (workers < needed)
            {
                txtSubtitle.text = $"Warte auf Arbeiter ({workers}/{needed})";
                txtSubtitle.color = UITheme.TextWarning;
            }
            else
            {
                txtSubtitle.text = isTower ? "Verteidigung aktiv (24/7)" : "In Betrieb";
                txtSubtitle.color = UITheme.TextPositive;
            }

            bool hasProd = d != null && !string.IsNullOrEmpty(d.productionResourceId) && d.productionAmount > 0;
            progressRowGO.SetActive(hasProd);
            if (hasProd)
            {
                progressFill.fillAmount = b.ProductionProgress;
                progressFill.color = UITheme.AccentGold;
                txtProgressLabel.text = $"Produktion ({d.productionResourceId}): {Mathf.RoundToInt(b.ProductionProgress * 100f)}%";
            }

            if (isTower)
            {
                txtStatsBody.text =
                    $"<b>Besatzung:</b> {workers} / {needed} Wachen\n" +
                    $"<b>Reichweite:</b> {d.towerRange:0} Felder  |  <b>Schaden:</b> {d.towerDamage}\n" +
                    $"<b>Feuerrate:</b> alle {d.towerAttackCooldown:0.0}s (Tag & Nacht aktiv!)";
            }
            else if (isColonyWh)
            {
                txtStatsBody.text =
                    $"<b>Insel-Kontrollzentrum</b>\n" +
                    $"Ermöglicht den Bau weiterer Gebäude auf dieser Insel.\n" +
                    $"<b>Schlafplätze:</b> {b.GetSleepingCount()}/{b.GetSleepCapacity()}";
            }
            else if (hasProd)
            {
                int effAmt = Mathf.Max(1, Mathf.RoundToInt(d.productionAmount * b.GetMoodEfficiency()));
                string consLine = !string.IsNullOrEmpty(d.consumedResourceId) && d.consumedAmount > 0
                    ? $"\n<b>Verbrauch:</b> {d.consumedAmount} {d.consumedResourceId} / Zyklus"
                    : "";
                txtStatsBody.text =
                    $"<b>Arbeiter:</b> {workers} / {needed}\n" +
                    $"<b>Ertrag:</b> +{effAmt} {d.productionResourceId} alle {d.productionInterval:0}s ({Mathf.RoundToInt(b.GetMoodEfficiency() * 100f)}% Effizienz){consLine}\n" +
                    $"<b>Gesamt produziert:</b> {b.TotalProduced}";
            }
            else
            {
                txtStatsBody.text = $"<b>Arbeiter:</b> {workers} / {needed}";
            }

            houseSectionGO.SetActive(false);
            productionSectionGO.SetActive(hasProd);
            if (hasProd)
            {
                txtSchedule.text = b.currentSchedule switch
                {
                    BuildingInstance.ScheduleMode.Continuous => "Schichtplan: 24/7 Dauerbetrieb (erschöpfend)",
                    BuildingInstance.ScheduleMode.DayOnly    => "Schichtplan: Tagsüber 06:00-19:00 (Standard)",
                    _                                        => "Schichtplan: Mit Mittagspause (+Stimmung)"
                };
            }
            barracksSectionGO.SetActive(false);
            btnPause.gameObject.SetActive(!isColonyWh);
            btnDemolish.gameObject.SetActive(true);
        }

        // Pause button state
        txtPause.text = b.IsProductionPaused ? "FORTSETZEN" : "PAUSIEREN";
        UITheme.SetButtonBaseColor(btnPause, b.IsProductionPaused ? UITheme.ButtonPrimary : UITheme.AccentAmber);
        UpdateDemolishButtonText();
    }

    private void RefreshBarracksControls(BuildingInstance b)
    {
        for (int i = 0; i < matButtons.Length; i++)
        {
            bool active = (int)b.selectedResource == i;
            UITheme.SetButtonBaseColor(matButtons[i], active ? UITheme.ButtonGold : UITheme.ButtonNeutral);
        }

        SoldierType[] types = { SoldierType.Spear, SoldierType.Shield, SoldierType.Sword, SoldierType.Bow };
        int[] costs = { b.spearSoldierCost, b.shieldSoldierCost, b.swordSoldierCost, b.bowSoldierCost };
        string matShort = b.selectedResource switch
        {
            BuildingInstance.BarracksResource.Wood => "Holz",
            BuildingInstance.BarracksResource.Stone => "Stein",
            BuildingInstance.BarracksResource.Gold => "Gold",
            _ => "Eisen"
        };

        string[] counterHints =
        {
            "Kontert Schild (+35%)",
            "Tank + Schild, -40% Pfeile",
            "Kontert Speer & Gebäude",
            "Fernkampf, kontert Schwert"
        };

        for (int i = 0; i < 4; i++)
        {
            bool canAfford = b.CanAffordSoldier(types[i]);
            UITheme.SetButtonBaseColor(orderButtons[i], canAfford ? UITheme.ButtonPrimary : UITheme.ButtonDisabled);
            TextMeshProUGUI lbl = orderButtons[i].GetComponentInChildren<TextMeshProUGUI>();
            if (lbl != null)
            {
                lbl.text = $"{Soldier.GetGermanTypeName(types[i])} ({costs[i]} {matShort})  -  {counterHints[i]}";
            }
        }

        txtAutoRecruit.text = b.autoRecruit ? "Auto-Rekrutierung: AN" : "Auto-Rekrutierung: AUS";
        UITheme.SetButtonBaseColor(btnAutoRecruit, b.autoRecruit ? UITheme.ButtonGold : UITheme.ButtonNeutral);

        int qCount = b.recruitQueue.Count;
        txtQueueStatus.text = qCount > 0 ? $"Warteschlange: {qCount} Auftrag/Aufträge" : "Warteschlange: Leer";
        btnCancelQueue.gameObject.SetActive(qCount > 0);
    }

    private void UpdateDemolishButtonText()
    {
        if (txtDemolish == null) return;
        txtDemolish.text = pendingDemolishConfirm ? "WIRKLICH ABREISSEN?" : "ABREISSEN";
        UITheme.SetButtonBaseColor(btnDemolish, pendingDemolishConfirm ? UITheme.AccentRedHi : UITheme.ButtonDanger);
    }

    // ── Button Callbacks ─────────────────────────────────────────────────────

    private void OnRepairClicked()
    {
        if (currentBuilding != null && currentBuilding.TryRepair()) RefreshAll();
    }

    private void OnUpgradeHouseClicked()
    {
        if (currentBuilding != null && currentBuilding.TryUpgradeHouse()) RefreshAll();
    }

    private void OnToggleHutTypeClicked()
    {
        if (currentBuilding != null)
        {
            currentBuilding.ToggleHutType();
            RefreshAll();
        }
    }

    private void OnCycleScheduleClicked()
    {
        if (currentBuilding == null) return;
        currentBuilding.currentSchedule = (BuildingInstance.ScheduleMode)(((int)currentBuilding.currentSchedule + 1) % 3);
        RefreshAll();
    }

    private void OnTogglePauseClicked()
    {
        if (currentBuilding == null) return;
        currentBuilding.ToggleProduction();
        RefreshAll();
    }

    private void OnDemolishClicked()
    {
        if (currentBuilding == null || currentBuilding.isPreBuiltLodging) return;
        if (!pendingDemolishConfirm)
        {
            pendingDemolishConfirm = true;
            UpdateDemolishButtonText();
            return;
        }

        BuildingInstance toDestroy = currentBuilding;
        Hide();
        toDestroy.Demolish();
    }

    private static string BuildTierStars(int level, int maxLevel)
    {
        string s = "<color=#F5C84B>";
        for (int i = 0; i < level; i++) s += "[*]";
        s += "</color><color=#475569>";
        for (int i = level; i < maxLevel; i++) s += "[ ]";
        s += "</color>";
        return s;
    }
}
