using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using TMPro;

/// <summary>
/// Flagship Ship Cargo, Crew, Combat & Sailing Drawer:
/// - Safely anchored below ClockPanel (-148) and above MinimapFrame (+232) -> ZERO overlap at any aspect ratio!
/// - Ship Portrait thumbnail + Construction Progress state for unbuilt ships
/// - Resource & Unit ICONS inside every cargo slot (no clipped lowercase text!)
/// - Clean OnDestroy event cleanup, Escape consumption guard, IsSubModalOpen integration + UIPanelAnimator
/// - In-place Material Modal updates (preserves ScrollRect position while loading multiple stacks!)
/// - Nearby available soldier counts + guard/auto-collapse on Sail
/// </summary>
public class ShipCargoUI : MonoBehaviour
{
    public static ShipCargoUI Instance;

    private Ship currentShip;
    private RectTransform panelRoot;
    private float currentPosX;
    private float targetPosX;
    private bool isOpen;
    private float refreshTimer;

    private const float PanelWidth = 432f;
    private const float HiddenPosX = 464f;
    private const float VisiblePosX = -16f;

    private Image portraitImage;
    private TextMeshProUGUI txtShipName;
    private TextMeshProUGUI txtShipRole;
    private Image hpFill;
    private TextMeshProUGUI txtHP;
    private GameObject buildProgBoxGO;
    private Image buildProgFill;
    private TextMeshProUGUI txtBuildProg;
    private TextMeshProUGUI txtCrewStatus;
    private TextMeshProUGUI txtCapacity;
    private GameObject cargoScrollGO;
    private RectTransform slotsContainer;
    private GameObject controlsGroupGO;
    private Button btnAutoBoardToggle;
    private TextMeshProUGUI txtAutoBoardToggle;
    private Button btnRepair;
    private TextMeshProUGUI txtRepair;
    private Button btnSail;
    private Button btnAttack;
    private Button btnExplore;
    private TextMeshProUGUI txtExplore;

    // Sub-modal for choosing Soldier Type or Material to load
    private GameObject subModalRoot;
    private UIPanelAnimator subModalAnimator;
    private TextMeshProUGUI subModalTitle;
    private RectTransform subModalContent;
    private readonly Dictionary<string, (Button btn, TextMeshProUGUI lbl)> materialRows = new Dictionary<string, (Button, TextMeshProUGUI)>();
    private readonly Dictionary<SoldierType, (Button btn, TextMeshProUGUI lbl)> soldierRows = new Dictionary<SoldierType, (Button, TextMeshProUGUI)>();
    private bool subModalShowingMaterials;

