using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Flagship Isles-of-Wealth Marketplace Modal UI:
/// - "Alle" & "Meine" tabs + live offer count badges on every resource tab + crisp Resource Icons
/// - Lazy TradingManager subscription (eliminates Start() order race) & skips rebuilds when closed
/// - Live 1Hz Gold/Stock & Buy-affordability refresh while open
/// - Quick-amount pills (+10 / +25 / Max), live unit-price preview, Enter-key submit & double-click guard
/// - Proper UIPanelAnimator inner-window spring transition (backdrop stays full-bleed!)
/// </summary>
public class TradingUI : MonoBehaviour
{
    public static TradingUI Instance;

    private GameObject panelRoot;
    private RectTransform windowFrame;
    private UIPanelAnimator panelAnimator;
    private RectTransform offerListContent;
    private TextMeshProUGUI emptyOffersText;
    private TextMeshProUGUI balanceHeaderText;
    private TextMeshProUGUI unitPricePreviewText;

    private TMP_InputField amountInput;
    private TMP_InputField priceInput;

    private string selectedFilterResource = "all";
    private string selectedCreateResource = "holz";
    private bool subscribedToManager;
    private float liveRefreshTimer;
    private float actionCooldownUntil;

    private readonly Dictionary<string, Button> filterTabButtons = new Dictionary<string, Button>();
    private readonly Dictionary<string, TextMeshProUGUI> filterTabLabels = new Dictionary<string, TextMeshProUGUI>();
    private readonly Dictionary<string, Button> createTabButtons = new Dictionary<string, Button>();

    private static readonly (string id, string label)[] TradeableResources =
    {
        ("holz", "Holz"),
        ("stein", "Stein"),
        ("eisen", "Eisen"),
        ("weizen", "Weizen"),
        ("fleisch", "Fleisch"),
        ("wüstenfrucht", "Frucht")
    };

