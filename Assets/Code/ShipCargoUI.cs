using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using TMPro;

/// <summary>
/// Overhauled Ship Cargo, Crew, Combat & Sailing Panel.
/// Fixes & Improvements:
/// - Exact offscreen hide coordinate (no 40px edge peeking!)
/// - Adds the missing "Material laden" button with scrollable resource selection modal (ScrollRect!)
/// - Fixes material load stack calculation (freeSlots * 16 instead of freeSlots!)
/// - Clicking any loaded cargo slot immediately unloads that slot!
/// - Live Ship HP bar & Military Ship cannon status badge
/// - Auto-hides cleanly if the ship is destroyed/sunk!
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

    private const float PanelWidth = 440f;
    private const float HiddenPosX = 470f;
    private const float VisiblePosX = -16f;

    private TextMeshProUGUI txtShipName;
    private TextMeshProUGUI txtShipRole;
    private Image hpFill;
    private TextMeshProUGUI txtHP;
    private TextMeshProUGUI txtCrewStatus;
    private TextMeshProUGUI txtCapacity;
    private RectTransform slotsContainer;
    private Button btnAutoBoardToggle;
    private TextMeshProUGUI txtAutoBoardToggle;

    // Sub-modal for choosing Soldier Type or Material to load
    private GameObject subModalRoot;
    private TextMeshProUGUI subModalTitle;
    private RectTransform subModalContent;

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

    public void ShowShipUI(Ship ship)
    {
        if (ship == null) return;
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

    public void NotifyShipDestroyed(Ship ship)
    {
        if (currentShip == ship) HideShipUI();
    }

    private void Update()
    {
        if (Voyage.Loading) return;
        if (panelRoot == null) return;

        if (isOpen && currentShip == null)
        {
            HideShipUI();
        }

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

        if (!isOpen || currentShip == null) return;

        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame &&
            !UITheme.IsTypingInInputField() &&
            (Player_UI.Instance == null || !Player_UI.Instance.IsBlockingModalOpen))
        {
            if (subModalRoot != null && subModalRoot.activeSelf) HideSubModal();
            else HideShipUI();
            return;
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

        panelRoot = UITheme.CreateRect("ShipCargoPanel", sideParent);
        panelRoot.anchorMin = new Vector2(1f, 1f);
        panelRoot.anchorMax = new Vector2(1f, 1f);
        panelRoot.pivot = new Vector2(1f, 1f);
        panelRoot.sizeDelta = new Vector2(PanelWidth, 650f);
        currentPosX = HiddenPosX;
        targetPosX = HiddenPosX;
        panelRoot.anchoredPosition = new Vector2(currentPosX, -82f);

        Image bg = UITheme.ApplyPanelStyle(panelRoot.gameObject, UITheme.PanelBg, UITheme.BorderGold);
        bg.raycastTarget = true;

        VerticalLayoutGroup vlg = panelRoot.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(18, 18, 16, 16);
        vlg.spacing = 10f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        // Header
        RectTransform hdr = UITheme.CreateRect("Header", panelRoot);
        hdr.gameObject.AddComponent<LayoutElement>().preferredHeight = 44f;
        HorizontalLayoutGroup hhlg = hdr.gameObject.AddComponent<HorizontalLayoutGroup>();
        hhlg.spacing = 8f;
        hhlg.childControlWidth = true;
        hhlg.childControlHeight = true;

        RectTransform titleCol = UITheme.CreateRect("TitleCol", hdr);
        titleCol.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
        VerticalLayoutGroup tvlg = titleCol.gameObject.AddComponent<VerticalLayoutGroup>();
        tvlg.childControlWidth = true;
        tvlg.childControlHeight = true;

        txtShipName = UITheme.CreateText(titleCol, "ShipName", "Schiff", 20f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        txtShipRole = UITheme.CreateText(titleCol, "ShipRole", "Handelsschiff", 13f, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft);

        Button closeBtn = UITheme.CreateButton(hdr, "Close", "X", UITheme.ButtonNeutral, UITheme.BorderSubtle, 15f, HideShipUI);
        closeBtn.gameObject.AddComponent<LayoutElement>().preferredWidth = 34f;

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

        // Crew & Capacity
        txtCrewStatus = UITheme.CreateText(panelRoot, "Crew", "Besatzung: Bereit", 13f, UITheme.TextPositive, TextAlignmentOptions.MidlineLeft);
        txtCrewStatus.gameObject.AddComponent<LayoutElement>().preferredHeight = 20f;

        txtCapacity = UITheme.CreateText(panelRoot, "Capacity", "Laderaum: 0 / 8 Slots (Klick auf Slot = Entladen)", 13f, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft);
        txtCapacity.gameObject.AddComponent<LayoutElement>().preferredHeight = 20f;

        // Cargo Grid inside ScrollRect
        RectTransform gridScroll = UITheme.CreateRect("CargoScroll", panelRoot);
        LayoutElement gridLe = gridScroll.gameObject.AddComponent<LayoutElement>();
        gridLe.flexibleHeight = 1f;
        gridLe.minHeight = 220f;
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
        glg.cellSize = new Vector2(88f, 64f);
        glg.spacing = new Vector2(8f, 8f);
        glg.padding = new RectOffset(10, 10, 10, 10);
        glg.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        glg.constraintCount = 4;

        slotsContainer.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        gsr.viewport = gridScroll;
        gsr.content = slotsContainer;

        // Auto-Board & Load All Nearby Soldiers Row
        RectTransform autoRow = UITheme.CreateRect("AutoBoardRow", panelRoot);
        autoRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 38f;
        HorizontalLayoutGroup abhlg = autoRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        abhlg.spacing = 8f;
        abhlg.childControlWidth = true;
        abhlg.childControlHeight = true;
        abhlg.childForceExpandWidth = true;

        btnAutoBoardToggle = UITheme.CreateButton(autoRow, "AutoBoardBtn", "AUTO-EINLADEN: AUS", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 12f, OnToggleAutoBoardClicked);
        txtAutoBoardToggle = btnAutoBoardToggle.GetComponentInChildren<TextMeshProUGUI>();
        UITheme.CreateButton(autoRow, "LoadAllNearBtn", "ALLE NAHEN LADEN", UITheme.ButtonPrimary, UITheme.BorderGoldSoft, 12f, OnLoadAllNearbyClicked);

        // Load Buttons Row (ALL 3: Soldiers, Builders, Material!)
        RectTransform loadRow = UITheme.CreateRect("LoadButtonsRow", panelRoot);
        loadRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 40f;
        HorizontalLayoutGroup lhlg = loadRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        lhlg.spacing = 8f;
        lhlg.childControlWidth = true;
        lhlg.childControlHeight = true;
        lhlg.childForceExpandWidth = true;

        UITheme.CreateButton(loadRow, "LoadSoldiersBtn", "+ Soldaten", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 13f, OpenLoadSoldierModal);
        UITheme.CreateButton(loadRow, "LoadBuilderBtn", "+ Bauarbeiter", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 13f, OnLoadBuilderClicked);
        UITheme.CreateButton(loadRow, "LoadMatBtn", "+ Material", UITheme.ButtonGold, UITheme.BorderGold, 13f, OpenLoadMaterialModal);

        // Action Row (Sail + Unload All)
        RectTransform actRow = UITheme.CreateRect("ActionRow", panelRoot);
        actRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 44f;
        HorizontalLayoutGroup ahlg = actRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        ahlg.spacing = 10f;
        ahlg.childControlWidth = true;
        ahlg.childControlHeight = true;
        ahlg.childForceExpandWidth = true;

        UITheme.CreateButton(actRow, "SailBtn", "SEGELN", UITheme.AccentBlue, UITheme.BorderGold, 15f, OnSailClicked);
        UITheme.CreateButton(actRow, "UnloadAllBtn", "ALLES AUSLADEN", UITheme.ButtonPrimary, UITheme.BorderGoldSoft, 14f, OnUnloadAllClicked);

        panelRoot.gameObject.SetActive(false);

        // Build Sub-Modal for Soldier / Material Loading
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

        RectTransform win = UITheme.CreateRect("SubModalWindow", root);
        win.anchorMin = new Vector2(0.5f, 0.5f);
        win.anchorMax = new Vector2(0.5f, 0.5f);
        win.pivot = new Vector2(0.5f, 0.5f);
        win.sizeDelta = new Vector2(440f, 420f);
        Image winImg = UITheme.ApplyPanelStyle(win.gameObject, UITheme.PanelBg, UITheme.BorderGold);
        winImg.raycastTarget = true;

        subModalTitle = UITheme.CreateText(win, "SubTitle", "LADEN", 18f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        subModalTitle.rectTransform.anchorMin = new Vector2(0f, 1f);
        subModalTitle.rectTransform.anchorMax = new Vector2(1f, 1f);
        subModalTitle.rectTransform.pivot = new Vector2(0.5f, 1f);
        subModalTitle.rectTransform.anchoredPosition = new Vector2(0f, -14f);
        subModalTitle.rectTransform.sizeDelta = new Vector2(-40f, 28f);

        Button closeBtn = UITheme.CreateButton(win, "CloseSub", "X", UITheme.ButtonDanger, UITheme.BorderSubtle, 14f, HideSubModal);
        RectTransform cRT = closeBtn.GetComponent<RectTransform>();
        cRT.anchorMin = new Vector2(1f, 1f);
        cRT.anchorMax = new Vector2(1f, 1f);
        cRT.pivot = new Vector2(1f, 1f);
        cRT.anchoredPosition = new Vector2(-12f, -12f);
        cRT.sizeDelta = new Vector2(30f, 30f);

        // Scrollable list inside SubModal (fixes 8-row overflow!)
        RectTransform scrollRT = UITheme.CreateRect("SubScroll", win);
        scrollRT.anchorMin = Vector2.zero;
        scrollRT.anchorMax = Vector2.one;
        scrollRT.offsetMin = new Vector2(16f, 16f);
        scrollRT.offsetMax = new Vector2(-16f, -52f);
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
        if (subModalRoot != null) subModalRoot.SetActive(false);
    }

    // ── Refresh Logic ────────────────────────────────────────────────────────

    private void RefreshHeaderStatsOnly()
    {
        if (currentShip == null) return;
        txtShipName.text = currentShip.GetShipName();
        txtShipRole.text = currentShip.IsMilitaryShip()
            ? "Kriegsschiff (Kanonen: 28 Dmg, Reichweite 16)"
            : $"Handelsschiff (Stufe {currentShip.shipLevel})";

        float pct = Mathf.Clamp01((float)currentShip.currentHP / Mathf.Max(1, currentShip.maxHP));
        hpFill.fillAmount = pct;
        hpFill.color = Color.Lerp(UITheme.AccentRedHi, UITheme.AccentGreenHi, pct);
        txtHP.text = $"{currentShip.currentHP} / {currentShip.maxHP} HP";

        txtCrewStatus.text = currentShip.HasCrew()
            ? "Besatzung: An Bord (Segelbereit)"
            : "Besatzung: Fehlt! (Benötigt 1 freien Bewohner)";
        txtCrewStatus.color = currentShip.HasCrew() ? UITheme.TextPositive : UITheme.TextNegative;

        txtCapacity.text = $"Laderaum: {currentShip.GetUsedSlotCount()} / {currentShip.GetSlotCount()} Slots  (Klick auf Slot = Entladen)";

        if (btnAutoBoardToggle != null && txtAutoBoardToggle != null)
        {
            bool on = currentShip.autoBoardNearbySoldiers;
            txtAutoBoardToggle.text = on ? "AUTO-EINLADEN: AN" : "AUTO-EINLADEN: AUS";
            UITheme.SetButtonBaseColor(btnAutoBoardToggle, on ? UITheme.ButtonGold : UITheme.ButtonNeutral);
        }
    }

    private void OnToggleAutoBoardClicked()
    {
        if (currentShip == null) return;
        currentShip.autoBoardNearbySoldiers = !currentShip.autoBoardNearbySoldiers;
        AudioManager.Instance?.PlaySelectSound();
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

        for (int i = slotsContainer.childCount - 1; i >= 0; i--)
        {
            Destroy(slotsContainer.GetChild(i).gameObject);
        }

        List<ShipSlot> slots = currentShip.GetAllSlots();
        for (int i = 0; i < slots.Count; i++)
        {
            int idx = i;
            ShipSlot s = slots[i];
            string label;
            Color bg;

            if (s.IsEmpty)
            {
                label = "Leer";
                bg = UITheme.PanelBg;
            }
            else if (s.content == ShipSlot.SlotContent.Material)
            {
                label = $"{s.resourceId}\n<b>x{s.amount}</b>";
                bg = UITheme.ButtonGold;
            }
            else if (s.content == ShipSlot.SlotContent.Builder)
            {
                label = "Bauarbeiter\n<b>1</b>";
                bg = UITheme.AccentBlue;
            }
            else
            {
                label = $"{Soldier.GetGermanTypeName(s.soldierType)}\n<b>1</b>";
                bg = UITheme.ButtonPrimary;
            }

            Button slotBtn = UITheme.CreateButton(slotsContainer, "Slot_" + idx, label, bg, UITheme.BorderSubtle, 11f, () =>
            {
                if (currentShip != null && !s.IsEmpty)
                {
                    if (!currentShip.RemoveSlotItem(idx))
                    {
                        NotificationManager.Instance?.Notify("unload_fail", "Fahre näher an Land, um Einheiten auszuladen!", 3f, NotificationType.Warning);
                        AudioManager.Instance?.PlayErrorSound();
                    }
                }
            });
            slotBtn.interactable = !s.IsEmpty;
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
        ClearSubModal();
        subModalTitle.text = "SOLDATEN AN BORD NEHMEN";

        SoldierType[] types = { SoldierType.Spear, SoldierType.Shield, SoldierType.Sword, SoldierType.Bow };
        foreach (SoldierType t in types)
        {
            SoldierType captured = t;
            Button btn = UITheme.CreateButton(subModalContent, "LoadSol_" + t, $"+1 {Soldier.GetGermanTypeName(t)} laden", UITheme.ButtonPrimary, UITheme.BorderGoldSoft, 14f, () =>
            {
                if (currentShip != null && currentShip.TryLoadSoldier(captured))
                {
                    RefreshAll();
                }
                else
                {
                    AudioManager.Instance?.PlayErrorSound();
                }
            });
            btn.gameObject.AddComponent<LayoutElement>().preferredHeight = 44f;
        }

        subModalRoot.SetActive(true);
    }

    private void OpenLoadMaterialModal()
    {
        if (currentShip == null || subModalRoot == null || Player_UI.Instance == null) return;
        ClearSubModal();
        subModalTitle.text = "ROHSTOFFE VERLADEN (bis 16 pro Slot)";

        (string id, string name)[] resources =
        {
            ("holz", "Holz"),
            ("stein", "Stein"),
            ("eisen", "Eisen"),
            ("gold", "Gold"),
            ("weizen", "Weizen"),
            ("fleisch", "Fleisch"),
            ("wüstenfrucht", "Wüstenfrucht")
        };

        foreach (var res in resources)
        {
            string resId = res.id;
            int stock = Player_UI.Instance.GetResource(resId);
            int maxLoadable = Mathf.Min(stock, Mathf.Min(16, currentShip.GetFreeCargoSpaceFor(resId)));

            Button btn = UITheme.CreateButton(subModalContent, "LoadMat_" + resId,
                $"{res.name}  (Vorrat: {stock})   ->   +{Mathf.Max(0, maxLoadable)} laden",
                maxLoadable > 0 ? UITheme.ButtonGold : UITheme.ButtonDisabled,
                UITheme.BorderGoldSoft, 14f, () =>
                {
                    if (currentShip == null || ResourceManager.Instance == null) return;
                    int curStock = Player_UI.Instance.GetResource(resId);
                    int toLoad = Mathf.Min(curStock, Mathf.Min(16, currentShip.GetFreeCargoSpaceFor(resId)));
                    int loaded = currentShip.LoadMaterialUpTo(resId, toLoad);
                    if (loaded > 0)
                    {
                        ResourceManager.Instance.SpendResource(resId, loaded);
                        OpenLoadMaterialModal();
                    }
                    else
                    {
                        AudioManager.Instance?.PlayErrorSound();
                    }
                });
            btn.interactable = maxLoadable > 0;
            btn.gameObject.AddComponent<LayoutElement>().preferredHeight = 42f;
        }

        subModalRoot.SetActive(true);
    }

    private void ClearSubModal()
    {
        for (int i = subModalContent.childCount - 1; i >= 0; i--)
        {
            Destroy(subModalContent.GetChild(i).gameObject);
        }
    }

    private void OnSailClicked()
    {
        if (currentShip == null || ShipSailingMode.Instance == null) return;
        ShipSailingMode.Instance.EnableSailingMode(currentShip);
    }

    private void OnUnloadAllClicked()
    {
        if (currentShip == null) return;
        currentShip.UnloadAllToIsland();
    }
}
