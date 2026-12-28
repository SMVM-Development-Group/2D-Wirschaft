using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using TMPro;

/// <summary>
/// Flagship Responsive 3-Tier Weapon Forge Modal ("Waffenschmiede"):
/// - Dynamically fits inside any screen/window size with generous margins (ZERO border clipping!)
/// - 4 Weapon Tabs (Speer, Schild, Schwert, Bogen) with portraits & active tier tags
/// - Responsive 2x2 flexible card rows (never overflows the window!)
/// - 1 Path per weapon empire-wide (Stufe I -> II -> III) + high-cost 2-click Reforge ("Umschmieden")!
/// </summary>
public class WeaponForgeUI : MonoBehaviour
{
    public static WeaponForgeUI Instance { get; private set; }

    private GameObject modalRoot;
    private RectTransform windowRT;
    private UIPanelAnimator animator;
    private SoldierType selectedWeapon = SoldierType.Bow;
    private readonly Button[] tabButtons = new Button[4];
    private readonly TextMeshProUGUI[] tabLabels = new TextMeshProUGUI[4];
    private RectTransform cardsRowTop;
    private RectTransform cardsRowBot;
    private readonly List<CardRefs> activeCards = new List<CardRefs>();
    private float liveRefreshTimer;
    private WeaponMod pendingReforgeConfirm = WeaponMod.None;
    private float pendingReforgeExpiresAt;

    private class CardRefs
    {
        public WeaponMod mod;
        public Image borderImg;
        public TextMeshProUGUI badgeLbl;
        public TextMeshProUGUI prosLbl;
        public TextMeshProUGUI consLbl;
        public RectTransform costRow;
        public Button equipBtn;
        public TextMeshProUGUI equipLbl;
        public Button upgradeBtn;
        public TextMeshProUGUI upgradeLbl;
    }