    public bool IsOpen => panelAnimator != null ? panelAnimator.IsShowing : (panelRoot != null && panelRoot.activeSelf);

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }
    }

    private void OnDestroy()
    {
        if (subscribedToManager && TradingManager.Instance != null)
            TradingManager.Instance.OnOffersUpdated -= OnManagerOffersUpdated;
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        EnsureUI();
        EnsureSubscribed();
    }

    private void EnsureSubscribed()
    {
        if (subscribedToManager || TradingManager.Instance == null) return;
        TradingManager.Instance.OnOffersUpdated += OnManagerOffersUpdated;
        subscribedToManager = true;
    }

    private void OnManagerOffersUpdated()
    {
        if (!IsOpen) return;
        RefreshOffers();
    }

    private void Update()
    {
        if (!IsOpen) return;
        liveRefreshTimer += Time.unscaledDeltaTime;
        if (liveRefreshTimer >= 1.0f)
        {
            liveRefreshTimer = 0f;
            RefreshOffers();
        }
    }

    private void LateUpdate()
    {
        if (windowFrame == null || !windowFrame.gameObject.activeInHierarchy) return;

        // Leave room for the opening spring and border, even on narrow or short canvases.
        Rect available = ((RectTransform)windowFrame.parent).rect;
        Vector2 size = windowFrame.sizeDelta;
        float scale = Mathf.Min(1f, 0.96f * Mathf.Min(available.width / size.x, available.height / size.y));
        Vector3 target = Vector3.one * scale;
        if (windowFrame.localScale != target) windowFrame.localScale = target;
    }

    public void TogglePanel()
    {
        EnsureUI();
        EnsureSubscribed();
        if (panelRoot == null) return;

        if (IsOpen)
        {
            ClosePanel();
        }
        else
        {
            Player_UI.Instance?.CloseAllModalsExcept("trading");
            panelAnimator.ShowAnimated();
            liveRefreshTimer = 0f;
            RefreshOffers();
            RefreshBalanceText();
            UpdateUnitPricePreview();
        }
    }

    public void ClosePanel()
    {
        if (panelRoot != null && (IsOpen || panelRoot.activeSelf))
        {
            if (panelAnimator != null) panelAnimator.HideAnimated();
            else panelRoot.SetActive(false);
        }
    }

    private void EnsureUI()
    {
        if (panelRoot != null) return;

        Transform parent = Player_UI.Instance != null ? Player_UI.Instance.LayerModals : null;
        if (parent == null)
        {
            Canvas canvas = FindAnyObjectByType<Canvas>();
            if (canvas == null) return;
            parent = canvas.transform;
        }

        // Fullscreen Backdrop
        RectTransform rootRT = UITheme.CreateRect("TradingPanel_Root", parent);
        panelRoot = rootRT.gameObject;
        rootRT.anchorMin = Vector2.zero;
        rootRT.anchorMax = Vector2.one;
        rootRT.offsetMin = Vector2.zero;
        rootRT.offsetMax = Vector2.zero;

        Image dim = panelRoot.AddComponent<Image>();
        dim.color = UITheme.BackdropDim;
        Button backdropBtn = panelRoot.AddComponent<Button>();
        backdropBtn.transition = Selectable.Transition.None;
        backdropBtn.onClick.AddListener(ClosePanel);

        panelAnimator = panelRoot.AddComponent<UIPanelAnimator>();

        // Fit the frame independently of the animator, which controls the window's scale.
        windowFrame = UITheme.CreateRect("TradingWindowFrame", rootRT);
        windowFrame.sizeDelta = new Vector2(1040f, 710f);
        RectTransform win = UITheme.CreateRect("TradingWindow", windowFrame);
        win.anchorMin = Vector2.zero;
        win.anchorMax = Vector2.one;
        win.sizeDelta = Vector2.zero;
        Image winImg = UITheme.ApplyPanelStyle(win.gameObject, UITheme.PanelBg, UITheme.BorderGold);
        winImg.raycastTarget = true;
        panelAnimator.windowTarget = win;

        // Title Row with Market Scales emblem
        Image marketIcon = UITheme.CreateIcon(win, "MarketIcon", UITheme.GetUiIcon("icon_market"), 32f);
        marketIcon.rectTransform.anchorMin = new Vector2(0f, 1f);
        marketIcon.rectTransform.anchorMax = new Vector2(0f, 1f);
        marketIcon.rectTransform.pivot = new Vector2(0f, 1f);
        marketIcon.rectTransform.anchoredPosition = new Vector2(24f, -18f);

        TextMeshProUGUI title = UITheme.CreateText(win, "Title", "HANDELSMARKT", 25f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        title.rectTransform.anchorMin = new Vector2(0f, 1f);
        title.rectTransform.anchorMax = new Vector2(0.45f, 1f);
        title.rectTransform.pivot = new Vector2(0f, 1f);
        title.rectTransform.anchoredPosition = new Vector2(66f, -16f);
        title.rectTransform.sizeDelta = new Vector2(320f, 38f);

        balanceHeaderText = UITheme.CreateText(win, "Balance", "Gold: 0", 15.5f, UITheme.TextPrimary, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
        balanceHeaderText.rectTransform.anchorMin = new Vector2(0.36f, 1f);
        balanceHeaderText.rectTransform.anchorMax = new Vector2(1f, 1f);
        balanceHeaderText.rectTransform.pivot = new Vector2(1f, 1f);
        balanceHeaderText.rectTransform.anchoredPosition = new Vector2(-66f, -19f);
        balanceHeaderText.rectTransform.sizeDelta = new Vector2(520f, 34f);

        Button closeBtn = UITheme.CreateButton(win, "CloseBtn", "X", UITheme.ButtonDanger, UITheme.BorderGoldSoft, 16f, ClosePanel);
        RectTransform cRT = closeBtn.GetComponent<RectTransform>();
        cRT.anchorMin = new Vector2(1f, 1f);
        cRT.anchorMax = new Vector2(1f, 1f);
        cRT.pivot = new Vector2(1f, 1f);
        cRT.anchoredPosition = new Vector2(-18f, -16f);
        cRT.sizeDelta = new Vector2(36f, 36f);

        // Filter Tabs Row ("Alle", "Meine", + 6 Resources with Icons!)
        RectTransform filterRow = UITheme.CreateRect("FilterTabs", win);
        filterRow.anchorMin = new Vector2(0f, 1f);
        filterRow.anchorMax = new Vector2(1f, 1f);
        filterRow.pivot = new Vector2(0.5f, 1f);
        filterRow.anchoredPosition = new Vector2(0f, -66f);
        filterRow.sizeDelta = new Vector2(-48f, 40f);
        HorizontalLayoutGroup fhlg = filterRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        fhlg.spacing = 6f;
        fhlg.childControlWidth = true;
        fhlg.childControlHeight = true;
        fhlg.childForceExpandWidth = true;

        filterTabButtons.Clear();
        filterTabLabels.Clear();
        AddFilterTab(filterRow, "all", "Alle", UITheme.GetUiIcon("icon_market"));
        AddFilterTab(filterRow, "mine", "Meine", UITheme.GetUiIcon("icon_home"));
        foreach (var res in TradeableResources)
        {
            AddFilterTab(filterRow, res.id, res.label, UITheme.GetResourceIcon(res.id));
        }

        // Table Header
        RectTransform tblHdr = UITheme.CreateRect("TableHeader", win);
        tblHdr.anchorMin = new Vector2(0f, 1f);
        tblHdr.anchorMax = new Vector2(1f, 1f);
        tblHdr.pivot = new Vector2(0.5f, 1f);
        tblHdr.anchoredPosition = new Vector2(0f, -114f);
        tblHdr.sizeDelta = new Vector2(-48f, 26f);
        HorizontalLayoutGroup thlg = tblHdr.gameObject.AddComponent<HorizontalLayoutGroup>();
        thlg.padding = new RectOffset(14, 14, 0, 0);
        thlg.spacing = 10f;
        thlg.childControlWidth = true;
        thlg.childControlHeight = true;

        AddHeaderCol(tblHdr, "VERKÄUFER", 1.8f);
        AddHeaderCol(tblHdr, "WARE & MENGE", 1.5f);
        AddHeaderCol(tblHdr, "PREIS (GOLD)", 1.2f);
        AddHeaderCol(tblHdr, "STÜCKPREIS", 1.0f);
        AddHeaderCol(tblHdr, "AKTION", 1.3f);

        // Offers Scroll Area
        RectTransform scrollRT = UITheme.CreateRect("OffersScroll", win);
        scrollRT.anchorMin = new Vector2(0f, 0f);
        scrollRT.anchorMax = new Vector2(1f, 1f);
        scrollRT.offsetMin = new Vector2(24f, 214f);
        scrollRT.offsetMax = new Vector2(-24f, -144f);
        UITheme.ApplyPanelStyle(scrollRT.gameObject, UITheme.PanelBgDeep, UITheme.BorderSubtle, true);
        scrollRT.gameObject.AddComponent<RectMask2D>();

        ScrollRect sr = scrollRT.gameObject.AddComponent<ScrollRect>();
        UITheme.ConfigureScrollRect(sr);

        offerListContent = UITheme.CreateRect("OfferListContent", scrollRT);
        offerListContent.anchorMin = new Vector2(0f, 1f);
        offerListContent.anchorMax = new Vector2(1f, 1f);
        offerListContent.pivot = new Vector2(0.5f, 1f);
        offerListContent.anchoredPosition = Vector2.zero;
        offerListContent.sizeDelta = Vector2.zero;

        VerticalLayoutGroup lvlg = offerListContent.gameObject.AddComponent<VerticalLayoutGroup>();
        lvlg.padding = new RectOffset(10, 10, 10, 10);
        lvlg.spacing = 8f;
        lvlg.childControlWidth = true;
        lvlg.childControlHeight = true;
        lvlg.childForceExpandWidth = true;
        lvlg.childForceExpandHeight = false;

        offerListContent.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        sr.viewport = scrollRT;
        sr.content = offerListContent;

        emptyOffersText = UITheme.CreateText(scrollRT, "EmptyOffers",
            "Keine Angebote in dieser Kategorie vorhanden.\nErstelle unten dein eigenes Verkaufsangebot!",
            15f, UITheme.TextMuted, TextAlignmentOptions.Center);
        emptyOffersText.rectTransform.anchorMin = Vector2.zero;
        emptyOffersText.rectTransform.anchorMax = Vector2.one;
        emptyOffersText.rectTransform.offsetMin = new Vector2(20f, 20f);
        emptyOffersText.rectTransform.offsetMax = new Vector2(-20f, -20f);

        // Create Offer Section (Bottom Card)
        RectTransform createBox = UITheme.CreateRect("CreateOfferCard", win);
        createBox.anchorMin = new Vector2(0f, 0f);
        createBox.anchorMax = new Vector2(1f, 0f);
        createBox.pivot = new Vector2(0.5f, 0f);
        createBox.anchoredPosition = new Vector2(0f, 18f);
        createBox.sizeDelta = new Vector2(-48f, 182f);
        UITheme.ApplyPanelStyle(createBox.gameObject, UITheme.CardBg, UITheme.BorderGoldSoft, true);

        VerticalLayoutGroup cvlg = createBox.gameObject.AddComponent<VerticalLayoutGroup>();
        cvlg.padding = new RectOffset(18, 18, 12, 12);
        cvlg.spacing = 9f;
        cvlg.childControlWidth = true;
        cvlg.childControlHeight = true;
        cvlg.childForceExpandWidth = true;
        cvlg.childForceExpandHeight = false;

        // Title + live unit price preview row
        RectTransform createHdr = UITheme.CreateRect("CreateHdr", createBox);
        createHdr.gameObject.AddComponent<LayoutElement>().preferredHeight = 20f;
        HorizontalLayoutGroup chlg = createHdr.gameObject.AddComponent<HorizontalLayoutGroup>();
        chlg.childControlWidth = true;
        chlg.childControlHeight = true;

        UITheme.CreateText(createHdr, "CreateTitle", "NEUES VERKAUFSANGEBOT ERSTELLEN", 13.5f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold)
            .gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
        unitPricePreviewText = UITheme.CreateText(createHdr, "UnitPreview", "", 13f, UITheme.TextSecondary, TextAlignmentOptions.MidlineRight);
        unitPricePreviewText.gameObject.AddComponent<LayoutElement>().preferredWidth = 260f;

        // Resource selector pills with Icons
        RectTransform createTabsRow = UITheme.CreateRect("CreateResTabs", createBox);
        createTabsRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 36f;
        HorizontalLayoutGroup cthlg = createTabsRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        cthlg.spacing = 7f;
        cthlg.childControlWidth = true;
        cthlg.childControlHeight = true;
        cthlg.childForceExpandWidth = true;

        createTabButtons.Clear();
        foreach (var res in TradeableResources)
        {
            string resId = res.id;
            Button b = CreateIconTabButton(createTabsRow, "CreateRes_" + resId, res.label, UITheme.GetResourceIcon(resId),
                resId == selectedCreateResource ? UITheme.ButtonGold : UITheme.ButtonNeutral,
                () => SelectCreateResource(resId), out _);
            createTabButtons[resId] = b;
        }

        // Inputs + Quick Amounts + Create Button Row
        RectTransform inputsRow = UITheme.CreateRect("InputsRow", createBox);
        inputsRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 44f;
        HorizontalLayoutGroup ihlg = inputsRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        ihlg.spacing = 8f;
        ihlg.childControlWidth = true;
        ihlg.childControlHeight = true;
        ihlg.childForceExpandWidth = false;

        amountInput = UITheme.CreateInputField(inputsRow, "AmountInput", "Menge", 14.5f, 6, TMP_InputField.ContentType.IntegerNumber);
        amountInput.gameObject.AddComponent<LayoutElement>().flexibleWidth = 0.8f;
        amountInput.onValueChanged.AddListener(_ => UpdateUnitPricePreview());
        amountInput.onSubmit.AddListener(_ => OnCreateOfferClicked());

        // Quick-amount helper buttons
        AddQuickAmountBtn(inputsRow, "+10", 10);
        AddQuickAmountBtn(inputsRow, "+25", 25);
        Button maxBtn = UITheme.CreateButton(inputsRow, "MaxAmt", "Max", UITheme.ButtonNeutral, UITheme.BorderSubtle, 12f, () =>
        {
            if (Player_UI.Instance == null) return;
            amountInput.text = Mathf.Max(0, Player_UI.Instance.GetResource(selectedCreateResource)).ToString();
            UpdateUnitPricePreview();
        });
        maxBtn.gameObject.AddComponent<LayoutElement>().preferredWidth = 52f;

        priceInput = UITheme.CreateInputField(inputsRow, "PriceInput", "Preis (Gold)", 14.5f, 6, TMP_InputField.ContentType.IntegerNumber);
        priceInput.gameObject.AddComponent<LayoutElement>().flexibleWidth = 0.9f;
        priceInput.onValueChanged.AddListener(_ => UpdateUnitPricePreview());
        priceInput.onSubmit.AddListener(_ => OnCreateOfferClicked());

        Button createBtn = UITheme.CreateButton(inputsRow, "CreateOfferBtn", "ANGEBOT EINSTELLEN", UITheme.ButtonPrimary, UITheme.BorderGold, 14.5f, OnCreateOfferClicked);
        createBtn.gameObject.AddComponent<LayoutElement>().preferredWidth = 212f;

        panelRoot.SetActive(false);
    }

    private void AddQuickAmountBtn(Transform parent, string label, int delta)
    {
        Button b = UITheme.CreateButton(parent, "Quick_" + delta, label, UITheme.ButtonNeutral, UITheme.BorderSubtle, 12f, () =>
        {
            int cur = 0;
            int.TryParse(amountInput.text, out cur);
            int maxAvail = Player_UI.Instance != null ? Player_UI.Instance.GetResource(selectedCreateResource) : 9999;
            amountInput.text = Mathf.Clamp(cur + delta, 0, Mathf.Max(0, maxAvail)).ToString();
            UpdateUnitPricePreview();
        });
        b.gameObject.AddComponent<LayoutElement>().preferredWidth = 48f;
    }

    private void AddFilterTab(Transform parent, string id, string label, Sprite icon)
    {
        Button tab = CreateIconTabButton(parent, "Filter_" + id, label, icon,
            id == selectedFilterResource ? UITheme.ButtonGold : UITheme.ButtonNeutral,
            () => SelectFilter(id), out TextMeshProUGUI txt);
        filterTabButtons[id] = tab;
        filterTabLabels[id] = txt;
    }

    private Button CreateIconTabButton(Transform parent, string name, string label, Sprite icon, Color baseCol, UnityEngine.Events.UnityAction onClick, out TextMeshProUGUI labelTxt)
    {
        Button btn = UITheme.CreateButton(parent, name, "", baseCol, UITheme.BorderGoldSoft, 12.5f, onClick);
        HorizontalLayoutGroup hlg = btn.gameObject.AddComponent<HorizontalLayoutGroup>();
        hlg.padding = new RectOffset(6, 6, 4, 4);
        hlg.spacing = 5f;
        hlg.childAlignment = TextAnchor.MiddleCenter;
        hlg.childControlWidth = false;
        hlg.childControlHeight = true;
        hlg.childForceExpandWidth = false;

        if (icon != null) UITheme.CreateIcon(btn.transform, "Icon", icon, 18f);
        labelTxt = UITheme.CreateText(btn.transform, "Label", label, 12.5f, UITheme.TextPrimary, TextAlignmentOptions.Center, FontStyles.Bold);
        labelTxt.textWrappingMode = TextWrappingModes.NoWrap;
        return btn;
    }

    private void AddHeaderCol(Transform parent, string title, float flex)
    {
        TextMeshProUGUI txt = UITheme.CreateText(parent, "Hdr_" + title, title, 11.5f, UITheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        txt.gameObject.AddComponent<LayoutElement>().flexibleWidth = flex;
    }

    private void SelectFilter(string resId)
    {
        selectedFilterResource = resId;
        foreach (var kvp in filterTabButtons)
            UITheme.SetButtonBaseColor(kvp.Value, kvp.Key == selectedFilterResource ? UITheme.ButtonGold : UITheme.ButtonNeutral);
        RefreshOffers();
    }

    private void SelectCreateResource(string resId)
    {
        selectedCreateResource = resId;
        foreach (var kvp in createTabButtons)
            UITheme.SetButtonBaseColor(kvp.Value, kvp.Key == selectedCreateResource ? UITheme.ButtonGold : UITheme.ButtonNeutral);
        RefreshBalanceText();
        UpdateUnitPricePreview();
    }

    private void UpdateUnitPricePreview()
    {
        if (unitPricePreviewText == null) return;
        if (int.TryParse(amountInput != null ? amountInput.text : "", out int amt) && amt > 0 &&
            int.TryParse(priceInput != null ? priceInput.text : "", out int price) && price >= 0)
        {
            float unit = (float)price / amt;
            unitPricePreviewText.text = $"Stückpreis: <color=#F7D77F><b>{unit:0.00} Gold</b></color> / {UITheme.GetResourceDisplayName(selectedCreateResource)}";
        }
        else
        {
            unitPricePreviewText.text = "";
        }
    }

    private void OnCreateOfferClicked()
    {
        if (TradingManager.Instance == null || Time.unscaledTime < actionCooldownUntil) return;
        if (!int.TryParse(amountInput.text, out int amt) || amt <= 0)
        {
            NotificationManager.Instance?.Notify("trade_bad_amt", "Bitte gib eine gültige Menge (> 0) ein.", 3f, NotificationType.Warning);
            AudioManager.Instance?.PlayErrorSound();
            return;
        }
        if (!int.TryParse(priceInput.text, out int price) || price < 0)
        {
            NotificationManager.Instance?.Notify("trade_bad_price", "Bitte gib einen gültigen Goldpreis (>= 0) ein.", 3f, NotificationType.Warning);
            AudioManager.Instance?.PlayErrorSound();
            return;
        }

        actionCooldownUntil = Time.unscaledTime + 0.35f;
        if (TradingManager.Instance.CreateOffer(selectedCreateResource, amt, price))
        {
            amountInput.text = "";
            priceInput.text = "";
            UpdateUnitPricePreview();
            RefreshOffers();
        }
        else
        {
            AudioManager.Instance?.PlayErrorSound();
        }
    }

    private void RefreshBalanceText()
    {
        if (balanceHeaderText == null || Player_UI.Instance == null) return;
        int gold = Player_UI.Instance.GetResource("gold");
        int selectedAmt = Player_UI.Instance.GetResource(selectedCreateResource);
        balanceHeaderText.text = $"<color=#F7D77F>Gold: {gold}</color>   ·   Vorrat ({UITheme.GetResourceDisplayName(selectedCreateResource)}): <b>{selectedAmt}</b>";
    }

    public void RefreshOffers()
    {
        if (offerListContent == null || TradingManager.Instance == null) return;

        RefreshBalanceText();

        for (int i = offerListContent.childCount - 1; i >= 0; i--)
        {
            Destroy(offerListContent.GetChild(i).gameObject);
        }

        List<TradingOffer> all = TradingManager.Instance.GetActiveOffers();
        int localActor = NetEvents.LocalActorNumber;

        // Update live count badges on all filter tabs!
        int mineCount = 0;
        Dictionary<string, int> counts = new Dictionary<string, int>();
        for (int i = 0; i < all.Count; i++)
        {
            TradingOffer o = all[i];
            if (o.sellerActorNumber == localActor) mineCount++;
            if (!string.IsNullOrEmpty(o.resourceType))
                counts[o.resourceType] = counts.TryGetValue(o.resourceType, out int c) ? c + 1 : 1;
        }
        if (filterTabLabels.TryGetValue("all", out var allLbl)) allLbl.text = all.Count > 0 ? $"Alle ({all.Count})" : "Alle";
        if (filterTabLabels.TryGetValue("mine", out var mineLbl)) mineLbl.text = mineCount > 0 ? $"Meine ({mineCount})" : "Meine";
        foreach (var res in TradeableResources)
        {
            if (filterTabLabels.TryGetValue(res.id, out var lbl))
            {
                int c = counts.TryGetValue(res.id, out int cnt) ? cnt : 0;
                lbl.text = c > 0 ? $"{res.label} ({c})" : res.label;
            }
        }

        List<TradingOffer> filtered;
        if (selectedFilterResource == "all") filtered = new List<TradingOffer>(all);
        else if (selectedFilterResource == "mine") filtered = all.FindAll(o => o.sellerActorNumber == localActor);
        else filtered = all.FindAll(o => o.resourceType == selectedFilterResource);

        filtered.Sort((a, b) =>
        {
            float unitA = a.amount > 0 ? (float)a.totalPrice / a.amount : float.MaxValue;
            float unitB = b.amount > 0 ? (float)b.totalPrice / b.amount : float.MaxValue;
            int cmp = unitA.CompareTo(unitB);
            return cmp != 0 ? cmp : a.timestamp.CompareTo(b.timestamp);
        });

        if (emptyOffersText != null)
            emptyOffersText.gameObject.SetActive(filtered.Count == 0);

        int localGold = Player_UI.Instance != null ? Player_UI.Instance.GetResource("gold") : 0;

        foreach (TradingOffer offer in filtered)
        {
            bool isMine = offer.sellerActorNumber == localActor;
            RectTransform row = UITheme.CreateRect("Offer_" + offer.offerId, offerListContent);
            row.gameObject.AddComponent<LayoutElement>().preferredHeight = 52f;
            UITheme.ApplyPanelStyle(row.gameObject, UITheme.CardBg, isMine ? UITheme.BorderGold : UITheme.BorderSubtle, true);

            HorizontalLayoutGroup hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.padding = new RectOffset(14, 14, 6, 6);
            hlg.spacing = 10f;
            hlg.childAlignment = TextAnchor.MiddleLeft;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;

            string hex = PlayerColorUtility.GetHexForActor(offer.sellerActorNumber, isMine);
            TextMeshProUGUI sellerTxt = UITheme.CreateText(row, "Seller", $"<color=#{hex}>{LobbyManager.SanitizeRichText(offer.sellerName)}</color>" + (isMine ? " (Du)" : ""), 14.5f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            sellerTxt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.8f;

            // Resource icon + amount column
            RectTransform goodsCol = UITheme.CreateRect("Goods", row);
            goodsCol.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.5f;
            HorizontalLayoutGroup ghlg = goodsCol.gameObject.AddComponent<HorizontalLayoutGroup>();
            ghlg.spacing = 8f;
            ghlg.childAlignment = TextAnchor.MiddleLeft;
            ghlg.childControlWidth = false;
            ghlg.childControlHeight = true;
            Sprite rIcon = UITheme.GetResourceIcon(offer.resourceType);
            if (rIcon != null) UITheme.CreateIcon(goodsCol, "ResIcon", rIcon, 22f);
            TextMeshProUGUI amtTxt = UITheme.CreateText(goodsCol, "Amt", $"<b>{offer.amount}</b> {UITheme.GetResourceDisplayName(offer.resourceType)}", 14.5f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft);
            amtTxt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            TextMeshProUGUI priceTxt = UITheme.CreateText(row, "Price", $"{offer.totalPrice} Gold", 14.5f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            priceTxt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.2f;

            float unitPrice = offer.amount > 0 ? (float)offer.totalPrice / offer.amount : 0f;
            TextMeshProUGUI unitTxt = UITheme.CreateText(row, "Unit", $"{unitPrice:0.00}/Stk", 13f, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft);
            unitTxt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.0f;

            string capturedId = offer.offerId;
            if (isMine)
            {
                Button cancelBtn = null;
                cancelBtn = UITheme.CreateButton(row, "Cancel", "STORNIEREN", UITheme.ButtonDanger, UITheme.BorderSubtle, 13f, () =>
                {
                    if (Time.unscaledTime < actionCooldownUntil) return;
                    actionCooldownUntil = Time.unscaledTime + 0.4f;
                    if (cancelBtn != null) cancelBtn.interactable = false;
                    TradingManager.Instance.CancelOffer(capturedId);
                });
                cancelBtn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.3f;
            }
            else
            {
                bool canAfford = localGold >= offer.totalPrice;
                Button buyBtn = null;
                buyBtn = UITheme.CreateButton(row, "Buy", canAfford ? "KAUFEN" : "ZU TEUER",
                    canAfford ? UITheme.ButtonPrimary : UITheme.ButtonDisabled,
                    UITheme.BorderGoldSoft, 13f, () =>
                    {
                        if (Time.unscaledTime < actionCooldownUntil) return;
                        actionCooldownUntil = Time.unscaledTime + 0.45f;
                        if (buyBtn != null) buyBtn.interactable = false;
                        TradingManager.Instance.BuyOffer(capturedId);
                        RefreshBalanceText();
                    });
                buyBtn.interactable = canAfford;
                buyBtn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.3f;
            }
        }
    }
}