    public bool IsVisible => isOpen;
    public Ship CurrentShip => isOpen ? currentShip : null;
    public bool IsSubModalOpen => subModalAnimator != null ? subModalAnimator.IsShowing : (subModalRoot != null && subModalRoot.activeSelf);

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }
    }

    private void OnDestroy()
    {
        if (currentShip != null)
            currentShip.OnCargoChanged -= RefreshAll;
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        EnsureUI();
    }

    public void ShowShipUI(Ship ship)
    {
        if (ship == null || !ship.isLocal) return;
        EnsureUI();
        if (panelRoot == null) return;

        if (currentShip != null)
        {
            currentShip.OnCargoChanged -= RefreshAll;
            currentShip.SetSelected(false);
        }

        currentShip = ship;
        currentShip.SetSelected(true);
        currentShip.OnCargoChanged += RefreshAll;

        isOpen = true;
        targetPosX = VisiblePosX;
        panelRoot.gameObject.SetActive(true);
        HideSubModal();
        RefreshAll();
    }

    public void HideShipUI()
    {
        if (currentShip != null)
        {
            currentShip.OnCargoChanged -= RefreshAll;
            currentShip.SetSelected(false);
            currentShip = null;
        }

        HideSubModal();
        isOpen = false;
        targetPosX = HiddenPosX;
    }

    public void CloseSubModal() => HideSubModal();

    public void NotifyShipDestroyed(Ship ship)
    {
        if (currentShip == ship) HideShipUI();
    }

    private void Update()
    {
        if (Voyage.Loading) return;
        if (panelRoot == null) return;

        if (isOpen && currentShip == null) HideShipUI();

        if (panelRoot.gameObject.activeSelf)
        {
            currentPosX = Mathf.Lerp(currentPosX, targetPosX, Mathf.Min(1f, Time.unscaledDeltaTime * 16f));
            panelRoot.offsetMin = new Vector2(currentPosX - PanelWidth, 232f);
            panelRoot.offsetMax = new Vector2(currentPosX, -148f);

            if (!isOpen && Mathf.Abs(currentPosX - HiddenPosX) < 4f)
            {
                currentPosX = HiddenPosX;
                panelRoot.offsetMin = new Vector2(currentPosX - PanelWidth, 232f);
                panelRoot.offsetMax = new Vector2(currentPosX, -148f);
                panelRoot.gameObject.SetActive(false);
                return;
            }
        }

        if (!isOpen || currentShip == null) return;

        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame &&
            !UITheme.WasEscapeConsumedThisFrame &&
            !UITheme.IsTypingInInputField())
        {
            if (IsSubModalOpen)
            {
                UITheme.ConsumeEscapeThisFrame();
                HideSubModal();
                return;
            }
            if (Player_UI.Instance == null || !Player_UI.Instance.IsBlockingModalOpen)
            {
                UITheme.ConsumeEscapeThisFrame();
                HideShipUI();
                return;
            }
        }

        refreshTimer += Time.unscaledDeltaTime;
        if (refreshTimer >= 0.35f)
        {
            refreshTimer = 0f;
            RefreshHeaderStatsOnly();
        }
    }

    // ── UI Construction ──────────────────────────────────────────────────────

    private void EnsureUI()
    {
        if (panelRoot != null) return;

        Transform sideParent = Player_UI.Instance != null ? Player_UI.Instance.LayerSidePanels : null;
        Transform modalParent = Player_UI.Instance != null ? Player_UI.Instance.LayerModals : null;
        if (sideParent == null)
        {
            Canvas canvas = FindAnyObjectByType<Canvas>();
            if (canvas == null) return;
            sideParent = canvas.transform;
            modalParent = canvas.transform;
        }

        // Stretched safely between ClockPanel (-148) and MinimapFrame (+232)!
        panelRoot = UITheme.CreateRect("ShipCargoPanel", sideParent);
        panelRoot.anchorMin = new Vector2(1f, 0f);
        panelRoot.anchorMax = new Vector2(1f, 1f);
        panelRoot.pivot = new Vector2(1f, 0.5f);
        currentPosX = HiddenPosX;
        targetPosX = HiddenPosX;
        panelRoot.offsetMin = new Vector2(currentPosX - PanelWidth, 232f);
        panelRoot.offsetMax = new Vector2(currentPosX, -148f);

        Image bg = UITheme.ApplyPanelStyle(panelRoot.gameObject, UITheme.PanelBg, UITheme.BorderGold);
        bg.raycastTarget = true;

        VerticalLayoutGroup vlg = panelRoot.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(16, 16, 14, 14);
        vlg.spacing = 8f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        // Header with Ship Portrait
        RectTransform hdr = UITheme.CreateRect("Header", panelRoot);
        hdr.gameObject.AddComponent<LayoutElement>().preferredHeight = 52f;
        HorizontalLayoutGroup hhlg = hdr.gameObject.AddComponent<HorizontalLayoutGroup>();
        hhlg.spacing = 10f;
        hhlg.childAlignment = TextAnchor.MiddleLeft;
        hhlg.childControlWidth = true;
        hhlg.childControlHeight = true;
        hhlg.childForceExpandWidth = false;

        RectTransform portBox = UITheme.CreateRect("ShipPortrait", hdr);
        LayoutElement pLE = portBox.gameObject.AddComponent<LayoutElement>();
        pLE.preferredWidth = 48f;
        pLE.minWidth = 48f;
        pLE.preferredHeight = 48f;
        UITheme.ApplyPanelStyle(portBox.gameObject, UITheme.PanelBgDeep, UITheme.BorderGoldSoft, true);
        RectTransform pImgRT = UITheme.CreateRect("Img", portBox);
        pImgRT.anchorMin = Vector2.zero;
        pImgRT.anchorMax = Vector2.one;
        pImgRT.offsetMin = new Vector2(4f, 4f);
        pImgRT.offsetMax = new Vector2(-4f, -4f);
        portraitImage = pImgRT.gameObject.AddComponent<Image>();
        portraitImage.preserveAspect = true;
        portraitImage.raycastTarget = false;

        RectTransform titleCol = UITheme.CreateRect("TitleCol", hdr);
        titleCol.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
        VerticalLayoutGroup tvlg = titleCol.gameObject.AddComponent<VerticalLayoutGroup>();
        tvlg.childControlWidth = true;
        tvlg.childControlHeight = true;

        txtShipName = UITheme.CreateText(titleCol, "ShipName", "Schiff", 18.5f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        txtShipRole = UITheme.CreateText(titleCol, "ShipRole", "Handelsschiff", 12.5f, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft);

        Button closeBtn = UITheme.CreateButton(hdr, "Close", "×", UITheme.ButtonNeutral, UITheme.BorderSubtle, 14f, HideShipUI);
        LayoutElement cLE = closeBtn.gameObject.AddComponent<LayoutElement>();
        cLE.preferredWidth = 34f;
        cLE.minWidth = 34f;
        cLE.preferredHeight = 34f;

        // HP Bar
        RectTransform hpBg = UITheme.CreateRect("ShipHPBG", panelRoot);
        hpBg.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;
        UITheme.ApplyPanelStyle(hpBg.gameObject, UITheme.PanelBgDeep, UITheme.BorderSubtle, true);

        RectTransform hpFillRT = UITheme.CreateRect("Fill", hpBg);
        hpFillRT.anchorMin = Vector2.zero;
        hpFillRT.anchorMax = Vector2.one;
        hpFillRT.offsetMin = new Vector2(2f, 2f);
        hpFillRT.offsetMax = new Vector2(-2f, -2f);
        hpFill = hpFillRT.gameObject.AddComponent<Image>();
        hpFill.sprite = UITheme.GlossyBarSprite;
        hpFill.type = Image.Type.Filled;
        hpFill.fillMethod = Image.FillMethod.Horizontal;
        hpFill.color = UITheme.AccentGreenHi;

        txtHP = UITheme.CreateText(hpBg, "HP", "200 / 200 HP", 12f, UITheme.TextPrimary, TextAlignmentOptions.Center, FontStyles.Bold);
        txtHP.rectTransform.anchorMin = Vector2.zero;
        txtHP.rectTransform.anchorMax = Vector2.one;
        txtHP.rectTransform.offsetMin = Vector2.zero;
        txtHP.rectTransform.offsetMax = Vector2.zero;

        btnRepair = UITheme.CreateButton(panelRoot, "RepairShip", "Reparieren", UITheme.ButtonPrimary,
            UITheme.BorderGoldSoft, 13f, () =>
            {
                if (currentShip == null) return;
                currentShip.ToggleRepair();
                RefreshHeaderStatsOnly();
            });
        btnRepair.gameObject.AddComponent<LayoutElement>().preferredHeight = 38f;
        txtRepair = btnRepair.GetComponentInChildren<TextMeshProUGUI>();

        // Construction Progress Bar (shown only while unbuilt!)
        RectTransform progBox = UITheme.CreateRect("BuildProgBox", panelRoot);
        buildProgBoxGO = progBox.gameObject;
        progBox.gameObject.AddComponent<LayoutElement>().preferredHeight = 28f;
        UITheme.ApplyPanelStyle(progBox.gameObject, UITheme.PanelBgDeep, UITheme.BorderGoldSoft, true);

        RectTransform bpFillRT = UITheme.CreateRect("Fill", progBox);
        bpFillRT.anchorMin = Vector2.zero;
        bpFillRT.anchorMax = Vector2.one;
        bpFillRT.offsetMin = new Vector2(2f, 2f);
        bpFillRT.offsetMax = new Vector2(-2f, -2f);
        buildProgFill = bpFillRT.gameObject.AddComponent<Image>();
        buildProgFill.sprite = UITheme.GlossyBarSprite;
        buildProgFill.type = Image.Type.Filled;
        buildProgFill.fillMethod = Image.FillMethod.Horizontal;
        buildProgFill.color = UITheme.AccentBlueHi;

        txtBuildProg = UITheme.CreateText(progBox, "Lbl", "Im Bau: 0%", 12f, UITheme.TextPrimary, TextAlignmentOptions.Center, FontStyles.Bold);
        txtBuildProg.rectTransform.anchorMin = Vector2.zero;
        txtBuildProg.rectTransform.anchorMax = Vector2.one;
        txtBuildProg.rectTransform.offsetMin = Vector2.zero;
        txtBuildProg.rectTransform.offsetMax = Vector2.zero;

        // Crew & Capacity
        txtCrewStatus = UITheme.CreateText(panelRoot, "Crew", "Besatzung: Bereit", 12.5f, UITheme.TextPositive, TextAlignmentOptions.MidlineLeft);
        txtCrewStatus.gameObject.AddComponent<LayoutElement>().preferredHeight = 18f;

        txtCapacity = UITheme.CreateText(panelRoot, "Capacity", "Laderaum: 0 / 8 Slots", 12.5f, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft);
        txtCapacity.gameObject.AddComponent<LayoutElement>().preferredHeight = 18f;

        // Cargo Grid inside ScrollRect
        RectTransform gridScroll = UITheme.CreateRect("CargoScroll", panelRoot);
        cargoScrollGO = gridScroll.gameObject;
        LayoutElement gridLe = gridScroll.gameObject.AddComponent<LayoutElement>();
        gridLe.flexibleHeight = 1f;
        gridLe.minHeight = 150f;
        UITheme.ApplyPanelStyle(gridScroll.gameObject, UITheme.PanelBgDeep, UITheme.BorderSubtle, true);
        gridScroll.gameObject.AddComponent<RectMask2D>();

        ScrollRect gsr = gridScroll.gameObject.AddComponent<ScrollRect>();
        UITheme.ConfigureScrollRect(gsr);

        slotsContainer = UITheme.CreateRect("SlotsGrid", gridScroll);
        slotsContainer.anchorMin = new Vector2(0f, 1f);
        slotsContainer.anchorMax = new Vector2(1f, 1f);
        slotsContainer.pivot = new Vector2(0.5f, 1f);
        slotsContainer.anchoredPosition = Vector2.zero;
        slotsContainer.sizeDelta = Vector2.zero;

        GridLayoutGroup glg = slotsContainer.gameObject.AddComponent<GridLayoutGroup>();
        glg.cellSize = new Vector2(88f, 66f);
        glg.spacing = new Vector2(7f, 7f);
        glg.padding = new RectOffset(9, 9, 9, 9);
        glg.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        glg.constraintCount = 4;

        slotsContainer.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        gsr.viewport = gridScroll;
        gsr.content = slotsContainer;

        // Controls Container (hidden while unbuilt)
        RectTransform ctrlGroup = UITheme.CreateRect("ControlsGroup", panelRoot);
        controlsGroupGO = ctrlGroup.gameObject;
        VerticalLayoutGroup cvlg = ctrlGroup.gameObject.AddComponent<VerticalLayoutGroup>();
        cvlg.spacing = 7f;
        cvlg.childControlWidth = true;
        cvlg.childControlHeight = true;
        cvlg.childForceExpandWidth = true;

        // Auto-Board & Load All Nearby Row
        RectTransform autoRow = UITheme.CreateRect("AutoBoardRow", ctrlGroup);
        autoRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 36f;
        HorizontalLayoutGroup abhlg = autoRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        abhlg.spacing = 8f;
        abhlg.childControlWidth = true;
        abhlg.childControlHeight = true;
        abhlg.childForceExpandWidth = true;

        btnAutoBoardToggle = UITheme.CreateButton(autoRow, "AutoBoardBtn", "Automatisch laden aus", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 11.5f, OnToggleAutoBoardClicked);
        txtAutoBoardToggle = btnAutoBoardToggle.GetComponentInChildren<TextMeshProUGUI>();
        UITheme.CreateButton(autoRow, "LoadAllNearBtn", "Alle in der Nähe laden", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 11.5f, OnLoadAllNearbyClicked);

        // Load Buttons Row
        RectTransform loadRow = UITheme.CreateRect("LoadButtonsRow", ctrlGroup);
        loadRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 38f;
        HorizontalLayoutGroup lhlg = loadRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        lhlg.spacing = 7f;
        lhlg.childControlWidth = true;
        lhlg.childControlHeight = true;
        lhlg.childForceExpandWidth = true;

        UITheme.CreateButton(loadRow, "LoadSoldiersBtn", "+ Soldaten", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 12.5f, OpenLoadSoldierModal);
        UITheme.CreateButton(loadRow, "LoadBuilderBtn", "+ Bauarbeiter", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 12.5f, OnLoadBuilderClicked);
        UITheme.CreateButton(loadRow, "LoadMatBtn", "+ Material", UITheme.ButtonGold, UITheme.BorderGold, 12.5f, OpenLoadMaterialModal);

        // Sailing and cargo actions
        RectTransform actRow = UITheme.CreateRect("ActionRow", ctrlGroup);
        actRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 42f;
        HorizontalLayoutGroup ahlg = actRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        ahlg.spacing = 8f;
        ahlg.childControlWidth = true;
        ahlg.childControlHeight = true;
        ahlg.childForceExpandWidth = true;

        btnSail = UITheme.CreateButton(actRow, "SailBtn", "Segeln", UITheme.AccentBlue, UITheme.BorderGold, 14.5f, OnSailClicked);
        btnAttack = UITheme.CreateButton(actRow, "AttackBtn", "Angreifen", UITheme.ButtonDanger, UITheme.BorderGold, 12f, () =>
        {
            if (currentShip == null || ShipSailingMode.Instance == null) return;
            Ship target = currentShip;
            HideShipUI();
            ShipSailingMode.Instance.EnableSailingMode(target, attackPier: true);
        });
        btnExplore = UITheme.CreateButton(actRow, "ExploreBtn", "Erkunden", UITheme.ButtonNeutral, UITheme.BorderGold, 13f, () =>
        {
            if (currentShip == null) return;
            currentShip.ToggleExploration();
            RefreshHeaderStatsOnly();
        });
        txtExplore = btnExplore.GetComponentInChildren<TextMeshProUGUI>();
        UITheme.CreateButton(actRow, "UnloadAllBtn", "Alles ausladen", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 11.5f, OnUnloadAllClicked);

        panelRoot.gameObject.SetActive(false);
        BuildSubModal(modalParent);
    }

    private void BuildSubModal(Transform parent)
    {
        RectTransform root = UITheme.CreateRect("ShipSubModal_Root", parent);
        subModalRoot = root.gameObject;
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = Vector2.zero;
        root.offsetMax = Vector2.zero;

        Image dim = subModalRoot.AddComponent<Image>();
        dim.color = UITheme.BackdropDim;
        Button bgBtn = subModalRoot.AddComponent<Button>();
        bgBtn.transition = Selectable.Transition.None;
        bgBtn.onClick.AddListener(HideSubModal);

        subModalAnimator = subModalRoot.AddComponent<UIPanelAnimator>();

        RectTransform win = UITheme.CreateRect("SubModalWindow", root);
        win.anchorMin = new Vector2(0.5f, 0.5f);
        win.anchorMax = new Vector2(0.5f, 0.5f);
        win.pivot = new Vector2(0.5f, 0.5f);
        win.sizeDelta = new Vector2(468f, 444f);
        Image winImg = UITheme.ApplyPanelStyle(win.gameObject, UITheme.PanelBg, UITheme.BorderGold);
        winImg.raycastTarget = true;
        subModalAnimator.windowTarget = win;

        // Clean title that stops well before the [X] button (zero overlap!)
        subModalTitle = UITheme.CreateText(win, "SubTitle", "Laden", 17f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        subModalTitle.rectTransform.anchorMin = new Vector2(0f, 1f);
        subModalTitle.rectTransform.anchorMax = new Vector2(1f, 1f);
        subModalTitle.rectTransform.pivot = new Vector2(0f, 1f);
        subModalTitle.rectTransform.offsetMin = new Vector2(18f, -44f);
        subModalTitle.rectTransform.offsetMax = new Vector2(-54f, -12f);

        Button closeBtn = UITheme.CreateButton(win, "CloseSub", "×", UITheme.ButtonNeutral, UITheme.BorderSubtle, 14f, HideSubModal);
        RectTransform cRT = closeBtn.GetComponent<RectTransform>();
        cRT.anchorMin = new Vector2(1f, 1f);
        cRT.anchorMax = new Vector2(1f, 1f);
        cRT.pivot = new Vector2(1f, 1f);
        cRT.anchoredPosition = new Vector2(-12f, -12f);
        cRT.sizeDelta = new Vector2(32f, 32f);

        RectTransform scrollRT = UITheme.CreateRect("SubScroll", win);
        scrollRT.anchorMin = Vector2.zero;
        scrollRT.anchorMax = Vector2.one;
        scrollRT.offsetMin = new Vector2(16f, 16f);
        scrollRT.offsetMax = new Vector2(-16f, -54f);
        UITheme.ApplyPanelStyle(scrollRT.gameObject, UITheme.PanelBgDeep, UITheme.BorderSubtle, true);
        scrollRT.gameObject.AddComponent<RectMask2D>();

        ScrollRect sr = scrollRT.gameObject.AddComponent<ScrollRect>();
        UITheme.ConfigureScrollRect(sr);

        subModalContent = UITheme.CreateRect("SubContent", scrollRT);
        subModalContent.anchorMin = new Vector2(0f, 1f);
        subModalContent.anchorMax = new Vector2(1f, 1f);
        subModalContent.pivot = new Vector2(0.5f, 1f);
        subModalContent.anchoredPosition = Vector2.zero;
        subModalContent.sizeDelta = Vector2.zero;

        VerticalLayoutGroup vlg = subModalContent.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(10, 10, 10, 10);
        vlg.spacing = 8f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        subModalContent.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        sr.viewport = scrollRT;
        sr.content = subModalContent;

        subModalRoot.SetActive(false);
    }

    private void HideSubModal()
    {
        if (subModalAnimator != null && subModalAnimator.IsShowing) subModalAnimator.HideAnimated();
        else if (subModalRoot != null) subModalRoot.SetActive(false);
    }

    // ── Refresh Logic ────────────────────────────────────────────────────────

    private void RefreshHeaderStatsOnly()
    {
        if (currentShip == null) return;
        txtShipName.text = currentShip.GetShipName();
        txtShipRole.text = currentShip.IsMilitaryShip()
            ? $"Kriegsschiff  ·  Kanonen: {currentShip.CannonDamage} Dmg, Reichw. {currentShip.CannonRange:0}"
            : $"Handelsschiff  ·  Stufe {currentShip.shipLevel}";

        if (portraitImage != null)
        {
            Sprite spr = currentShip.shipLevel >= 3
                ? SettlementArt.Get(SettlementArt.Tile.Flagship)
                : (currentShip.shipLevel == 2 ? SettlementArt.Get(SettlementArt.Tile.Brig) : SettlementArt.Get(SettlementArt.Tile.Sloop));
            portraitImage.sprite = spr ?? UITheme.GetUiIcon("icon_anchor");
        }

        float pct = Mathf.Clamp01((float)currentShip.currentHP / Mathf.Max(1, currentShip.maxHP));
        hpFill.fillAmount = pct;
        hpFill.color = Color.Lerp(UITheme.AccentRedHi, UITheme.AccentGreenHi, pct);
        txtHP.text = $"{currentShip.currentHP} / {currentShip.maxHP} HP";

        bool built = currentShip.IsConstructed();
        BuildingInstance bi = currentShip.GetComponent<BuildingInstance>();
        bool damaged = built && bi != null && bi.CanRepair();
        btnRepair.gameObject.SetActive(damaged);
        if (damaged)
        {
            btnRepair.interactable = currentShip.GetRepairAction(out string label);
            txtRepair.text = label;
            UITheme.SetButtonBaseColor(btnRepair, btnRepair.interactable ? UITheme.ButtonPrimary : UITheme.ButtonDisabled);
        }
        if (buildProgBoxGO != null) buildProgBoxGO.SetActive(!built);
        if (!built && bi != null)
        {
            buildProgFill.fillAmount = bi.ConstructionProgress;
            txtBuildProg.text = $"Schiffsbau: {Mathf.RoundToInt(bi.ConstructionProgress * 100f)}%  ({bi.GetAssignedWorkerCount()} Arbeiter)";
        }

        if (cargoScrollGO != null) cargoScrollGO.SetActive(built);
        if (controlsGroupGO != null) controlsGroupGO.SetActive(built);

        txtCrewStatus.text = !built
            ? "Status: Schiff wird noch am Steg gebaut …"
            : (currentShip.HasCrew() ? PointerInput.Mobile ? "Besatzung an Bord. Segeln wählen und Wasser antippen." : "Besatzung: An Bord (Segelbereit · Rechtsklick auf Wasser)" : "Für die Besatzung fehlt ein freier Bewohner.");
        txtCrewStatus.color = !built ? UITheme.TextWarning : (currentShip.HasCrew() ? UITheme.TextPositive : UITheme.TextNegative);

        txtCapacity.gameObject.SetActive(built);
        txtCapacity.text = $"Laderaum: {currentShip.GetUsedSlotCount()} / {currentShip.GetSlotCount()} Plätze belegt. Zum Entladen Platz wählen.";

        if (btnSail != null)
        {
            bool canSail = built && currentShip.HasCrew();
            btnSail.interactable = canSail;
            btnAttack.gameObject.SetActive(currentShip.IsMilitaryShip());
            btnAttack.interactable = canSail;
            bool exploring = currentShip.IsExploring;
            btnExplore.interactable = canSail || exploring;
            txtExplore.text = exploring ? "Stopp" : "Erkunden";
            UITheme.SetButtonBaseColor(btnExplore, exploring ? UITheme.ButtonGold :
                canSail ? UITheme.ButtonNeutral : UITheme.ButtonDisabled);
            UITheme.SetButtonBaseColor(btnSail, canSail ? UITheme.AccentBlue : UITheme.ButtonDisabled);
        }

        if (btnAutoBoardToggle != null && txtAutoBoardToggle != null)
        {
            bool on = currentShip.autoBoardNearbySoldiers;
            txtAutoBoardToggle.text = on ? "Automatisch laden an" : "Automatisch laden aus";
            UITheme.SetButtonBaseColor(btnAutoBoardToggle, on ? UITheme.ButtonGold : UITheme.ButtonNeutral);
        }

        if (IsSubModalOpen)
        {
            if (subModalShowingMaterials) UpdateMaterialRowsInPlace();
            else UpdateSoldierRowsInPlace();
        }
    }

    private void OnToggleAutoBoardClicked()
    {
        if (currentShip == null) return;
        currentShip.autoBoardNearbySoldiers = !currentShip.autoBoardNearbySoldiers;
        if (currentShip.autoBoardNearbySoldiers)
        {
            currentShip.LoadAllNearbySoldiers(7.5f, silentIfEmpty: true);
            NotificationManager.Instance?.Notify("auto_board", "Auto-Einladen AN: Soldaten in Schiffsnähe steigen automatisch ein!", 3.5f, NotificationType.Info);
        }
        RefreshAll();
    }

    private void OnLoadAllNearbyClicked()
    {
        if (currentShip == null) return;
        currentShip.LoadAllNearbySoldiers(26f, silentIfEmpty: false);
        RefreshAll();
    }

    private void RefreshAll()
    {
        if (currentShip == null || slotsContainer == null) return;
        RefreshHeaderStatsOnly();
        if (!currentShip.IsConstructed()) return;

        for (int i = slotsContainer.childCount - 1; i >= 0; i--)
        {
            Destroy(slotsContainer.GetChild(i).gameObject);
        }

        List<ShipSlot> slots = currentShip.GetAllSlots();
        for (int i = 0; i < slots.Count; i++)
        {
            int idx = i;
            ShipSlot s = slots[i];
            if (s.IsEmpty)
            {
                // Empty lightweight card without UIButtonPolish overhead
                RectTransform emptyRT = UITheme.CreateRect("EmptySlot_" + idx, slotsContainer);
                UITheme.ApplyPanelStyle(emptyRT.gameObject, UITheme.PanelBg, new Color(0.32f, 0.38f, 0.48f, 0.35f), true);
                TextMeshProUGUI eLbl = UITheme.CreateText(emptyRT, "Lbl", "Leer", 11f, UITheme.TextMuted, TextAlignmentOptions.Center);
                eLbl.rectTransform.anchorMin = Vector2.zero;
                eLbl.rectTransform.anchorMax = Vector2.one;
                continue;
            }

            Sprite icon;
            string caption;
            Color bg;

            if (s.content == ShipSlot.SlotContent.Material)
            {
                icon = UITheme.GetResourceIcon(s.resourceId);
                string shortRes = s.resourceId == "wüstenfrucht" ? "Frucht" : UITheme.GetResourceDisplayName(s.resourceId);
                caption = $"{shortRes} <b>x{s.amount}</b>";
                bg = UITheme.ButtonGold;
            }
            else if (s.content == ShipSlot.SlotContent.Builder)
            {
                icon = UITheme.GetUiIcon("icon_worker");
                caption = "<b>Bauarbeiter</b>";
                bg = UITheme.AccentBlue;
            }
            else
            {
                icon = UITheme.GetSoldierIcon(s.soldierType);
                caption = $"<b>{Soldier.GetGermanTypeName(s.soldierType)}</b>";
                bg = UITheme.ButtonPrimary;
            }

            Button slotBtn = UITheme.CreateButton(slotsContainer, "Slot_" + idx, "", bg, UITheme.BorderGoldSoft, 10.5f, () =>
            {
                if (currentShip != null && !s.IsEmpty)
                {
                    if (!currentShip.RemoveSlotItem(idx))
                    {
                        NotificationManager.Instance?.Notify("unload_fail", "Fahre näher an eine Küste oder einen Steg, um auszuladen!", 3f, NotificationType.Warning);
                        AudioManager.Instance?.PlayErrorSound();
                    }
                }
            });

            VerticalLayoutGroup svlg = slotBtn.gameObject.AddComponent<VerticalLayoutGroup>();
            svlg.padding = new RectOffset(4, 4, 6, 4);
            svlg.spacing = 2f;
            svlg.childAlignment = TextAnchor.MiddleCenter;
            svlg.childControlWidth = true;
            svlg.childControlHeight = false;

            if (icon != null) UITheme.CreateIcon(slotBtn.transform, "Icon", icon, 28f);
            TextMeshProUGUI cLbl = UITheme.CreateText(slotBtn.transform, "Cap", caption, 10.5f, UITheme.TextPrimary, TextAlignmentOptions.Center);
            cLbl.enableAutoSizing = true;
            cLbl.fontSizeMin = 8.5f;
            cLbl.fontSizeMax = 10.5f;
            cLbl.textWrappingMode = TextWrappingModes.NoWrap;
            cLbl.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;
        }
    }

    // ── Button Handlers ──────────────────────────────────────────────────────

    private void OnLoadBuilderClicked()
    {
        if (currentShip == null) return;
        if (!currentShip.TryLoadBuilder()) AudioManager.Instance?.PlayErrorSound();
    }

    private void OpenLoadSoldierModal()
    {
        if (currentShip == null || subModalRoot == null) return;
        subModalShowingMaterials = false;
        ClearSubModal();
        soldierRows.Clear();
        subModalTitle.text = "Soldaten an Bord nehmen";

        SoldierType[] types = { SoldierType.Spear, SoldierType.Shield, SoldierType.Sword, SoldierType.Bow };
        foreach (SoldierType t in types)
        {
            SoldierType captured = t;
            Button btn = UITheme.CreateButton(subModalContent, "LoadSol_" + t, "", UITheme.ButtonPrimary, UITheme.BorderGoldSoft, 13.5f, () =>
            {
                if (currentShip != null && currentShip.TryLoadSoldier(captured))
                {
                    RefreshAll();
                    UpdateSoldierRowsInPlace();
                }
                else
                {
                    AudioManager.Instance?.PlayErrorSound();
                }
            });
            btn.gameObject.AddComponent<LayoutElement>().preferredHeight = 48f;
            HorizontalLayoutGroup hlg = btn.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(12, 12, 6, 6);
            hlg.spacing = 12f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;

            UITheme.CreateIcon(btn.transform, "Icon", UITheme.GetSoldierIcon(t), 30f);
            TextMeshProUGUI lbl = UITheme.CreateText(btn.transform, "Lbl", "", 13.5f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            lbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            soldierRows[t] = (btn, lbl);
        }

        UpdateSoldierRowsInPlace();
        subModalAnimator.ShowAnimated();
    }

    private void UpdateSoldierRowsInPlace()
    {
        if (currentShip == null) return;
        bool hasSlot = currentShip.GetFreeSlotCount() > 0;
        foreach (var kvp in soldierRows)
        {
            int near = currentShip.CountNearbySoldiers(kvp.Key, 35f);
            bool ok = hasSlot && near > 0;
            kvp.Value.btn.interactable = ok;
            UITheme.SetButtonBaseColor(kvp.Value.btn, ok ? UITheme.ButtonPrimary : UITheme.ButtonDisabled);
            kvp.Value.lbl.text = $"+1 {Soldier.GetGermanTypeName(kvp.Key)}   <color=#CBD5E1>({near} in Nähe)</color>";
        }
    }

    private void OpenLoadMaterialModal()
    {
        if (currentShip == null || subModalRoot == null || Player_UI.Instance == null) return;
        subModalShowingMaterials = true;
        ClearSubModal();
        materialRows.Clear();
        subModalTitle.text = "Rohstoffe laden (16 pro Platz)";

        string[] resources = { "holz", "stein", "eisen", "gold", "weizen", "fleisch", "wüstenfrucht" };
        foreach (string resId in resources)
        {
            string captured = resId;
            Button btn = UITheme.CreateButton(subModalContent, "LoadMat_" + resId, "", UITheme.ButtonGold, UITheme.BorderGoldSoft, 13.5f, () =>
            {
                if (currentShip == null || ResourceManager.Instance == null || Player_UI.Instance == null) return;
                if (!currentShip.IsNearFriendlyCoastOrPier())
                {
                    NotificationManager.Instance?.Notify("load_coast", "Schiff muss an einer eigenen Küste oder einem Steg liegen!", 3f, NotificationType.Warning);
                    AudioManager.Instance?.PlayErrorSound();
                    return;
                }
                int curStock = Player_UI.Instance.GetResource(captured);
                int toLoad = Mathf.Min(curStock, Mathf.Min(16, currentShip.GetFreeCargoSpaceFor(captured)));
                int loaded = currentShip.LoadMaterialUpTo(captured, toLoad);
                if (loaded > 0)
                {
                    ResourceManager.Instance.SpendResource(captured, loaded);
                    UpdateMaterialRowsInPlace();
                }
                else
                {
                    AudioManager.Instance?.PlayErrorSound();
                }
            });
            btn.gameObject.AddComponent<LayoutElement>().preferredHeight = 44f;
            HorizontalLayoutGroup hlg = btn.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(12, 12, 6, 6);
            hlg.spacing = 12f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = false;

            UITheme.CreateIcon(btn.transform, "Icon", UITheme.GetResourceIcon(resId), 26f);
            TextMeshProUGUI lbl = UITheme.CreateText(btn.transform, "Lbl", "", 13.5f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            lbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
            materialRows[resId] = (btn, lbl);
        }

        UpdateMaterialRowsInPlace();
        subModalAnimator.ShowAnimated();
    }

    // Updates in-place so ScrollRect position NEVER jumps back to the top!
    private void UpdateMaterialRowsInPlace()
    {
        if (currentShip == null || Player_UI.Instance == null) return;
        foreach (var kvp in materialRows)
        {
            string resId = kvp.Key;
            int stock = Player_UI.Instance.GetResource(resId);
            int maxLoadable = Mathf.Min(stock, Mathf.Min(16, currentShip.GetFreeCargoSpaceFor(resId)));
            kvp.Value.btn.interactable = maxLoadable > 0;
            UITheme.SetButtonBaseColor(kvp.Value.btn, maxLoadable > 0 ? UITheme.ButtonGold : UITheme.ButtonDisabled);
            kvp.Value.lbl.text = $"{UITheme.GetResourceDisplayName(resId)}  <color=#CBD5E1>(Vorrat: {stock})</color>   ·   +{Mathf.Max(0, maxLoadable)} laden";
        }
    }

    private void ClearSubModal()
    {
        for (int i = subModalContent.childCount - 1; i >= 0; i--)
            Destroy(subModalContent.GetChild(i).gameObject);
    }

    private void OnSailClicked()
    {
        if (currentShip == null || ShipSailingMode.Instance == null) return;
        if (!currentShip.IsConstructed() || !currentShip.HasCrew())
        {
            NotificationManager.Instance?.Notify("sail_no_crew", "Schiff benötigt eine fertige Hülle und Besatzung zum Segeln!", 3f, NotificationType.Warning);
            AudioManager.Instance?.PlayErrorSound();
            return;
        }
        Ship target = currentShip;
        HideShipUI();
        ShipSailingMode.Instance.EnableSailingMode(target);
    }

    private void OnUnloadAllClicked()
    {
        if (currentShip == null) return;
        currentShip.UnloadAllToIsland();
    }
}
