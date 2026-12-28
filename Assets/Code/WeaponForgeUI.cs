using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using TMPro;

/// <summary>
/// Flagship 3-Tier Weapon Forge Modal ("Waffenschmiede"):
/// - 4 Weapon Tabs (Speer, Schild, Schwert, Bogen) with unit portraits & active tier badges
/// - 4 Cards per weapon (Standard + 3 Forges, each upgradeable from Stufe I -> II -> III!)
/// - Real resource icon cost row (green = affordable, red = missing!)
/// - Separate Equip + Upgrade buttons so you can switch OR level up any specialization cleanly!
/// </summary>
public class WeaponForgeUI : MonoBehaviour
{
    public static WeaponForgeUI Instance { get; private set; }

    private GameObject modalRoot;
    private UIPanelAnimator animator;
    private SoldierType selectedWeapon = SoldierType.Bow;
    private readonly Button[] tabButtons = new Button[4];
    private readonly TextMeshProUGUI[] tabLabels = new TextMeshProUGUI[4];
    private RectTransform cardsGrid;
    private readonly List<CardRefs> activeCards = new List<CardRefs>();
    private float liveRefreshTimer;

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

        if (!UITheme.WasEscapeConsumedThisFrame && Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            UITheme.ConsumeEscapeThisFrame();
            Close();
            return;
        }