    public bool IsOpen => animator != null ? animator.IsShowing : (modalRoot != null && modalRoot.activeSelf);

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else if (Instance != this) { Destroy(gameObject); return; }
    }

    private void Start()
    {
        BuildUI();
        WeaponUpgradeSystem.OnForgeChanged += OnForgeChanged;
    }

    private void OnDestroy()
    {
        WeaponUpgradeSystem.OnForgeChanged -= OnForgeChanged;
        if (Instance == this) Instance = null;
    }

    private void OnForgeChanged()
    {
        if (IsOpen) RefreshAll();
    }

    private void Update()
    {
        if (!IsOpen) return;

        FitWindowToViewport();

        if (!UITheme.WasEscapeConsumedThisFrame && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            UITheme.ConsumeEscapeThisFrame();
            Close();
            return;
        }

        if (pendingReforgeConfirm != WeaponMod.None && Time.unscaledTime >= pendingReforgeExpiresAt)
        {
            pendingReforgeConfirm = WeaponMod.None;
            RefreshCardStates();
        }

        liveRefreshTimer += Time.unscaledDeltaTime;
        if (liveRefreshTimer >= 0.40f)
        {
            liveRefreshTimer = 0f;
            RefreshCardStates();
        }
    }

    private void FitWindowToViewport()
    {
        if (windowRT == null || modalRoot == null) return;
        RectTransform parentRT = modalRoot.GetComponent<RectTransform>();
        if (parentRT == null) return;
        float availW = parentRT.rect.width;
        float availH = parentRT.rect.height;
        if (availW <= 100f || availH <= 100f) return;

        float w = Mathf.Clamp(availW - 64f, 520f, 960f);
        float h = Mathf.Clamp(availH - 96f, 440f, 680f);
        if (Mathf.Abs(windowRT.sizeDelta.x - w) > 1f || Mathf.Abs(windowRT.sizeDelta.y - h) > 1f)
        {
            windowRT.sizeDelta = new Vector2(w, h);
        }
    }

    public void Open(SoldierType initialWeapon = SoldierType.Bow)
    {
        if (modalRoot == null) BuildUI();
        if (modalRoot == null) return;

        selectedWeapon = initialWeapon;
        pendingReforgeConfirm = WeaponMod.None;
        Player_UI.Instance?.CloseAllModalsExcept("forge");
        FitWindowToViewport();
        if (animator != null) animator.ShowAnimated();
        else modalRoot.SetActive(true);
        RefreshAll();
        AudioManager.Instance?.PlaySelectSound();
    }

    public void Close()
    {
        if (modalRoot == null || !modalRoot.activeSelf) return;
        pendingReforgeConfirm = WeaponMod.None;
        if (animator != null) animator.HideAnimated();
        else modalRoot.SetActive(false);
        AudioManager.Instance?.PlaySelectSound();
    }

    private static void MakeAutoFit(TextMeshProUGUI txt, float minSize, float maxSize, bool wrap = false)
    {
        if (txt == null) return;
        txt.enableAutoSizing = true;
        txt.fontSizeMin = minSize;
        txt.fontSizeMax = maxSize;
        txt.textWrappingMode = wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
        txt.overflowMode = TextOverflowModes.Ellipsis;
    }

    private void BuildUI()
    {
        if (modalRoot != null || Player_UI.Instance == null || Player_UI.Instance.LayerModals == null) return;

        RectTransform root = UITheme.CreateRect("WeaponForgeModal", Player_UI.Instance.LayerModals);
        modalRoot = root.gameObject;
        root.anchorMin = Vector2.zero;
        root.anchorMax = Vector2.one;
        root.offsetMin = Vector2.zero;
        root.offsetMax = Vector2.zero;

        Image dim = modalRoot.AddComponent<Image>();
        dim.color = UITheme.BackdropDim;
        Button bgClose = modalRoot.AddComponent<Button>();
        bgClose.transition = Selectable.Transition.None;
        bgClose.onClick.AddListener(Close);
        animator = modalRoot.AddComponent<UIPanelAnimator>();

        RectTransform win = UITheme.CreateRect("ForgeWindow", root);
        windowRT = win;
        win.anchorMin = new Vector2(0.5f, 0.5f);
        win.anchorMax = new Vector2(0.5f, 0.5f);
        win.pivot = new Vector2(0.5f, 0.5f);
        win.sizeDelta = new Vector2(940f, 660f);
        Image winImg = UITheme.ApplyPanelStyle(win.gameObject, UITheme.PanelBg, UITheme.BorderGold);
        winImg.raycastTarget = true;
        animator.windowTarget = win;

        VerticalLayoutGroup vlg = win.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(20, 20, 16, 16);
        vlg.spacing = 10f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        // Header Row
        RectTransform hdr = UITheme.CreateRect("Header", win);
        LayoutElement hdrLe = hdr.gameObject.AddComponent<LayoutElement>();
        hdrLe.minHeight = 48f;
        hdrLe.preferredHeight = 48f;
        hdrLe.flexibleHeight = 0f;
        HorizontalLayoutGroup hhlg = hdr.gameObject.AddComponent<HorizontalLayoutGroup>();
        hhlg.spacing = 12f;
        hhlg.childAlignment = TextAnchor.MiddleLeft;
        hhlg.childControlWidth = true;
        hhlg.childControlHeight = true;
        hhlg.childForceExpandWidth = false;
        hhlg.childForceExpandHeight = false;

        RectTransform titleCol = UITheme.CreateRect("TitleCol", hdr);
        LayoutElement tcLe = titleCol.gameObject.AddComponent<LayoutElement>();
        tcLe.minWidth = 0f;
        tcLe.preferredWidth = 0f;
        tcLe.flexibleWidth = 1f;
        tcLe.preferredHeight = 48f;
        VerticalLayoutGroup tvlg = titleCol.gameObject.AddComponent<VerticalLayoutGroup>();
        tvlg.childControlWidth = true;
        tvlg.childControlHeight = true;
        tvlg.childForceExpandWidth = true;
        tvlg.childForceExpandHeight = false;
        tvlg.childAlignment = TextAnchor.MiddleLeft;
        tvlg.spacing = 2f;

        TextMeshProUGUI titleTxt = UITheme.CreateText(titleCol, "Title", "WAFFENSCHMIEDE — SPEZIALISIERUNGS-PFADE (STUFE I–III)", 20f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        titleTxt.gameObject.AddComponent<LayoutElement>().preferredHeight = 26f;
        MakeAutoFit(titleTxt, 13f, 20f, false);
        TextMeshProUGUI subTxt = UITheme.CreateText(titleCol, "Sub", "1 Pfad pro Waffe fürs ganze Reich (Stufe I–III) · Teures Umschmieden erlaubt späten Konter-Wechsel!", 12f, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft);
        subTxt.gameObject.AddComponent<LayoutElement>().preferredHeight = 18f;
        MakeAutoFit(subTxt, 9.5f, 12f, false);

        Button closeBtn = UITheme.CreateButton(hdr, "CloseBtn", "X", UITheme.ButtonDanger, UITheme.BorderGoldSoft, 15f, Close);
        LayoutElement cle = closeBtn.gameObject.AddComponent<LayoutElement>();
        cle.minWidth = 36f;
        cle.preferredWidth = 36f;
        cle.minHeight = 36f;
        cle.preferredHeight = 36f;

        GameObject div = UITheme.CreateDivider(win);
        LayoutElement divLe = UITheme.GetOrAdd<LayoutElement>(div);
        divLe.minHeight = 2f;
        divLe.preferredHeight = 2f;
        divLe.flexibleHeight = 0f;

        // 4 Equal-Width Weapon Tabs
        RectTransform tabsRow = UITheme.CreateRect("WeaponTabs", win);
        LayoutElement tabsLe = tabsRow.gameObject.AddComponent<LayoutElement>();
        tabsLe.minHeight = 50f;
        tabsLe.preferredHeight = 50f;
        tabsLe.flexibleHeight = 0f;
        HorizontalLayoutGroup thlg = tabsRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        thlg.spacing = 8f;
        thlg.childControlWidth = true;
        thlg.childControlHeight = true;
        thlg.childForceExpandWidth = true;
        thlg.childForceExpandHeight = true;

        SoldierType[] order = { SoldierType.Spear, SoldierType.Shield, SoldierType.Sword, SoldierType.Bow };
        for (int i = 0; i < order.Length; i++)
        {
            SoldierType st = order[i];
            Button tb = UITheme.CreateButton(tabsRow, "Tab_" + st, "", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 12.5f, () =>
            {
                selectedWeapon = st;
                pendingReforgeConfirm = WeaponMod.None;
                RefreshAll();
                AudioManager.Instance?.PlaySelectSound();
            });
            LayoutElement tabBtnLe = tb.gameObject.AddComponent<LayoutElement>();
            tabBtnLe.minWidth = 0f;
            tabBtnLe.preferredWidth = 0f;
            tabBtnLe.flexibleWidth = 1f;
            HorizontalLayoutGroup bHlg = tb.gameObject.AddComponent<HorizontalLayoutGroup>();
            bHlg.padding = new RectOffset(10, 8, 4, 4);
            bHlg.spacing = 8f;
            bHlg.childAlignment = TextAnchor.MiddleLeft;
            bHlg.childControlWidth = true;
            bHlg.childControlHeight = true;
            bHlg.childForceExpandWidth = false;
            bHlg.childForceExpandHeight = false;

            UITheme.CreateIcon(tb.transform, "Ico", UITheme.GetSoldierIcon(st), 26f);
            TextMeshProUGUI lbl = UITheme.CreateText(tb.transform, "Lbl", Soldier.GetGermanTypeName(st), 12f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            LayoutElement lblLe = lbl.gameObject.AddComponent<LayoutElement>();
            lblLe.minWidth = 0f;
            lblLe.preferredWidth = 0f;
            lblLe.flexibleWidth = 1f;
            lblLe.preferredHeight = 36f;
            MakeAutoFit(lbl, 9.5f, 12.5f, true);

            tabButtons[i] = tb;
            tabLabels[i] = lbl;
        }

        // Responsive 2x2 Flexible Card Rows (NEVER clips window edges at any resolution!)
        RectTransform rowsContainer = UITheme.CreateRect("CardsContainer", win);
        rowsContainer.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
        VerticalLayoutGroup rvlg = rowsContainer.gameObject.AddComponent<VerticalLayoutGroup>();
        rvlg.spacing = 12f;
        rvlg.childControlWidth = true;
        rvlg.childControlHeight = true;
        rvlg.childForceExpandWidth = true;
        rvlg.childForceExpandHeight = true;

        cardsRowTop = CreateCardRow(rowsContainer, "CardsRowTop");
        cardsRowBot = CreateCardRow(rowsContainer, "CardsRowBot");

        modalRoot.SetActive(false);
    }

    private static RectTransform CreateCardRow(Transform parent, string name)
    {
        RectTransform row = UITheme.CreateRect(name, parent);
        row.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
        HorizontalLayoutGroup hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        hlg.spacing = 12f;
        hlg.childControlWidth = true;
        hlg.childControlHeight = true;
        hlg.childForceExpandWidth = true;
        hlg.childForceExpandHeight = true;
        return row;
    }

    private void RefreshAll()
    {
        if (cardsRowTop == null || cardsRowBot == null) return;

        SoldierType[] order = { SoldierType.Spear, SoldierType.Shield, SoldierType.Sword, SoldierType.Bow };
        for (int i = 0; i < order.Length; i++)
        {
            SoldierType st = order[i];
            WeaponMod active = WeaponUpgradeSystem.GetActiveMod(st);
            int tier = WeaponUpgradeSystem.GetActiveTier(st);
            var spec = WeaponUpgradeSystem.GetEffectiveSpec(active, tier);
            string hex = ColorUtility.ToHtmlStringRGB(spec.accentColor);
            string tag = active == WeaponMod.None ? "Standard" : $"{spec.shortTag} {WeaponUpgradeSystem.TierToRoman(tier)}";
            if (tabLabels[i] != null)
            {
                tabLabels[i].text = $"<b>{Soldier.GetGermanTypeName(st)}</b>\n<size=10.5><color=#{hex}>{tag}</color></size>";
            }
            if (tabButtons[i] != null)
            {
                UITheme.SetButtonBaseColor(tabButtons[i], st == selectedWeapon ? UITheme.ButtonGold : UITheme.ButtonNeutral);
            }
        }

        activeCards.Clear();
        for (int i = cardsRowTop.childCount - 1; i >= 0; i--) Destroy(cardsRowTop.GetChild(i).gameObject);
        for (int i = cardsRowBot.childCount - 1; i >= 0; i--) Destroy(cardsRowBot.GetChild(i).gameObject);

        WeaponMod[] mods = WeaponUpgradeSystem.GetModsForWeapon(selectedWeapon);
        for (int i = 0; i < mods.Length; i++)
        {
            CreateUpgradeCard(mods[i], i < 2 ? cardsRowTop : cardsRowBot);
        }
        RefreshCardStates();
    }

    private void CreateUpgradeCard(WeaponMod mod, Transform rowParent)
    {
        var baseSpec = WeaponUpgradeSystem.GetSpec(mod);
        RectTransform card = UITheme.CreateRect("Card_" + mod, rowParent);
        LayoutElement cardLe = card.gameObject.AddComponent<LayoutElement>();
        cardLe.minWidth = 0f;
        cardLe.preferredWidth = 0f;
        cardLe.flexibleWidth = 1f;
        Image borderImg = UITheme.ApplyPanelStyle(card.gameObject, UITheme.CardBg, UITheme.BorderSubtle, true);

        VerticalLayoutGroup vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(14, 14, 10, 10);
        vlg.spacing = 6f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        // Title + Tier Badge Row
        RectTransform topRow = UITheme.CreateRect("TopRow", card);
        LayoutElement topRowLe = topRow.gameObject.AddComponent<LayoutElement>();
        topRowLe.minHeight = 24f;
        topRowLe.preferredHeight = 24f;
        topRowLe.flexibleHeight = 0f;
        HorizontalLayoutGroup thlg = topRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        thlg.spacing = 6f;
        thlg.childAlignment = TextAnchor.MiddleLeft;
        thlg.childControlWidth = true;
        thlg.childControlHeight = true;
        thlg.childForceExpandWidth = false;

        TextMeshProUGUI nameTxt = UITheme.CreateText(topRow, "Name", baseSpec.displayName, 15.5f, baseSpec.accentColor, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        LayoutElement nle = nameTxt.gameObject.AddComponent<LayoutElement>();
        nle.minWidth = 0f;
        nle.preferredWidth = 0f;
        nle.flexibleWidth = 1f;
        MakeAutoFit(nameTxt, 11.5f, 15.5f, false);

        TextMeshProUGUI badgeTxt = UITheme.CreateText(topRow, "Badge", "WÄHLBAR", 11f, UITheme.TextGold, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
        LayoutElement ble = badgeTxt.gameObject.AddComponent<LayoutElement>();
        ble.minWidth = 96f;
        ble.preferredWidth = 136f;
        ble.flexibleWidth = 0f;
        MakeAutoFit(badgeTxt, 9f, 11.5f, false);

        // Pros Box
        TextMeshProUGUI prosTxt = UITheme.CreateText(card, "Pros", "", 12f, UITheme.TextPrimary, TextAlignmentOptions.TopLeft);
        LayoutElement ple = prosTxt.gameObject.AddComponent<LayoutElement>();
        ple.minHeight = 34f;
        ple.preferredHeight = 40f;
        ple.flexibleHeight = 1f;
        MakeAutoFit(prosTxt, 9.5f, 12f, true);

        // Cons Box
        TextMeshProUGUI consTxt = UITheme.CreateText(card, "Cons", "", 11.5f, UITheme.TextSecondary, TextAlignmentOptions.TopLeft);
        LayoutElement cle2 = consTxt.gameObject.AddComponent<LayoutElement>();
        cle2.minHeight = 26f;
        cle2.preferredHeight = 32f;
        cle2.flexibleHeight = 0.8f;
        MakeAutoFit(consTxt, 9.5f, 11.5f, true);

        // Real Resource Icon Cost Strip
        RectTransform costRow = UITheme.CreateRect("CostRow", card);
        LayoutElement costRowLe = costRow.gameObject.AddComponent<LayoutElement>();
        costRowLe.minHeight = 24f;
        costRowLe.preferredHeight = 24f;
        costRowLe.flexibleHeight = 0f;
        HorizontalLayoutGroup chlg = costRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        chlg.spacing = 6f;
        chlg.childAlignment = TextAnchor.MiddleLeft;
        chlg.childControlWidth = true;
        chlg.childControlHeight = true;
        chlg.childForceExpandWidth = false;

        // Bottom Button Row cleanly padded inside the card
        RectTransform btnRow = UITheme.CreateRect("BtnRow", card);
        LayoutElement btnRowLe = btnRow.gameObject.AddComponent<LayoutElement>();
        btnRowLe.minHeight = 36f;
        btnRowLe.preferredHeight = 36f;
        btnRowLe.flexibleHeight = 0f;
        HorizontalLayoutGroup bhlg = btnRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        bhlg.spacing = 8f;
        bhlg.childControlWidth = true;
        bhlg.childControlHeight = true;
        bhlg.childForceExpandWidth = true;

        Button equipBtn = UITheme.CreateButton(btnRow, "EquipBtn", "AUSRÜSTEN", UITheme.AccentBlue, UITheme.BorderGoldSoft, 12f, () =>
        {
            WeaponUpgradeSystem.EquipMod(selectedWeapon, mod, refitExistingArmy: true);
            RefreshAll();
        });
        TextMeshProUGUI equipLbl = equipBtn.GetComponentInChildren<TextMeshProUGUI>();
        MakeAutoFit(equipLbl, 9.5f, 12f, false);

        Button upgradeBtn = UITheme.CreateButton(btnRow, "UpgradeBtn", "SCHMIEDEN", UITheme.ButtonPrimary, UITheme.BorderGold, 12f, () =>
        {
            if (WeaponUpgradeSystem.IsPathLockedOut(mod))
            {
                if (pendingReforgeConfirm == mod && Time.unscaledTime < pendingReforgeExpiresAt)
                {
                    pendingReforgeConfirm = WeaponMod.None;
                    if (WeaponUpgradeSystem.TryReforgeToMod(mod)) RefreshAll();
                }
                else
                {
                    pendingReforgeConfirm = mod;
                    pendingReforgeExpiresAt = Time.unscaledTime + 5.0f;
                    AudioManager.Instance?.PlaySelectSound();
                    RefreshCardStates();
                }
                return;
            }
            pendingReforgeConfirm = WeaponMod.None;
            if (WeaponUpgradeSystem.TryUpgradeMod(mod))
            {
                RefreshAll();
            }
        });
        TextMeshProUGUI upgradeLbl = upgradeBtn.GetComponentInChildren<TextMeshProUGUI>();
        MakeAutoFit(upgradeLbl, 9.5f, 12f, false);

        activeCards.Add(new CardRefs
        {
            mod = mod,
            borderImg = borderImg,
            badgeLbl = badgeTxt,
            prosLbl = prosTxt,
            consLbl = consTxt,
            costRow = costRow,
            equipBtn = equipBtn,
            equipLbl = equipLbl,
            upgradeBtn = upgradeBtn,
            upgradeLbl = upgradeLbl
        });
    }

    private void PopulateCostRow(RectTransform row, WeaponMod mod, int nextTier)
    {
        for (int i = row.childCount - 1; i >= 0; i--)
        {
            Destroy(row.GetChild(i).gameObject);
        }

        if (mod == WeaponMod.None)
        {
            WeaponMod committed = WeaponUpgradeSystem.GetCommittedMod(selectedWeapon);
            string msg = committed == WeaponMod.None
                ? "<color=#94A3B8>Standard-Ausrüstung · Wähle einen Spezialisierungs-Pfad</color>"
                : $"<color=#F5D06A>Ersetzt durch: {WeaponUpgradeSystem.GetSpec(committed).displayName}</color>";
            var info = UITheme.CreateText(row, "Info", msg, 11f, UITheme.TextMuted, TextAlignmentOptions.MidlineLeft);
            MakeAutoFit(info, 9f, 11f, false);
            return;
        }

        bool isReforge = WeaponUpgradeSystem.IsPathLockedOut(mod);
        if (!isReforge && nextTier > WeaponUpgradeSystem.MaxTier)
        {
            var maxT = UITheme.CreateText(row, "MaxInfo", "<color=#F5D06A><b>[III] MAXIMALE STUFE ERREICHT</b></color>", 11.5f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft);
            MakeAutoFit(maxT, 9.5f, 11.5f, false);
            return;
        }

        string prefix = isReforge
            ? "Umschm.:"
            : (nextTier == 1 ? "Stufe I:" : $"St. {WeaponUpgradeSystem.TierToRoman(nextTier)}:");
        var pLbl = UITheme.CreateText(row, "Prefix", prefix, 11f, isReforge ? UITheme.TextWarning : UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        pLbl.textWrappingMode = TextWrappingModes.NoWrap;

        int w, st, ir, g, fr;
        if (isReforge) WeaponUpgradeSystem.GetReforgeCost(mod, out w, out st, out ir, out g, out fr);
        else WeaponUpgradeSystem.GetUpgradeCost(mod, nextTier, out w, out st, out ir, out g, out fr);

        void AddCostChip(string resId, int amount)
        {
            if (amount <= 0) return;
            int have = Player_UI.Instance != null ? Player_UI.Instance.GetResource(resId) : 0;
            bool ok = have >= amount;

            RectTransform chip = UITheme.CreateRect("Chip_" + resId, row);
            HorizontalLayoutGroup h = chip.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 2f;
            h.childAlignment = TextAnchor.MiddleCenter;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = false;

            Sprite spr = UITheme.GetResourceIcon(resId);
            if (spr != null) UITheme.CreateIcon(chip, "Ico", spr, 16f);

            TextMeshProUGUI num = UITheme.CreateText(chip, "Val", amount.ToString(), 12f, ok ? UITheme.TextPositive : UITheme.TextNegative, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            num.textWrappingMode = TextWrappingModes.NoWrap;
        }

        AddCostChip("holz", w);
        AddCostChip("stein", st);
        AddCostChip("eisen", ir);
        AddCostChip("gold", g);
        AddCostChip("wüstenfrucht", fr);
    }

    private void RefreshCardStates()
    {
        WeaponMod currentActive = WeaponUpgradeSystem.GetActiveMod(selectedWeapon);
        for (int i = 0; i < activeCards.Count; i++)
        {
            var c = activeCards[i];
            int lvl = WeaponUpgradeSystem.GetLevel(c.mod);
            int displayTier = Mathf.Max(1, lvl);
            bool isActive = currentActive == c.mod;
            bool isStandard = c.mod == WeaponMod.None;
            bool lockedOut = WeaponUpgradeSystem.IsPathLockedOut(c.mod);
            WeaponMod committed = WeaponUpgradeSystem.GetCommittedMod(selectedWeapon);

            string tierSuffix = !isStandard ? $" <color=#F5D06A>(St. {WeaponUpgradeSystem.TierToRoman(displayTier)})</color>" : "";
            c.prosLbl.text = $"<color=#6FE38B><b>+ VORTEILE{tierSuffix}:</b></color> {WeaponUpgradeSystem.FormatPros(c.mod, displayTier)}";
            c.consLbl.text = $"<color=#F87171><b>- NACHTEILE:</b></color> {WeaponUpgradeSystem.FormatCons(c.mod, displayTier)}";

            if (isStandard)
            {
                c.badgeLbl.text = committed == WeaponMod.None ? "AKTIV" : "ERSETZT";
                c.badgeLbl.color = committed == WeaponMod.None ? UITheme.TextGold : UITheme.TextMuted;
            }
            else if (lockedOut)
            {
                c.badgeLbl.text = "UMSCHMIEDBAR";
                c.badgeLbl.color = UITheme.TextWarning;
            }
            else if (lvl == 0)
            {
                c.badgeLbl.text = "WÄHLBAR";
                c.badgeLbl.color = UITheme.TextSecondary;
            }
            else
            {
                string tierDots = lvl == 1 ? "[I / III]" : (lvl == 2 ? "[II / III]" : "[III / III]");
                c.badgeLbl.text = $"STUFE {WeaponUpgradeSystem.TierToRoman(lvl)} {tierDots}";
                c.badgeLbl.color = UITheme.TextGold;
            }

            PopulateCostRow(c.costRow, c.mod, isStandard ? 0 : lvl + 1);

            if (isStandard)
            {
                c.upgradeBtn.gameObject.SetActive(false);
                c.equipBtn.gameObject.SetActive(true);
                c.equipBtn.interactable = false;
                c.equipLbl.text = committed == WeaponMod.None ? "AKTIVE STANDARD-WAFFE" : $"ERSETZT ({WeaponUpgradeSystem.GetSpec(committed).shortTag.ToUpperInvariant()})";
                UITheme.SetButtonBaseColor(c.equipBtn, committed == WeaponMod.None ? UITheme.ButtonGold : UITheme.ButtonDisabled);
            }
            else if (lockedOut)
            {
                c.equipBtn.gameObject.SetActive(false);
                c.upgradeBtn.gameObject.SetActive(true);
                bool affordReforge = WeaponUpgradeSystem.CanAffordReforge(c.mod);
                bool confirming = pendingReforgeConfirm == c.mod && Time.unscaledTime < pendingReforgeExpiresAt;
                c.upgradeBtn.interactable = affordReforge;
                c.upgradeLbl.text = !affordReforge
                    ? "UMSCHMIEDEN (ROHSTOFFE FEHLEN)"
                    : (confirming ? "BESTÄTIGEN (ALT VERFÄLLT!)" : "UMSCHMIEDEN → STUFE I");
                UITheme.SetButtonBaseColor(c.upgradeBtn,
                    !affordReforge ? UITheme.ButtonDisabled : (confirming ? UITheme.ButtonDanger : UITheme.AccentAmber));
            }
            else if (lvl == 0)
            {
                c.equipBtn.gameObject.SetActive(false);
                c.upgradeBtn.gameObject.SetActive(true);
                bool afford = WeaponUpgradeSystem.CanAffordNextTier(c.mod);
                c.upgradeBtn.interactable = afford;
                c.upgradeLbl.text = afford ? "WÄHLEN & SCHMIEDEN (ST. I)" : "ZU WENIG ROHSTOFFE";
                UITheme.SetButtonBaseColor(c.upgradeBtn, afford ? UITheme.ButtonPrimary : UITheme.ButtonDisabled);
            }
            else if (lvl < WeaponUpgradeSystem.MaxTier)
            {
                c.equipBtn.gameObject.SetActive(false);
                c.upgradeBtn.gameObject.SetActive(true);
                bool afford = WeaponUpgradeSystem.CanAffordNextTier(c.mod);
                c.upgradeBtn.interactable = afford;
                string nextR = WeaponUpgradeSystem.TierToRoman(lvl + 1);
                c.upgradeLbl.text = afford ? $"UPGRADE → STUFE {nextR}" : $"STUFE {nextR} (ROHSTOFFE FEHLEN)";
                UITheme.SetButtonBaseColor(c.upgradeBtn, afford ? UITheme.ButtonGold : UITheme.ButtonDisabled);
            }
            else
            {
                c.equipBtn.gameObject.SetActive(false);
                c.upgradeBtn.gameObject.SetActive(true);
                c.upgradeBtn.interactable = false;
                c.upgradeLbl.text = "MAXIMALE STUFE III AKTIV";
                UITheme.SetButtonBaseColor(c.upgradeBtn, UITheme.ButtonGold);
            }

            if (c.borderImg != null)
            {
                c.borderImg.color = isActive
                    ? new Color(0.18f, 0.21f, 0.28f, 0.96f)
                    : (lockedOut ? new Color(0.08f, 0.09f, 0.12f, 0.82f) : UITheme.CardBg);
            }
        }
    }
}
