using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using TMPro;

/// <summary>
/// Flagship Right-Docked Building & House Inspector Panel:
/// - Safely anchored below ClockPanel (-148) and strictly above MinimapFrame (+232) at ALL aspect ratios (even 21:9!)
/// - Building Portrait thumbnail (SettlementArt) + sculpted Sprite Stars for House tiers
/// - Soldier Portrait icons on Barracks cards + Auto-Recruit unit-type toggles + clickable visual Training Queue!
/// - Localized resource names everywhere, Demolish refund preview with 5s auto-reset confirm
/// - Resets ScrollRect on building switch, enforces local-ownership check & consumes Escape cleanly
/// </summary>
public class BuildingInfoPanel : MonoBehaviour
{
    public static BuildingInfoPanel Instance;

    private BuildingInstance currentBuilding;
    public BuildingInstance CurrentBuilding => isOpen ? currentBuilding : null;
    private RectTransform panelRoot;
    private ScrollRect contentScroll;
    private float currentPosX;
    private float targetPosX;
    private bool isOpen;
    private bool pendingDemolishConfirm;
    private float demolishConfirmExpiresAt;
    private float refreshTimer;

    private const float PanelWidth = 412f;
    private const float HiddenPosX = 500f;
    private const float VisiblePosX = -16f;

    // Header & Core
    private Image portraitImage;
    private TextMeshProUGUI txtName;
    private TextMeshProUGUI txtSubtitle;
    private RectTransform starStrip;
    private Image[] starIcons;
    private Image hpFill;
    private TextMeshProUGUI txtHP;
    private Button btnRepair;
    private TextMeshProUGUI txtRepairLabel;

    // Progress Bar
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
    private TextMeshProUGUI[] orderLabels;
    private Button btnAutoRecruit;
    private TextMeshProUGUI txtAutoRecruit;
    private GameObject autoTypeRowGO;
    private Button[] autoTypeButtons;
    private TextMeshProUGUI txtQueueStatus;
    private RectTransform queueStrip;
    private Button btnCancelQueue;
    private int lastQueueSignature = -1;

    // Footer Controls
    private Button btnPause;
    private TextMeshProUGUI txtPause;
    private Button btnDemolish;
    private TextMeshProUGUI txtDemolish;