        liveRefreshTimer += Time.unscaledDeltaTime;
        if (liveRefreshTimer >= 0.40f)
        {
            liveRefreshTimer = 0f;
            RefreshCardStates();
        }
    }

    public void Open(SoldierType initialWeapon = SoldierType.Bow)
    {
        if (modalRoot == null) BuildUI();
        if (modalRoot == null) return;

        selectedWeapon = initialWeapon;
        if (animator != null) animator.ShowAnimated();
        else modalRoot.SetActive(true);
        RefreshAll();
        AudioManager.Instance?.PlaySelectSound();
    }

    public void Close()
    {
        if (modalRoot == null || !modalRoot.activeSelf) return;
        if (animator != null) animator.HideAnimated();
        else modalRoot.SetActive(false);
        AudioManager.Instance?.PlaySelectSound();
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
        win.anchorMin = new Vector2(0.5f, 0.5f);
        win.anchorMax = new Vector2(0.5f, 0.5f);
        win.pivot = new Vector2(0.5f, 0.5f);
        win.sizeDelta = new Vector2(990f, 690f);
        Image winImg = UITheme.ApplyPanelStyle(win.gameObject, UITheme.PanelBg, UITheme.BorderGold);
        winImg.raycastTarget = true;
        animator.windowTarget = win;

        VerticalLayoutGroup vlg = win.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(24, 24, 18, 18);
        vlg.spacing = 12f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        // Header Row
        RectTransform hdr = UITheme.CreateRect("Header", win);
        hdr.gameObject.AddComponent<LayoutElement>().preferredHeight = 46f;
        HorizontalLayoutGroup hhlg = hdr.gameObject.AddComponent<HorizontalLayoutGroup>();
        hhlg.spacing = 10f;
        hhlg.childAlignment = TextAnchor.MiddleLeft;
        hhlg.childControlWidth = true;
        hhlg.childControlHeight = true;

        RectTransform titleCol = UITheme.CreateRect("TitleCol", hdr);
        titleCol.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
        VerticalLayoutGroup tvlg = titleCol.gameObject.AddComponent<VerticalLayoutGroup>();
        tvlg.childControlWidth = true;
        tvlg.childControlHeight = true;
        tvlg.spacing = 2f;

        UITheme.CreateText(titleCol, "Title", "WAFFENSCHMIEDE — STUFEN-UPGRADES (I–III)", 21f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        UITheme.CreateText(titleCol, "Sub", "Schmiede & verbessere jede Waffe auf Stufe I–III: stärkere Vorteile, geringere Nachteile — rüstet deine Armee sofort um!", 12f, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft);

        Button closeBtn = UITheme.CreateButton(hdr, "CloseBtn", "X", UITheme.ButtonDanger, UITheme.BorderGoldSoft, 15f, Close);
        LayoutElement cle = closeBtn.gameObject.AddComponent<LayoutElement>();
        cle.preferredWidth = 38f;
        cle.preferredHeight = 38f;

        UITheme.CreateDivider(win);

        // 4 Weapon Tabs
        RectTransform tabsRow = UITheme.CreateRect("WeaponTabs", win);
        tabsRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 54f;
        HorizontalLayoutGroup thlg = tabsRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        thlg.spacing = 10f;
        thlg.childControlWidth = true;
        thlg.childControlHeight = true;
        thlg.childForceExpandWidth = true;

        SoldierType[] order = { SoldierType.Spear, SoldierType.Shield, SoldierType.Sword, SoldierType.Bow };
        for (int i = 0; i < order.Length; i++)
        {
            SoldierType st = order[i];
            Button tb = UITheme.CreateButton(tabsRow, "Tab_" + st, "", UITheme.ButtonNeutral, UITheme.BorderGoldSoft, 13f, () =>
            {
                selectedWeapon = st;
                RefreshAll();
                AudioManager.Instance?.PlaySelectSound();
            });
            HorizontalLayoutGroup bHlg = tb.gameObject.AddComponent<HorizontalLayoutGroup>();
            bHlg.padding = new RectOffset(10, 10, 4, 4);
            bHlg.spacing = 8f;
            bHlg.childAlignment = TextAnchor.MiddleCenter;
            bHlg.childControlWidth = true;
            bHlg.childControlHeight = true;
            bHlg.childForceExpandWidth = false;

            UITheme.CreateIcon(tb.transform, "Ico", UITheme.GetSoldierIcon(st), 30f);
            TextMeshProUGUI lbl = UITheme.CreateText(tb.transform, "Lbl", Soldier.GetGermanTypeName(st), 12.5f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            lbl.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            tabButtons[i] = tb;
            tabLabels[i] = lbl;
        }

        // 2x2 Grid of Upgrade Cards
        cardsGrid = UITheme.CreateRect("CardsGrid", win);
        cardsGrid.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;
        GridLayoutGroup glg = cardsGrid.gameObject.AddComponent<GridLayoutGroup>();
        glg.cellSize = new Vector2(462f, 248f);
        glg.spacing = new Vector2(16f, 14f);
        glg.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        glg.constraintCount = 2;
        glg.childAlignment = TextAnchor.UpperCenter;

        modalRoot.SetActive(false);
    }

    private void RefreshAll()
    {
        if (cardsGrid == null) return;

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
                tabLabels[i].text = $"<b>{Soldier.GetGermanTypeName(st)}</b>\n<size=11><color=#{hex}>{tag}</color></size>";
            }
            if (tabButtons[i] != null)
            {
                UITheme.SetButtonBaseColor(tabButtons[i], st == selectedWeapon ? UITheme.ButtonGold : UITheme.ButtonNeutral);
            }
        }

        activeCards.Clear();
        for (int i = cardsGrid.childCount - 1; i >= 0; i--)
        {
            Destroy(cardsGrid.GetChild(i).gameObject);
        }

        WeaponMod[] mods = WeaponUpgradeSystem.GetModsForWeapon(selectedWeapon);
        for (int i = 0; i < mods.Length; i++)
        {
            CreateUpgradeCard(mods[i]);
        }
        RefreshCardStates();
    }

    private void CreateUpgradeCard(WeaponMod mod)
    {
        var baseSpec = WeaponUpgradeSystem.GetSpec(mod);
        RectTransform card = UITheme.CreateRect("Card_" + mod, cardsGrid);
        Image borderImg = UITheme.ApplyPanelStyle(card.gameObject, UITheme.CardBg, UITheme.BorderSubtle, true);

        VerticalLayoutGroup vlg = card.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(14, 14, 11, 11);
        vlg.spacing = 6f;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        // Title + Tier Badge Row
        RectTransform topRow = UITheme.CreateRect("TopRow", card);
        topRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 26f;
        HorizontalLayoutGroup thlg = topRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        thlg.spacing = 8f;
        thlg.childAlignment = TextAnchor.MiddleLeft;
        thlg.childControlWidth = true;
        thlg.childControlHeight = true;

        TextMeshProUGUI nameTxt = UITheme.CreateText(topRow, "Name", baseSpec.displayName, 16f, baseSpec.accentColor, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        nameTxt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

        TextMeshProUGUI badgeTxt = UITheme.CreateText(topRow, "Badge", "GESPERRT", 11.5f, UITheme.TextGold, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
        badgeTxt.gameObject.AddComponent<LayoutElement>().preferredWidth = 148f;

        // Pros Box (dynamically scaled by current tier!)
        TextMeshProUGUI prosTxt = UITheme.CreateText(card, "Pros", "", 12f, UITheme.TextPrimary, TextAlignmentOptions.TopLeft);
        prosTxt.gameObject.AddComponent<LayoutElement>().preferredHeight = 46f;

        // Cons Box (dynamically scaled by current tier!)
        TextMeshProUGUI consTxt = UITheme.CreateText(card, "Cons", "", 12f, UITheme.TextSecondary, TextAlignmentOptions.TopLeft);
        consTxt.gameObject.AddComponent<LayoutElement>().preferredHeight = 38f;

        // Real Resource Icon Cost Strip
        RectTransform costRow = UITheme.CreateRect("CostRow", card);
        costRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 28f;
        HorizontalLayoutGroup chlg = costRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        chlg.spacing = 10f;
        chlg.childAlignment = TextAnchor.MiddleLeft;
        chlg.childControlWidth = true;
        chlg.childControlHeight = true;
        chlg.childForceExpandWidth = false;

        RectTransform sp = UITheme.CreateRect("Spacer", card);
        sp.gameObject.AddComponent<LayoutElement>().flexibleHeight = 1f;

        // Bottom Dual Button Row (Equip + Upgrade)
        RectTransform btnRow = UITheme.CreateRect("BtnRow", card);
        btnRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 38f;
        HorizontalLayoutGroup bhlg = btnRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        bhlg.spacing = 8f;
        bhlg.childControlWidth = true;
        bhlg.childControlHeight = true;
        bhlg.childForceExpandWidth = true;

        // Always pass non-empty label to UITheme.CreateButton so TextMeshProUGUI child is guaranteed!
        Button equipBtn = UITheme.CreateButton(btnRow, "EquipBtn", "AUSRÜSTEN", UITheme.AccentBlue, UITheme.BorderGoldSoft, 12.5f, () =>
        {
            WeaponUpgradeSystem.EquipMod(selectedWeapon, mod, refitExistingArmy: true);
            RefreshAll();
        });
        TextMeshProUGUI equipLbl = equipBtn.GetComponentInChildren<TextMeshProUGUI>();

        Button upgradeBtn = UITheme.CreateButton(btnRow, "UpgradeBtn", "SCHMIEDEN", UITheme.ButtonPrimary, UITheme.BorderGold, 12.5f, () =>
        {
            if (WeaponUpgradeSystem.TryUpgradeMod(mod))
            {
                RefreshAll();
            }
        });
        TextMeshProUGUI upgradeLbl = upgradeBtn.GetComponentInChildren<TextMeshProUGUI>();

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
            UITheme.CreateText(row, "Info", "<color=#94A3B8>Immer verfügbar · Keine Schmiedekosten</color>", 11.5f, UITheme.TextMuted, TextAlignmentOptions.MidlineLeft);
            return;
        }

        if (nextTier > WeaponUpgradeSystem.MaxTier)
        {
            UITheme.CreateText(row, "MaxInfo", "<color=#F5D06A><b>★★★ MAXIMALE STUFE ERREICHT</b></color>", 12f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft);
            return;
        }

        string prefix = nextTier == 1 ? "Stufe I:" : $"Upgrade → {WeaponUpgradeSystem.TierToRoman(nextTier)}:";
        UITheme.CreateText(row, "Prefix", prefix, 11.5f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);

        WeaponUpgradeSystem.GetUpgradeCost(mod, nextTier, out int w, out int st, out int ir, out int g, out int fr);
        void AddCostChip(string resId, int amount)
        {
            if (amount <= 0) return;
            int have = Player_UI.Instance != null ? Player_UI.Instance.GetResource(resId) : 0;
            bool ok = have >= amount;

            RectTransform chip = UITheme.CreateRect("Chip_" + resId, row);
            HorizontalLayoutGroup h = chip.gameObject.AddComponent<HorizontalLayoutGroup>();
            h.spacing = 3f;
            h.childAlignment = TextAnchor.MiddleCenter;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = false;

            Sprite spr = UITheme.GetResourceIcon(resId);
            if (spr != null) UITheme.CreateIcon(chip, "Ico", spr, 18f);

            TextMeshProUGUI num = UITheme.CreateText(chip, "Val", amount.ToString(), 13f, ok ? UITheme.TextPositive : UITheme.TextNegative, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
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

            // Show live tier-scaled Pros & Cons!
            string tierSuffix = !isStandard ? $" <color=#F5D06A>(Stufe {WeaponUpgradeSystem.TierToRoman(displayTier)})</color>" : "";
            c.prosLbl.text = $"<color=#6FE38B><b>+ VORTEILE{tierSuffix}:</b></color> {WeaponUpgradeSystem.FormatPros(c.mod, displayTier)}";
            c.consLbl.text = $"<color=#F87171><b>- NACHTEILE:</b></color> {WeaponUpgradeSystem.FormatCons(c.mod, displayTier)}";

            // Badge
            if (isStandard)
            {
                c.badgeLbl.text = isActive ? "★ AKTIV" : "STANDARD";
                c.badgeLbl.color = isActive ? UITheme.TextGold : UITheme.TextSecondary;
            }
            else if (lvl == 0)
            {
                c.badgeLbl.text = "☆☆☆ GESPERRT";
                c.badgeLbl.color = UITheme.TextMuted;
            }
            else
            {
                string stars = lvl == 1 ? "★☆☆" : (lvl == 2 ? "★★☆" : "★★★");
                c.badgeLbl.text = isActive ? $"{stars} AKTIV (ST. {WeaponUpgradeSystem.TierToRoman(lvl)})" : $"{stars} STUFE {WeaponUpgradeSystem.TierToRoman(lvl)}";
                c.badgeLbl.color = isActive ? UITheme.TextGold : UITheme.TextPositive;
            }

            // Cost strip
            PopulateCostRow(c.costRow, c.mod, isStandard ? 0 : lvl + 1);

            // Buttons
            if (isStandard)
            {
                c.upgradeBtn.gameObject.SetActive(false);
                c.equipBtn.gameObject.SetActive(true);
                c.equipBtn.interactable = !isActive;
                c.equipLbl.text = isActive ? "★ AKTIV AUSGERÜSTET" : "AUF STANDARD WECHSELN";
                UITheme.SetButtonBaseColor(c.equipBtn, isActive ? UITheme.ButtonGold : UITheme.ButtonNeutral);
            }
            else if (lvl == 0)
            {
                // Locked -> only Forge (Stufe I) button visible, disabled if cannot afford!
                c.equipBtn.gameObject.SetActive(false);
                c.upgradeBtn.gameObject.SetActive(true);
                bool afford = WeaponUpgradeSystem.CanAffordNextTier(c.mod);
                c.upgradeBtn.interactable = afford;
                c.upgradeLbl.text = afford ? "SCHMIEDEN (STUFE I)" : "ZU WENIG ROHSTOFFE";
                UITheme.SetButtonBaseColor(c.upgradeBtn, afford ? UITheme.ButtonPrimary : UITheme.ButtonDisabled);
            }
            else if (lvl < WeaponUpgradeSystem.MaxTier)
            {
                // Unlocked Stufe I or II -> Equip button + Upgrade to Next Tier button!
                c.equipBtn.gameObject.SetActive(true);
                c.equipBtn.interactable = !isActive;
                c.equipLbl.text = isActive ? "★ AKTIV" : "AUSRÜSTEN";
                UITheme.SetButtonBaseColor(c.equipBtn, isActive ? UITheme.ButtonGold : UITheme.AccentBlue);

                c.upgradeBtn.gameObject.SetActive(true);
                bool afford = WeaponUpgradeSystem.CanAffordNextTier(c.mod);
                c.upgradeBtn.interactable = afford;
                string nextR = WeaponUpgradeSystem.TierToRoman(lvl + 1);
                c.upgradeLbl.text = afford ? $"UPGRADE → STUFE {nextR}" : $"STUFE {nextR} (ROHSTOFFE FEHLEN)";
                UITheme.SetButtonBaseColor(c.upgradeBtn, afford ? UITheme.ButtonPrimary : UITheme.ButtonDisabled);
            }
            else
            {
                // Max Stufe III
                c.upgradeBtn.gameObject.SetActive(false);
                c.equipBtn.gameObject.SetActive(true);
                c.equipBtn.interactable = !isActive;
                c.equipLbl.text = isActive ? "★★★ AKTIV (MAX STUFE III)" : "AUSRÜSTEN (STUFE III)";
                UITheme.SetButtonBaseColor(c.equipBtn, isActive ? UITheme.ButtonGold : UITheme.AccentBlue);
            }

            if (c.borderImg != null)
            {
                c.borderImg.color = isActive ? new Color(0.18f, 0.21f, 0.28f, 0.96f) : UITheme.CardBg;
            }
        }
    }
}
