using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Photon.Pun;

/// <summary>
/// Overhauled Marketplace Modal UI.
/// Fixes & Improvements:
/// - Docks on Player_UI.Instance.LayerModals (no Canvas Start() race condition!)
/// - Crisp Close [X] button, live Gold & selected resource stock header, empty-state hint
/// - Proper RectMask2D TMP_InputFields, non-flashing window panel, smooth UIPanelAnimator
/// - Offline-safe (never throws NRE on PhotonNetwork.LocalPlayer)
/// </summary>
public class TradingUI : MonoBehaviour
{
    public static TradingUI Instance;

    private GameObject panelRoot;
    private UIPanelAnimator panelAnimator;
    private RectTransform offerListContent;
    private TextMeshProUGUI emptyOffersText;
    private TextMeshProUGUI balanceHeaderText;

    private TMP_InputField amountInput;
    private TMP_InputField priceInput;

    private string selectedFilterResource = "holz";
    private string selectedCreateResource = "holz";

    private readonly Dictionary<string, Button> filterTabButtons = new Dictionary<string, Button>();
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

    public bool IsOpen => panelRoot != null && panelRoot.activeSelf;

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
        if (TradingManager.Instance != null)
            TradingManager.Instance.OnOffersUpdated -= RefreshOffers;
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        EnsureUI();
        if (TradingManager.Instance != null)
        {
            TradingManager.Instance.OnOffersUpdated += RefreshOffers;
        }
    }

    public void TogglePanel()
    {
        EnsureUI();
        if (panelRoot == null) return;

        if (panelRoot.activeSelf)
        {
            ClosePanel();
        }
        else
        {
            Player_UI.Instance?.CloseAllModalsExcept("trading");
            panelAnimator.ShowAnimated();
            RefreshOffers();
            RefreshBalanceText();
        }
    }

    public void ClosePanel()
    {
        if (panelRoot != null && panelRoot.activeSelf)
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

        // Centered Modal Window (non-flashing Image blocks backdrop clicks cleanly!)
        RectTransform win = UITheme.CreateRect("TradingWindow", rootRT);
        win.anchorMin = new Vector2(0.5f, 0.5f);
        win.anchorMax = new Vector2(0.5f, 0.5f);
        win.pivot = new Vector2(0.5f, 0.5f);
        win.sizeDelta = new Vector2(980f, 690f);
        Image winImg = UITheme.ApplyPanelStyle(win.gameObject, UITheme.PanelBg, UITheme.BorderGold);
        winImg.raycastTarget = true;

        // Title Row
        TextMeshProUGUI title = UITheme.CreateText(win, "Title", "HANDELSMARKT", 26f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        title.rectTransform.anchorMin = new Vector2(0f, 1f);
        title.rectTransform.anchorMax = new Vector2(0.5f, 1f);
        title.rectTransform.pivot = new Vector2(0f, 1f);
        title.rectTransform.anchoredPosition = new Vector2(26f, -18f);
        title.rectTransform.sizeDelta = new Vector2(360f, 36f);

        balanceHeaderText = UITheme.CreateText(win, "Balance", "Gold: 0", 16f, UITheme.TextPrimary, TextAlignmentOptions.MidlineRight, FontStyles.Bold);
        balanceHeaderText.rectTransform.anchorMin = new Vector2(0.38f, 1f);
        balanceHeaderText.rectTransform.anchorMax = new Vector2(1f, 1f);
        balanceHeaderText.rectTransform.pivot = new Vector2(1f, 1f);
        balanceHeaderText.rectTransform.anchoredPosition = new Vector2(-66f, -20f);
        balanceHeaderText.rectTransform.sizeDelta = new Vector2(460f, 32f);

        Button closeBtn = UITheme.CreateButton(win, "CloseBtn", "X", UITheme.ButtonDanger, UITheme.BorderGoldSoft, 16f, ClosePanel);
        RectTransform cRT = closeBtn.GetComponent<RectTransform>();
        cRT.anchorMin = new Vector2(1f, 1f);
        cRT.anchorMax = new Vector2(1f, 1f);
        cRT.pivot = new Vector2(1f, 1f);
        cRT.anchoredPosition = new Vector2(-18f, -16f);
        cRT.sizeDelta = new Vector2(36f, 36f);

        // Filter Tabs Row
        RectTransform filterRow = UITheme.CreateRect("FilterTabs", win);
        filterRow.anchorMin = new Vector2(0f, 1f);
        filterRow.anchorMax = new Vector2(1f, 1f);
        filterRow.pivot = new Vector2(0.5f, 1f);
        filterRow.anchoredPosition = new Vector2(0f, -68f);
        filterRow.sizeDelta = new Vector2(-52f, 40f);
        HorizontalLayoutGroup fhlg = filterRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        fhlg.spacing = 8f;
        fhlg.childControlWidth = true;
        fhlg.childControlHeight = true;
        fhlg.childForceExpandWidth = true;

        filterTabButtons.Clear();
        foreach (var res in TradeableResources)
        {
            string resId = res.id;
            Button tab = UITheme.CreateButton(filterRow, "Filter_" + resId, res.label,
                resId == selectedFilterResource ? UITheme.ButtonGold : UITheme.ButtonNeutral,
                UITheme.BorderGoldSoft, 14f, () => SelectFilter(resId));
            filterTabButtons[resId] = tab;
        }

        // Table Header
        RectTransform tblHdr = UITheme.CreateRect("TableHeader", win);
        tblHdr.anchorMin = new Vector2(0f, 1f);
        tblHdr.anchorMax = new Vector2(1f, 1f);
        tblHdr.pivot = new Vector2(0.5f, 1f);
        tblHdr.anchoredPosition = new Vector2(0f, -118f);
        tblHdr.sizeDelta = new Vector2(-52f, 28f);
        HorizontalLayoutGroup thlg = tblHdr.gameObject.AddComponent<HorizontalLayoutGroup>();
        thlg.padding = new RectOffset(14, 14, 0, 0);
        thlg.spacing = 10f;
        thlg.childControlWidth = true;
        thlg.childControlHeight = true;

        AddHeaderCol(tblHdr, "VERKÄUFER", 2.0f);
        AddHeaderCol(tblHdr, "MENGE", 1.1f);
        AddHeaderCol(tblHdr, "PREIS (GOLD)", 1.3f);
        AddHeaderCol(tblHdr, "STÜCKPREIS", 1.1f);
        AddHeaderCol(tblHdr, "AKTION", 1.4f);

        // Offers Scroll Area
        RectTransform scrollRT = UITheme.CreateRect("OffersScroll", win);
        scrollRT.anchorMin = new Vector2(0f, 0f);
        scrollRT.anchorMax = new Vector2(1f, 1f);
        scrollRT.offsetMin = new Vector2(26f, 196f);
        scrollRT.offsetMax = new Vector2(-26f, -150f);
        UITheme.ApplyPanelStyle(scrollRT.gameObject, UITheme.PanelBgDeep, UITheme.BorderSubtle, true);
        scrollRT.gameObject.AddComponent<RectMask2D>();

        ScrollRect sr = scrollRT.gameObject.AddComponent<ScrollRect>();
        sr.horizontal = false;
        sr.vertical = true;
        sr.scrollSensitivity = 28f;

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
            "Keine Angebote für diesen Rohstoff vorhanden.\nErstelle unten dein eigenes Verkaufsangebot!",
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
        createBox.anchoredPosition = new Vector2(0f, 20f);
        createBox.sizeDelta = new Vector2(-52f, 162f);
        UITheme.ApplyPanelStyle(createBox.gameObject, UITheme.CardBg, UITheme.BorderGoldSoft, true);

        VerticalLayoutGroup cvlg = createBox.gameObject.AddComponent<VerticalLayoutGroup>();
        cvlg.padding = new RectOffset(18, 18, 12, 12);
        cvlg.spacing = 10f;
        cvlg.childControlWidth = true;
        cvlg.childControlHeight = true;
        cvlg.childForceExpandWidth = true;
        cvlg.childForceExpandHeight = false;

        TextMeshProUGUI cTitle = UITheme.CreateText(createBox, "CreateTitle", "NEUES VERKAUFSANGEBOT ERSTELLEN", 14f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        cTitle.gameObject.AddComponent<LayoutElement>().preferredHeight = 20f;

        // Resource selector pills
        RectTransform createTabsRow = UITheme.CreateRect("CreateResTabs", createBox);
        createTabsRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 36f;
        HorizontalLayoutGroup cthlg = createTabsRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        cthlg.spacing = 8f;
        cthlg.childControlWidth = true;
        cthlg.childControlHeight = true;
        cthlg.childForceExpandWidth = true;

        createTabButtons.Clear();
        foreach (var res in TradeableResources)
        {
            string resId = res.id;
            Button b = UITheme.CreateButton(createTabsRow, "CreateRes_" + resId, res.label,
                resId == selectedCreateResource ? UITheme.ButtonGold : UITheme.ButtonNeutral,
                UITheme.BorderSubtle, 13f, () => SelectCreateResource(resId));
            createTabButtons[resId] = b;
        }

        // Inputs + Create Button Row
        RectTransform inputsRow = UITheme.CreateRect("InputsRow", createBox);
        inputsRow.gameObject.AddComponent<LayoutElement>().preferredHeight = 44f;
        HorizontalLayoutGroup ihlg = inputsRow.gameObject.AddComponent<HorizontalLayoutGroup>();
        ihlg.spacing = 12f;
        ihlg.childControlWidth = true;
        ihlg.childControlHeight = true;
        ihlg.childForceExpandWidth = false;

        amountInput = UITheme.CreateInputField(inputsRow, "AmountInput", "Menge (z.B. 10)", 15f, 6, TMP_InputField.ContentType.IntegerNumber);
        amountInput.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

        priceInput = UITheme.CreateInputField(inputsRow, "PriceInput", "Gesamtpreis in Gold", 15f, 6, TMP_InputField.ContentType.IntegerNumber);
        priceInput.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

        Button createBtn = UITheme.CreateButton(inputsRow, "CreateOfferBtn", "ANGEBOT EINSTELLEN", UITheme.ButtonPrimary, UITheme.BorderGold, 15f, OnCreateOfferClicked);
        createBtn.gameObject.AddComponent<LayoutElement>().preferredWidth = 220f;

        panelRoot.SetActive(false);
    }

    private void AddHeaderCol(Transform parent, string title, float flex)
    {
        TextMeshProUGUI txt = UITheme.CreateText(parent, "Hdr_" + title, title, 12f, UITheme.TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
        txt.gameObject.AddComponent<LayoutElement>().flexibleWidth = flex;
    }

    private void SelectFilter(string resId)
    {
        selectedFilterResource = resId;
        foreach (var kvp in filterTabButtons)
        {
            UITheme.SetButtonBaseColor(kvp.Value, kvp.Key == selectedFilterResource ? UITheme.ButtonGold : UITheme.ButtonNeutral);
        }
        RefreshOffers();
    }

    private void SelectCreateResource(string resId)
    {
        selectedCreateResource = resId;
        foreach (var kvp in createTabButtons)
        {
            UITheme.SetButtonBaseColor(kvp.Value, kvp.Key == selectedCreateResource ? UITheme.ButtonGold : UITheme.ButtonNeutral);
        }
        RefreshBalanceText();
    }

    private void OnCreateOfferClicked()
    {
        if (TradingManager.Instance == null) return;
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

        if (TradingManager.Instance.CreateOffer(selectedCreateResource, amt, price))
        {
            amountInput.text = "";
            priceInput.text = "";
            SelectFilter(selectedCreateResource);
            RefreshBalanceText();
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
        balanceHeaderText.text = $"<color=#F2C25C>Gold: {gold}</color>   |   Vorrat ({GetLabel(selectedCreateResource)}): <b>{selectedAmt}</b>";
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
        List<TradingOffer> filtered = all.FindAll(o => o.resourceType == selectedFilterResource);
        filtered.Sort((a, b) =>
        {
            float unitA = a.amount > 0 ? (float)a.totalPrice / a.amount : float.MaxValue;
            float unitB = b.amount > 0 ? (float)b.totalPrice / b.amount : float.MaxValue;
            int cmp = unitA.CompareTo(unitB);
            return cmp != 0 ? cmp : a.timestamp.CompareTo(b.timestamp);
        });

        if (emptyOffersText != null)
            emptyOffersText.gameObject.SetActive(filtered.Count == 0);

        int localActor = NetEvents.LocalActorNumber;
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
            TextMeshProUGUI sellerTxt = UITheme.CreateText(row, "Seller", $"<color=#{hex}>{offer.sellerName}</color>" + (isMine ? " (Du)" : ""), 15f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            sellerTxt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 2.0f;

            TextMeshProUGUI amtTxt = UITheme.CreateText(row, "Amt", $"{offer.amount} {GetLabel(offer.resourceType)}", 15f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft);
            amtTxt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.1f;

            TextMeshProUGUI priceTxt = UITheme.CreateText(row, "Price", $"{offer.totalPrice} Gold", 15f, UITheme.TextGold, TextAlignmentOptions.MidlineLeft, FontStyles.Bold);
            priceTxt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.3f;

            float unitPrice = offer.amount > 0 ? (float)offer.totalPrice / offer.amount : 0f;
            TextMeshProUGUI unitTxt = UITheme.CreateText(row, "Unit", $"{unitPrice:0.0}/Stk", 13f, UITheme.TextSecondary, TextAlignmentOptions.MidlineLeft);
            unitTxt.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.1f;

            string capturedId = offer.offerId;
            if (isMine)
            {
                Button cancelBtn = UITheme.CreateButton(row, "Cancel", "STORNIEREN", UITheme.ButtonDanger, UITheme.BorderSubtle, 13f, () =>
                {
                    TradingManager.Instance.CancelOffer(capturedId);
                });
                cancelBtn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.4f;
            }
            else
            {
                bool canAfford = localGold >= offer.totalPrice;
                Button buyBtn = UITheme.CreateButton(row, "Buy", canAfford ? "KAUFEN" : "ZU TEUER",
                    canAfford ? UITheme.ButtonPrimary : UITheme.ButtonDisabled,
                    UITheme.BorderGoldSoft, 13f, () =>
                    {
                        TradingManager.Instance.BuyOffer(capturedId);
                        RefreshBalanceText();
                    });
                buyBtn.interactable = canAfford;
                buyBtn.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.4f;
            }
        }
    }

    private static string GetLabel(string id)
    {
        foreach (var r in TradeableResources)
            if (r.id == id) return r.label;
        return id;
    }
}