    public bool IsVisible => isOpen;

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
        EnsureUI();
    }

    public void Show(BuildingInstance building)
    {
        if (building == null || !building.isLocal) return;
        EnsureUI();
        if (panelRoot == null) return;

        SetTowerRangeVisible(currentBuilding, false);

        currentBuilding = building;
        pendingDemolishConfirm = false;
        lastQueueSignature = -1;
        isOpen = true;
        targetPosX = VisiblePosX;
        panelRoot.gameObject.SetActive(true);
        SetTowerRangeVisible(currentBuilding, true);
        RefreshAll();
        FitPanel();
        LayoutRebuilder.ForceRebuildLayoutImmediate(contentScroll.content);
        contentScroll.StopMovement();
        contentScroll.verticalNormalizedPosition = 1f;
    }

    private void FitPanel()
    {
        var area = ((RectTransform)panelRoot.parent).rect;
        if (area.width <= 0 || area.height <= 0) return;
        bool barracks = currentBuilding && currentBuilding.data && currentBuilding.data.isBarracks;
        float width = Mathf.Min(barracks ? 468f : PanelWidth, Mathf.Max(1f, area.width - 32f));
        float margins = Mathf.Clamp01((area.height - 360f) / 380f);
        float bottom = 232f * margins, top = 148f * margins;
        panelRoot.sizeDelta = new Vector2(width, -bottom - top);
        panelRoot.anchoredPosition = new Vector2(currentPosX, (bottom - top) * .5f);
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

        if (isOpen && (currentBuilding == null || !currentBuilding.isLocal))
        {
            Hide();
        }

        if (panelRoot.gameObject.activeSelf)
        {
            currentPosX = Mathf.Lerp(currentPosX, targetPosX, Mathf.Min(1f, Time.unscaledDeltaTime * 16f));
            FitPanel();

            if (!isOpen && Mathf.Abs(currentPosX - HiddenPosX) < 4f)
            {
                currentPosX = HiddenPosX;
                panelRoot.anchoredPosition = new Vector2(currentPosX, 0f);
                panelRoot.gameObject.SetActive(false);
                return;
            }
        }

        if (!isOpen || currentBuilding == null) return;

        if (pendingDemolishConfirm && Time.unscaledTime >= demolishConfirmExpiresAt)
        {
            pendingDemolishConfirm = false;
            UpdateDemolishButtonText();
        }

        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame &&
            !UITheme.WasEscapeConsumedThisFrame &&
            !UITheme.IsTypingInInputField() &&
            (Player_UI.Instance == null || !Player_UI.Instance.IsBlockingModalOpen))
        {
            UITheme.ConsumeEscapeThisFrame();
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

        // Stretched vertically between ClockPanel (top -148) and MinimapFrame (bottom +232) -> ZERO overlap on ANY aspect ratio!
        panelRoot = UITheme.CreateRect("BuildingInfoPanel", parent);
        panelRoot.anchorMin = new Vector2(1f, 0f);
        panelRoot.anchorMax = new Vector2(1f, 1f);
        panelRoot.pivot = new Vector2(1f, 0.5f);
        panelRoot.sizeDelta = new Vector2(PanelWidth, -(148f + 232f));
        currentPosX = HiddenPosX;
        targetPosX = HiddenPosX;
        panelRoot.anchoredPosition = new Vector2(currentPosX, (232f - 148f) * 0.5f);
        panelRoot.offsetMin = new Vector2(currentPosX - PanelWidth, 232f);
        panelRoot.offsetMax = new Vector2(currentPosX, -148f);

        Image bg = UITheme.ApplyPanelStyle(panelRoot.gameObject, UITheme.PanelBg, UITheme.BorderGold);
        bg.raycastTarget = true;

        RectTransform scrollRT = UITheme.CreateRect("Scroll", panelRoot);
        scrollRT.anchorMin = Vector2.zero;
        scrollRT.anchorMax = Vector2.one;
        scrollRT.offsetMin = new Vector2(0f, 10f);
        scrollRT.offsetMax = new Vector2(-20f, -10f);
        scrollRT.gameObject.AddComponent<Image>().color = Color.clear;
        scrollRT.gameObject.AddComponent<RectMask2D>();

        contentScroll = scrollRT.gameObject.AddComponent<ScrollRect>();
        UITheme.ConfigureScrollRect(contentScroll);
        contentScroll.horizontal = false;
        RectTransform track = UITheme.CreateRect("BuildingScrollbar", panelRoot);
        track.anchorMin = Vector2.right;
        track.anchorMax = Vector2.one;
        track.offsetMin = new Vector2(-20f, 14f);
        track.offsetMax = new Vector2(-6f, -14f);
        track.gameObject.AddComponent<Image>().color = UITheme.PanelBgDeep;
        var bar = track.gameObject.AddComponent<Scrollbar>();
        bar.direction = Scrollbar.Direction.BottomToTop;
        RectTransform handle = UITheme.CreateRect("Handle", track);
        handle.anchorMin = Vector2.zero;
        handle.anchorMax = Vector2.one;
        handle.offsetMin = handle.offsetMax = Vector2.zero;
        var thumb = handle.gameObject.AddComponent<Image>();
        thumb.sprite = UITheme.RoundedSmallSprite;
        thumb.type = Image.Type.Sliced;
        thumb.color = UITheme.BorderGold;
        bar.handleRect = handle;
        bar.targetGraphic = thumb;
        contentScroll.verticalScrollbar = bar;
        contentScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

        RectTransform content = UITheme.CreateRect("Content", scrollRT);
        content.anchorMin = new Vector2(0f, 1f);
        content.anchorMax = new Vector2(1f, 1f);
        content.pivot = new Vector2(0.5f, 1f);
        content.anchoredPosition = Vector2.zero;
        content.sizeDelta = Vector2.zero;

        VerticalLayoutGroup vlg = content.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(16, 16, 10, 14);
        vlg.spacing = 9f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        contentScroll.viewport = scrollRT;
        contentScroll.content = content;

        // 1. Header Row with Portrait Thumbnail + Title + Sprite Stars + Close
        RectTransform hdrRow = UITheme.CreateRect("HeaderRow", content);
        hdrRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 56f;
        HorizontalLayoutGroup hhlg = hdrRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        hhlg.spacing = 10f;
        hhlg.childAlignment = TextAnchor.MiddleLeft;
        hhlg.childControlWidth = true;
        hhlg.childControlHeight = true;
        hhlg.childForceExpandWidth = false;

        RectTransform portBox = UITheme.CreateRect("PortraitFrame", hdrRow);
        LayoutElement pLE = portBox.gameObject.AddComponent<LayoutElement>();
        pLE.preferredWidth = 52f;
        pLE.minWidth = 52f;
        pLE.preferredHeight = 52f;
        UITheme.ApplyPanelStyle(portBox.gameObject, UITheme.PanelBgDeep, UITheme.BorderGoldSoft, true);
        RectTransform pImgRT = UITheme.CreateRect("Portrait", portBox);
        pImgRT.anchorMin = Vector2.zero;
        pImgRT.anchorMax = Vector2.one;
        pImgRT.offsetMin = new Vector2(4f, 4f);
        pImgRT.offsetMax = new Vector2(-4f, -4f);
        portraitImage = pImgRT.gameObject.AddComponent<Image>();
        portraitImage.preserveAspect = true;
        portraitImage.raycastTarget = false;

        RectTransform titleCol = UITheme.CreateRect("TitleCol", hdrRow);
        titleCol.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
        VerticalLayoutGroup tvlg = titleCol.gameObject.AddComponent<VerticalLayoutGroup>();
        tvlg.spacing = 2f;
        tvlg.childControlWidth = true;
        tvlg.childControlHeight = true;

        RectTransform nameStarRow = UITheme.CreateRect("NameStarRow", titleCol);
        HorizontalLayoutGroup nshlg = nameStarRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        nshlg.spacing = 6f;
        nshlg.childAlignment = TextAnchor.MiddleLeft;
        nshlg.childControlWidth = false;
        nshlg.childControlHeight = true;

        txtName = UITheme.CreateText(nameStarRow, "Name", "Gebäude", 18.5f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        txtName.enableAutoSizing = true;
        txtName.fontSizeMin = 14f;
        txtName.fontSizeMax = 18.5f;
        txtName.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

        starStrip = UITheme.CreateRect("Stars", nameStarRow);
        HorizontalLayoutGroup starHLG = starStrip.gameObject.AddComponent<HorizontalLayoutGroup>();
        starHLG.spacing = 2f;
        starHLG.childAlignment = TextAnchor.MiddleRight;
        starHLG.childControlWidth = false;
        starHLG.childControlHeight = false;
        starIcons = new Image[3];
        for (int i = 0; i < 3; i++)
            starIcons[i] = UITheme.CreateIcon(starStrip, "Star_" + i, UITheme.GetUiIcon("icon_star_filled"), 15f);

        txtSubtitle = UITheme.CreateText(titleCol, "Sub", "Aktiv", 12.5f, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft);

        Button closeBtn = UITheme.CreateButton(hdrRow, "Close", "X", UITheme.ButtonNeutral, UITheme.BorderSubtle, 14f, Hide);
        LayoutElement closeLE = closeBtn.gameObject.AddComponent<LayoutElement>();
        closeLE.preferredWidth = 34f;
        closeLE.minWidth = 34f;
        closeLE.preferredHeight = 34f;

        // 2. HP Bar + Repair Row
        RectTransform hpRow = UITheme.CreateRect("HPRow", content);
        hpRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 30f;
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

        btnRepair = UITheme.CreateButton(hpRow, "RepairBtn", "Reparieren", UITheme.ButtonPrimary, UITheme.BorderGoldSoft, 11.5f, OnRepairClicked);
        btnRepair.gameObject.AddComponent<LayoutElement>().preferredWidth = 142f;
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
        txtStatsBody = UITheme.CreateText(statsCard, "StatsBody", "", 13.5f, UITheme.TextPrimary, TextAlignmentOptions.TopLeft);

        // 5. House Section
        RectTransform houseSec = UITheme.CreateRect("HouseSection", content);
        houseSectionGO = houseSec.gameObject;
        VerticalLayoutGroup hvlg = houseSec.gameObject.AddComponent<VerticalLayoutGroup>();
        hvlg.spacing = 8f;
        hvlg.childControlWidth = true;
        hvlg.childControlHeight = true;
        hvlg.childForceExpandWidth = true;

        btnUpgradeHouse = UITheme.CreateButton(houseSec, "UpgradeHouseBtn", "HAUS AUSBAUEN", UITheme.ButtonGold, UITheme.BorderGold, 13f, OnUpgradeHouseClicked);
        btnUpgradeHouse.gameObject.AddComponent<LayoutElement>().preferredHeight = 52f;
        txtUpgradeHouse = btnUpgradeHouse.GetComponentInChildren<TextMeshProUGUI>();

        btnToggleHutType = UITheme.CreateButton(houseSec, "HutTypeBtn", "Modus: Bürger-Haus", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 12.5f, OnToggleHutTypeClicked);
        btnToggleHutType.gameObject.AddComponent<LayoutElement>().preferredHeight = 38f;
        txtToggleHutType = btnToggleHutType.GetComponentInChildren<TextMeshProUGUI>();

        // 6. Production Schedule Section
        RectTransform prodSec = UITheme.CreateRect("ProdSection", content);
        productionSectionGO = prodSec.gameObject;
        VerticalLayoutGroup pvlg = prodSec.gameObject.AddComponent<VerticalLayoutGroup>();
        pvlg.spacing = 6f;
        pvlg.childControlWidth = true;
        pvlg.childControlHeight = true;
        pvlg.childForceExpandWidth = true;

        btnSchedule = UITheme.CreateButton(prodSec, "ScheduleBtn", "Schichtplan", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 12.5f, OnCycleScheduleClicked);
        btnSchedule.gameObject.AddComponent<LayoutElement>().preferredHeight = 38f;
        txtSchedule = btnSchedule.GetComponentInChildren<TextMeshProUGUI>();

        // 7. Barracks Section
        BuildBarracksSection(content);

        UITheme.CreateDivider(content);

        // 8. Footer: Pause + Demolish
        RectTransform footerRow = UITheme.CreateRect("FooterActions", content);
        footerRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 42f;
        HorizontalLayoutGroup fhlg = footerRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        fhlg.spacing = 10f;
        fhlg.childControlWidth = true;
        fhlg.childControlHeight = true;
        fhlg.childForceExpandWidth = true;

        btnPause = UITheme.CreateButton(footerRow, "PauseBtn", "PAUSIEREN", UITheme.AccentAmber, UITheme.BorderGoldSoft, 13.5f, OnTogglePauseClicked);
        txtPause = btnPause.GetComponentInChildren<TextMeshProUGUI>();

        btnDemolish = UITheme.CreateButton(footerRow, "DemolishBtn", "ABREISSEN", UITheme.ButtonDanger, UITheme.BorderSubtle, 13f, OnDemolishClicked);
        txtDemolish = btnDemolish.GetComponentInChildren<TextMeshProUGUI>();

        panelRoot.gameObject.SetActive(false);
    }

    private void BuildBarracksSection(Transform parent)
    {
        RectTransform bSec = UITheme.CreateRect("BarracksSection", parent);
        barracksSectionGO = bSec.gameObject;
        VerticalLayoutGroup bvlg = bSec.gameObject.AddComponent<VerticalLayoutGroup>();
        bvlg.spacing = 7f;
        bvlg.childControlWidth = true;
        bvlg.childControlHeight = true;
        bvlg.childForceExpandWidth = true;

        UITheme.CreateText(bSec, "MatHdr", "WAFFENMATERIAL (STÄRKE-MULTIPLIKATOR)", 11.5f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold)
            .gameObject.AddComponent<LayoutElement>().preferredHeight = 18f;

        RectTransform matRow = null;

        string[] matLabels = { "Holz 0.8x", "Stein 1.0x", "Gold 1.25x", "Eisen 1.5x" };
        string[] matResIds = { "holz", "stein", "gold", "eisen" };
        matButtons = new Button[4];
        for (int i = 0; i < 4; i++)
        {
            if (i % 2 == 0)
            {
                matRow = UITheme.CreateRect("MatRow_" + i / 2, bSec);
                matRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 40f;
                var row = matRow.gameObject.AddComponent<HorizontalLayoutGroup>();
                row.spacing = 8f;
                row.childControlWidth = row.childControlHeight = true;
                row.childForceExpandWidth = true;
            }
            int idx = i;
            Button mb = UITheme.CreateButton(matRow, "Mat_" + i, "", UITheme.ButtonNeutral, UITheme.BorderSubtle, 11f, () =>
            {
                if (currentBuilding == null) return;
                currentBuilding.selectedResource = (BuildingInstance.BarracksResource)idx;
                RefreshAll();
            });
            var column = mb.gameObject.AddComponent<LayoutElement>();
            column.minWidth = column.preferredWidth = 0;
            column.flexibleWidth = 1;
            HorizontalLayoutGroup bHLG = mb.gameObject.AddComponent<HorizontalLayoutGroup>();
            bHLG.padding = new RectOffset(4, 4, 2, 2);
            bHLG.spacing = 4f;
            bHLG.childAlignment = TextAnchor.MiddleCenter;
            bHLG.childControlWidth = true;
            bHLG.childForceExpandWidth = false;
            bHLG.childControlHeight = true;
            UITheme.CreateIcon(mb.transform, "Icon", UITheme.GetResourceIcon(matResIds[i]), 20f);
            UITheme.CreateText(mb.transform, "Lbl", matLabels[i], 13f, UITheme.TextPrimary, TextAlignmentOptions.Center, FontStyles.Bold);
            matButtons[i] = mb;
        }

        UITheme.CreateText(bSec, "RecruitHdr", "SOLDATEN AUSBILDEN (KONTER-SYSTEM)", 11.5f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold)
            .gameObject.AddComponent<LayoutElement>().preferredHeight = 18f;

        orderButtons = new Button[4];
        orderLabels = new TextMeshProUGUI[4];
        SoldierType[] types = { SoldierType.Spear, SoldierType.Shield, SoldierType.Sword, SoldierType.Bow };
        for (int i = 0; i < 4; i++)
        {
            SoldierType st = types[i];
            Button b = UITheme.CreateButton(bSec, "Order_" + st, "", UITheme.ButtonPrimary, UITheme.BorderGoldSoft, 12f, () =>
            {
                if (currentBuilding != null && currentBuilding.OrderSoldier(st)) RefreshAll();
            });
            b.gameObject.AddComponent<LayoutElement>().preferredHeight = 46f;
            HorizontalLayoutGroup obHLG = b.gameObject.AddComponent<HorizontalLayoutGroup>();
            obHLG.padding = new RectOffset(10, 10, 4, 4);
            obHLG.spacing = 10f;
            obHLG.childAlignment = TextAnchor.MiddleLeft;
            obHLG.childControlWidth = true;
            obHLG.childControlHeight = true;
            obHLG.childForceExpandWidth = false;

            UITheme.CreateIcon(b.transform, "UnitIcon", UITheme.GetSoldierIcon(st), 30f);
            TextMeshProUGUI lbl = UITheme.CreateText(b.transform, "Desc", "", 12f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft);
            lbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            orderButtons[i] = b;
            orderLabels[i] = lbl;
        }

        btnAutoRecruit = UITheme.CreateButton(bSec, "AutoRecruitBtn", "Auto-Rekrutierung: AUS", UITheme.ButtonNeutral, UITheme.BorderSubtle, 12.5f, () =>
        {
            if (currentBuilding == null) return;
            currentBuilding.autoRecruit = !currentBuilding.autoRecruit;
            RefreshAll();
        });
        btnAutoRecruit.gameObject.AddComponent<LayoutElement>().preferredHeight = 34f;
        txtAutoRecruit = btnAutoRecruit.GetComponentInChildren<TextMeshProUGUI>();

        // Auto-Recruit unit type selection pills (fixes Spearmen-only lock!)
        RectTransform autoRow = UITheme.CreateRect("AutoTypesRow", bSec);
        autoTypeRowGO = autoRow.gameObject;
        autoRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 30f;
        HorizontalLayoutGroup athlg = autoRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        athlg.spacing = 5f;
        athlg.childControlWidth = true;
        athlg.childControlHeight = true;
        athlg.childForceExpandWidth = true;

        string[] shortNames = { "Speer", "Schild", "Schwert", "Bogen" };
        autoTypeButtons = new Button[4];
        for (int i = 0; i < 4; i++)
        {
            int idx = i;
            autoTypeButtons[i] = UITheme.CreateButton(autoRow, "AutoType_" + i, shortNames[i], UITheme.ButtonNeutral, UITheme.BorderSubtle, 11f, () =>
            {
                if (currentBuilding == null) return;
                if (idx == 0) currentBuilding.spearSelected = !currentBuilding.spearSelected;
                else if (idx == 1) currentBuilding.shieldSelected = !currentBuilding.shieldSelected;
                else if (idx == 2) currentBuilding.swordSelected = !currentBuilding.swordSelected;
                else currentBuilding.bowSelected = !currentBuilding.bowSelected;
                RefreshAll();
            });
        }

        txtQueueStatus = UITheme.CreateText(bSec, "QueueStatus", "Warteschlange: Leer", 12.5f, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft);
        txtQueueStatus.gameObject.AddComponent<LayoutElement>().preferredHeight = 20f;

        // Visual Clickable Queue Icon Strip (click any icon to cancel & refund!)
        queueStrip = UITheme.CreateRect("QueueStrip", bSec);
        queueStrip.gameObject.AddComponent<LayoutElement>().preferredHeight = 40f;
        HorizontalLayoutGroup qhlg = queueStrip.gameObject.AddComponent<HorizontalLayoutGroup>();
        qhlg.spacing = 6f;
        qhlg.childAlignment = TextAnchor.MiddleLeft;
        qhlg.childControlWidth = false;
        qhlg.childControlHeight = false;

        btnCancelQueue = UITheme.CreateButton(bSec, "CancelQueueBtn", "Letzten Auftrag abbrechen (Erstattung)", UITheme.ButtonNeutral, UITheme.BorderSubtle, 12f, () =>
        {
            if (currentBuilding != null)
            {
                if (currentBuilding.recruitQueue.Count > 0)
                    currentBuilding.CancelQueuedSoldier(currentBuilding.recruitQueue.Count - 1);
                else
                    currentBuilding.CancelActiveRecruit();
                lastQueueSignature = -1;
                RefreshAll();
            }
        });
        btnCancelQueue.gameObject.AddComponent<LayoutElement>().preferredHeight = 32f;

        // Weapon Forge / Upgrade Modal Button (Feuer, Gift, Frost, Blutung, Hellebarde, Dornen, Festung...)
        Button btnForge = UITheme.CreateButton(bSec, "WeaponForgeBtn", "WAFFENSCHMIEDE (UPGRADES)", UITheme.ButtonGold, UITheme.BorderGold, 12.5f, () =>
        {
            WeaponForgeUI.Instance?.Open(SoldierType.Bow);
        });
        btnForge.gameObject.AddComponent<LayoutElement>().preferredHeight = 40f;
        var forgeLbl = btnForge.GetComponentInChildren<TextMeshProUGUI>();
        if (forgeLbl != null) { forgeLbl.enableAutoSizing = true; forgeLbl.fontSizeMin = 9.5f; forgeLbl.fontSizeMax = 12.5f; forgeLbl.textWrappingMode = TextWrappingModes.NoWrap; }
    }

    // ── Refresh Logic ────────────────────────────────────────────────────────

    private void RefreshAll()
    {
        if (currentBuilding == null) return;
        BuildingInstance b = currentBuilding;
        BuildingData d = b.data;

        txtName.text = b.GetDisplayName();
        if (portraitImage != null)
        {
            Sprite spr = SettlementArt.For(d);
            portraitImage.sprite = spr ?? UITheme.GetUiIcon("icon_house");
            portraitImage.color = Color.white;
        }

        // House Tier Sprite Stars
        bool showStars = b.IsHouse && !b.isPreBuiltLodging && b.IsConstructed();
        if (starStrip != null) starStrip.gameObject.SetActive(showStars);
        if (showStars && starIcons != null)
        {
            int maxLvl = (d != null && d.sleepCapacity >= 4) ? 2 : 3;
            Sprite filled = UITheme.GetUiIcon("icon_star_filled");
            Sprite empty = UITheme.GetUiIcon("icon_star_empty");
            for (int i = 0; i < starIcons.Length; i++)
            {
                starIcons[i].gameObject.SetActive(i < maxLvl);
                starIcons[i].sprite = i < b.houseLevel ? filled : empty;
            }
        }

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
            float cd = b.GetRepairCooldownRemaining();
            if (cd > 0.1f)
            {
                txtRepairLabel.text = $"Rep. ({cd:0.0}s)";
                btnRepair.interactable = false;
                UITheme.SetButtonBaseColor(btnRepair, UITheme.ButtonDisabled);
            }
            else
            {
                txtRepairLabel.text = $"Rep. ({rw}H{(rs > 0 ? $" {rs}S" : "")})";
                bool afford = ResourceManager.Instance != null && ResourceManager.Instance.CanAfford(rw, rs, 0, 0);
                btnRepair.interactable = afford;
                UITheme.SetButtonBaseColor(btnRepair, afford ? UITheme.ButtonPrimary : UITheme.ButtonDisabled);
            }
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

            txtStatsBody.text = "Warte auf Fertigstellung durch Bauarbeiter.\nAbbruch erstattet 100% der Baukosten & schützt Vorkommen.";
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
            txtSubtitle.text = b.isPreBuiltLodging
                ? "Hauptquartier & Insel-Lager"
                : $"Wohnhaus Stufe {b.houseLevel}/{maxLvl}  ·  {(b.IsProductionPaused ? "Pausiert" : "Aktiv")}";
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
                $"<b>Komfort-Faktor:</b> {b.GetHouseComfortMultiplier():0.00}x  (+{b.GetSleepMoodRecovery() * 60f:0.0} Stimmung/Min)\n" +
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
                    txtUpgradeHouse.text = $"AUSBAU STUFE {b.houseLevel + 1} (+{bedGain} Betten, +75 HP)\n<size=11><color=#FFE299>Kosten: {costStr}</color></size>";
                    bool afford = ResourceManager.Instance != null && ResourceManager.Instance.CanAfford(uw, us, ui, 0);
                    btnUpgradeHouse.interactable = afford;
                    UITheme.SetButtonBaseColor(btnUpgradeHouse, afford ? UITheme.ButtonGold : UITheme.ButtonDisabled);
                }

                txtToggleHutType.text = b.isBuilderHut
                    ? "Modus: Bauarbeiter-Hütte  (Wechsel → Bürger, 1 Weizen)"
                    : "Modus: Bürger-Haus  (Wechsel → Bauarbeiter, 1 Weizen)";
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
                $"<b>Freie Bewohner:</b> {(Player_UI.Instance != null ? Player_UI.Instance.GetResource("dorfbewohner") : 0)}";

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
                string niceRes = UITheme.GetResourceDisplayName(d.productionResourceId);
                progressFill.fillAmount = b.ProductionProgress;
                progressFill.color = UITheme.AccentGold;
                txtProgressLabel.text = $"Produktion ({niceRes}): {Mathf.RoundToInt(b.ProductionProgress * 100f)}%";
            }

            if (isTower)
            {
                txtStatsBody.text =
                    $"<b>Besatzung:</b> {workers} / {needed} Wache\n" +
                    $"<b>Reichweite:</b> {d.towerRange:0} Felder  ·  <b>Schaden:</b> {d.towerDamage} (Schiffe {d.towerDamage * DefenseTower.ShipDamageMultiplier})\n" +
                    $"<b>Feuerrate:</b> alle {d.towerAttackCooldown:0.0}s | Radius: 1 Feld";
            }
            else if (isColonyWh)
            {
                txtStatsBody.text =
                    $"<b>Insel-Kontrollzentrum</b>\n" +
                    $"Sichert diese Insel und ermöglicht den Bau weiterer Gebäude.\n" +
                    $"<b>Schlafplätze:</b> {b.GetSleepingCount()}/{b.GetSleepCapacity()}";
            }
            else if (hasProd)
            {
                string niceOut = UITheme.GetResourceDisplayName(d.productionResourceId);
                int effAmt = Mathf.Max(1, Mathf.RoundToInt(d.productionAmount * b.GetMoodEfficiency()));
                string consLine = !string.IsNullOrEmpty(d.consumedResourceId) && d.consumedAmount > 0
                    ? $"\n<b>Verbrauch:</b> {d.consumedAmount} {UITheme.GetResourceDisplayName(d.consumedResourceId)} / Zyklus"
                    : "";
                txtStatsBody.text =
                    $"<b>Arbeiter:</b> {workers} / {needed}\n" +
                    $"<b>Ertrag:</b> +{effAmt} {niceOut} alle {d.productionInterval:0}s ({Mathf.RoundToInt(b.GetMoodEfficiency() * 100f)}%){consLine}\n" +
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
                    BuildingInstance.ScheduleMode.Continuous => "Schicht: 24/7 Dauerbetrieb (erschöpfend)",
                    BuildingInstance.ScheduleMode.DayOnly    => "Schicht: Tagsüber 06:00–19:00 (Standard)",
                    _                                        => "Schicht: Mit Mittagspause (+Stimmung)"
                };
            }
            barracksSectionGO.SetActive(false);
            btnPause.gameObject.SetActive(!isColonyWh);
            btnDemolish.gameObject.SetActive(true);
        }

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
            "Kontert Speer & Gebäude (+35%)",
            "Fernkampf, kontert Schwert (+25%)"
        };

        for (int i = 0; i < 4; i++)
        {
            bool canAfford = b.CanAffordSoldier(types[i]);
            orderButtons[i].interactable = canAfford;
            UITheme.SetButtonBaseColor(orderButtons[i], canAfford ? UITheme.ButtonPrimary : UITheme.ButtonDisabled);
            if (orderLabels[i] != null)
            {
                WeaponMod activeMod = WeaponUpgradeSystem.GetActiveMod(types[i]);
                int activeTier = WeaponUpgradeSystem.GetActiveTier(types[i]);
                string modTag = "";
                if (activeMod != WeaponMod.None)
                {
                    var spec = WeaponUpgradeSystem.GetEffectiveSpec(activeMod, activeTier);
                    modTag = $"  <color=#{ColorUtility.ToHtmlStringRGB(spec.accentColor)}>[{spec.shortTag} {WeaponUpgradeSystem.TierToRoman(activeTier)}]</color>";
                }
                orderLabels[i].text = $"<b>{Soldier.GetGermanTypeName(types[i])}</b>{modTag}  <color=#FFE299>({costs[i]} {matShort})</color>\n<size=10.5><color=#CBD5E1>{counterHints[i]}</color></size>";
            }
        }

        txtAutoRecruit.text = b.autoRecruit ? "Auto-Rekrutierung: AN" : "Auto-Rekrutierung: AUS";
        UITheme.SetButtonBaseColor(btnAutoRecruit, b.autoRecruit ? UITheme.ButtonGold : UITheme.ButtonNeutral);
        if (autoTypeRowGO != null) autoTypeRowGO.SetActive(b.autoRecruit);
        if (b.autoRecruit && autoTypeButtons != null)
        {
            bool[] flags = { b.spearSelected, b.shieldSelected, b.swordSelected, b.bowSelected };
            for (int i = 0; i < 4; i++)
                UITheme.SetButtonBaseColor(autoTypeButtons[i], flags[i] ? UITheme.ButtonPrimary : UITheme.ButtonNeutral);
        }

        int qCount = b.recruitQueue.Count;
        bool hasActive = b.currentRecruitingType.HasValue;
        txtQueueStatus.text = (hasActive || qCount > 0)
            ? $"Warteschlange: {(hasActive ? 1 : 0) + qCount} Auftrag/Aufträge  <size=10.5><color=#94A3B8>(Klick = Abbruch)</color></size>"
            : "Warteschlange: Leer";

        int sig = (hasActive ? ((int)b.currentRecruitingType.Value + 1) * 1000 : 0) + qCount * 17;
        for (int i = 0; i < Mathf.Min(qCount, 6); i++) sig = sig * 31 + (int)b.recruitQueue[i];

        if (queueStrip != null && sig != lastQueueSignature)
        {
            lastQueueSignature = sig;
            for (int i = queueStrip.childCount - 1; i >= 0; i--) Destroy(queueStrip.GetChild(i).gameObject);

            if (hasActive)
            {
                Button activeSlot = UITheme.CreateButton(queueStrip, "ActiveSlot", "", UITheme.ButtonGold, UITheme.BorderGold, 10f, () =>
                {
                    if (currentBuilding != null) { currentBuilding.CancelActiveRecruit(); lastQueueSignature = -1; RefreshAll(); }
                });
                activeSlot.GetComponent<RectTransform>().sizeDelta = new Vector2(36f, 36f);
                Image ic = UITheme.CreateIcon(activeSlot.transform, "Icon", UITheme.GetSoldierIcon(b.currentRecruitingType.Value), 26f);
                ic.rectTransform.anchorMin = ic.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            }

            int shown = Mathf.Min(qCount, 7);
            for (int i = 0; i < shown; i++)
            {
                int slotIdx = i;
                Button qSlot = UITheme.CreateButton(queueStrip, "QSlot_" + i, "", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 10f, () =>
                {
                    if (currentBuilding != null && slotIdx < currentBuilding.recruitQueue.Count)
                    {
                        currentBuilding.CancelQueuedSoldier(slotIdx);
                        lastQueueSignature = -1;
                        RefreshAll();
                    }
                });
                qSlot.GetComponent<RectTransform>().sizeDelta = new Vector2(36f, 36f);
                Image ic = UITheme.CreateIcon(qSlot.transform, "Icon", UITheme.GetSoldierIcon(b.recruitQueue[i]), 26f);
                ic.rectTransform.anchorMin = ic.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            }
            queueStrip.gameObject.SetActive(hasActive || qCount > 0);
        }

        btnCancelQueue.gameObject.SetActive(hasActive || qCount > 0);
    }

    private void UpdateDemolishButtonText()
    {
        if (txtDemolish == null || currentBuilding == null) return;
        if (pendingDemolishConfirm)
        {
            txtDemolish.text = "WIRKLICH ABREISSEN?";
            UITheme.SetButtonBaseColor(btnDemolish, UITheme.AccentRedHi);
        }
        else
        {
            string refundNote = currentBuilding.IsConstructed() ? " (50%)" : " (100%)";
            txtDemolish.text = "ABREISSEN" + refundNote;
            UITheme.SetButtonBaseColor(btnDemolish, UITheme.ButtonDanger);
        }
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
            demolishConfirmExpiresAt = Time.unscaledTime + 5.0f;
            UpdateDemolishButtonText();
            return;
        }

        BuildingInstance toDestroy = currentBuilding;
        Hide();
        toDestroy.Demolish();
    }
}
