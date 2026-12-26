using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Unified visual design system, procedural 9-slice sprites, cached resource sprites,
/// input-focus guard, and micro-interaction polish components for all game UIs.
/// </summary>
public static class UITheme
{
    // ── Unified Medieval-Strategy Palette (Deep Obsidian Slate + Warm Aged Gold) ──
    public static readonly Color BackdropDim     = new Color(0.03f, 0.04f, 0.06f, 0.72f);
    public static readonly Color PanelBg         = new Color(0.08f, 0.10f, 0.14f, 0.95f);
    public static readonly Color PanelBgDeep     = new Color(0.05f, 0.07f, 0.10f, 0.97f);
    public static readonly Color CardBg          = new Color(0.12f, 0.15f, 0.20f, 0.94f);
    public static readonly Color CardBgHover     = new Color(0.17f, 0.21f, 0.28f, 0.98f);
    public static readonly Color InputBg         = new Color(0.06f, 0.08f, 0.11f, 0.98f);

    public static readonly Color BorderGold      = new Color(0.78f, 0.63f, 0.30f, 0.90f);
    public static readonly Color BorderGoldSoft  = new Color(0.78f, 0.63f, 0.30f, 0.40f);
    public static readonly Color BorderSubtle    = new Color(0.32f, 0.37f, 0.45f, 0.55f);

    public static readonly Color AccentGold      = new Color(0.92f, 0.76f, 0.36f, 1.00f);
    public static readonly Color AccentGreen     = new Color(0.24f, 0.62f, 0.36f, 1.00f);
    public static readonly Color AccentGreenHi   = new Color(0.32f, 0.76f, 0.45f, 1.00f);
    public static readonly Color AccentBlue      = new Color(0.22f, 0.48f, 0.74f, 1.00f);
    public static readonly Color AccentBlueHi    = new Color(0.30f, 0.60f, 0.88f, 1.00f);
    public static readonly Color AccentRed       = new Color(0.68f, 0.22f, 0.22f, 1.00f);
    public static readonly Color AccentRedHi     = new Color(0.84f, 0.30f, 0.30f, 1.00f);
    public static readonly Color AccentAmber     = new Color(0.76f, 0.52f, 0.16f, 1.00f);

    public static readonly Color ButtonNeutral   = new Color(0.16f, 0.20f, 0.26f, 0.96f);
    public static readonly Color ButtonPrimary   = new Color(0.22f, 0.44f, 0.28f, 0.98f);
    public static readonly Color ButtonGold      = new Color(0.56f, 0.42f, 0.14f, 0.98f);
    public static readonly Color ButtonDanger    = new Color(0.52f, 0.17f, 0.17f, 0.96f);
    public static readonly Color ButtonDisabled  = new Color(0.11f, 0.13f, 0.16f, 0.70f);

    public static readonly Color TextPrimary     = new Color(0.96f, 0.95f, 0.91f, 1.00f);
    public static readonly Color TextSecondary   = new Color(0.74f, 0.76f, 0.80f, 1.00f);
    public static readonly Color TextMuted       = new Color(0.54f, 0.57f, 0.63f, 1.00f);
    public static readonly Color TextGold        = new Color(0.95f, 0.82f, 0.46f, 1.00f);
    public static readonly Color TextPositive    = new Color(0.45f, 0.92f, 0.56f, 1.00f);
    public static readonly Color TextNegative    = new Color(0.96f, 0.44f, 0.42f, 1.00f);
    public static readonly Color TextWarning     = new Color(0.98f, 0.78f, 0.32f, 1.00f);

    // ── Procedural 9-Slice Sprites (Cached) ──
    private static Sprite roundedPanelSprite;
    private static Sprite roundedSmallSprite;
    private static Sprite circleSprite;
    private static Sprite whiteSprite;
    private static readonly Dictionary<string, Sprite> cachedResourceSprites = new Dictionary<string, Sprite>();

    public static Sprite RoundedPanelSprite
    {
        get
        {
            if (roundedPanelSprite == null)
                roundedPanelSprite = CreateRoundedRectSprite(64, 12, 2);
            return roundedPanelSprite;
        }
    }

    public static Sprite RoundedSmallSprite
    {
        get
        {
            if (roundedSmallSprite == null)
                roundedSmallSprite = CreateRoundedRectSprite(32, 7, 1);
            return roundedSmallSprite;
        }
    }

    public static Sprite CircleSprite
    {
        get
        {
            if (circleSprite == null)
                circleSprite = CreateCircleSprite(48);
            return circleSprite;
        }
    }

    public static Sprite WhiteSprite
    {
        get
        {
            if (whiteSprite == null)
            {
                Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                Color[] px = { Color.white, Color.white, Color.white, Color.white };
                tex.SetPixels(px);
                tex.Apply();
                whiteSprite = Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f), 100f);
            }
            return whiteSprite;
        }
    }

    /// <summary>
    /// Cached Resources texture-to-sprite loader (fixes native Sprite memory leaks).
    /// </summary>
    public static Sprite LoadCachedSprite(string resourcePath)
    {
        if (string.IsNullOrEmpty(resourcePath)) return null;
        if (cachedResourceSprites.TryGetValue(resourcePath, out Sprite cached) && cached != null)
            return cached;

        Sprite direct = Resources.Load<Sprite>(resourcePath);
        if (direct != null)
        {
            cachedResourceSprites[resourcePath] = direct;
            return direct;
        }

        Texture2D tex = Resources.Load<Texture2D>(resourcePath);
        if (tex == null) return null;

        Sprite created = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        created.name = "Cached_" + resourcePath;
        cachedResourceSprites[resourcePath] = created;
        return created;
    }

    /// <summary>
    /// Returns true if the user is currently typing in any TMP_InputField or Legacy InputField.
    /// All gameplay/UI hotkeys (T, WASD, 1-4, H, S, A, Space) MUST check this before firing!
    /// </summary>
    public static bool IsTypingInInputField()
    {
        if (EventSystem.current == null) return false;
        GameObject selected = EventSystem.current.currentSelectedGameObject;
        if (selected == null) return false;

        TMP_InputField tmpInput = selected.GetComponent<TMP_InputField>();
        if (tmpInput != null && tmpInput.isFocused) return true;

        InputField legacyInput = selected.GetComponent<InputField>();
        if (legacyInput != null && legacyInput.isFocused) return true;

        return false;
    }

    /// <summary>
    /// Safely checks whether the pointer is currently over any raycast-blocking UI element.
    /// </summary>
    public static bool IsPointerOverUI()
    {
        return EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
    }

    // ── Procedural 9-Slice Texture Generators ──
    private static Sprite CreateRoundedRectSprite(int size, int radius, int borderPx)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;

        Color[] pixels = new Color[size * size];
        float r = radius;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = 0f;
                float dy = 0f;

                if (x < r) dx = r - x - 0.5f;
                else if (x >= size - r) dx = x - (size - r) + 0.5f;

                if (y < r) dy = r - y - 0.5f;
                else if (y >= size - r) dy = y - (size - r) + 0.5f;

                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01(r - dist + 0.5f);

                // Subtle top-to-bottom sheen baked into neutral white so tinting looks crisp
                float vGrad = Mathf.Lerp(0.92f, 1.04f, (float)y / (size - 1));
                float c = Mathf.Clamp01(vGrad);
                pixels[y * size + x] = new Color(c, c, c, alpha);
            }
        }

        tex.SetPixels(pixels);
        tex.Apply();

        float pad = radius + borderPx;
        Vector4 border = new Vector4(pad, pad, pad, pad);
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
    }

    private static Sprite CreateCircleSprite(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;

        Color[] pixels = new Color[size * size];
        float half = size * 0.5f;
        float rad = half - 1f;

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(half, half));
                float a = Mathf.Clamp01(rad - d + 0.5f);
                pixels[y * size + x] = new Color(1f, 1f, 1f, a);
            }
        }

        tex.SetPixels(pixels);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    // ── UI Factory Helpers ──

    public static RectTransform CreateRect(string name, Transform parent)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go.GetComponent<RectTransform>();
    }

    public static Image ApplyPanelStyle(GameObject go, Color? bg = null, Color? border = null, bool smallRadius = false)
    {
        Image img = go.GetComponent<Image>() ?? go.AddComponent<Image>();
        img.sprite = smallRadius ? RoundedSmallSprite : RoundedPanelSprite;
        img.type = Image.Type.Sliced;
        img.color = bg ?? PanelBg;

        if (border.HasValue)
        {
            Outline outline = go.GetComponent<Outline>() ?? go.AddComponent<Outline>();
            outline.effectColor = border.Value;
            outline.effectDistance = new Vector2(1.5f, -1.5f);
        }

        return img;
    }

    public static TextMeshProUGUI CreateText(
        Transform parent,
        string name,
        string value,
        float fontSize,
        Color color,
        TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft,
        FontStyles style = FontStyles.Normal,
        bool raycastTarget = false)
    {
        RectTransform rt = CreateRect(name, parent);
        TextMeshProUGUI tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
        tmp.text = value;
        tmp.fontSize = fontSize;
        tmp.color = color;
        tmp.alignment = alignment;
        tmp.fontStyle = style;
        tmp.raycastTarget = raycastTarget;
        tmp.textWrappingMode = TextWrappingModes.Normal;
        return tmp;
    }

    /// <summary>
    /// Creates a crisp, properly tinted button with smooth hover/press scale + brightness animation
    /// (avoids Unity's double-multiplication muddy hover bug by tinting a white-neutral Image via ColorBlock
    /// or driving clean unscaled lerps in UIButtonPolish).
    /// </summary>
    public static Button CreateButton(
        Transform parent,
        string name,
        string label,
        Color baseColor,
        Color? borderColor = null,
        float fontSize = 15f,
        UnityEngine.Events.UnityAction onClick = null,
        bool smallRadius = true)
    {
        RectTransform rt = CreateRect(name, parent);
        Image img = ApplyPanelStyle(rt.gameObject, baseColor, borderColor ?? BorderGoldSoft, smallRadius);

        Button btn = rt.gameObject.AddComponent<Button>();
        btn.targetGraphic = img;
        btn.transition = Selectable.Transition.None; // Driven smoothly by UIButtonPolish

        UIButtonPolish polish = rt.gameObject.AddComponent<UIButtonPolish>();
        polish.Configure(img, baseColor);

        if (!string.IsNullOrEmpty(label))
        {
            TextMeshProUGUI txt = CreateText(rt, "Label", label, fontSize, TextPrimary, TextAlignmentOptions.Center, FontStyles.Bold, false);
            txt.rectTransform.anchorMin = Vector2.zero;
            txt.rectTransform.anchorMax = Vector2.one;
            txt.rectTransform.offsetMin = new Vector2(8f, 2f);
            txt.rectTransform.offsetMax = new Vector2(-8f, -2f);
        }

        if (onClick != null)
        {
            btn.onClick.AddListener(onClick);
        }

        return btn;
    }

    public static void SetButtonBaseColor(Button btn, Color newColor)
    {
        if (btn == null) return;
        UIButtonPolish polish = btn.GetComponent<UIButtonPolish>();
        Image img = btn.GetComponent<Image>();
        if (polish != null)
        {
            polish.SetBaseColor(newColor);
        }
        else if (img != null)
        {
            img.color = newColor;
        }
    }

    /// <summary>
    /// Creates a properly masked TMP_InputField with dedicated RectMask2D TextArea viewport so text & caret never overflow.
    /// </summary>
    public static TMP_InputField CreateInputField(
        Transform parent,
        string name,
        string placeholderText,
        float fontSize = 15f,
        int charLimit = 64,
        TMP_InputField.ContentType contentType = TMP_InputField.ContentType.Standard)
    {
        RectTransform root = CreateRect(name, parent);
        ApplyPanelStyle(root.gameObject, InputBg, BorderSubtle, true);

        RectTransform viewport = CreateRect("TextArea", root);
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = new Vector2(10f, 4f);
        viewport.offsetMax = new Vector2(-10f, -4f);
        viewport.gameObject.AddComponent<RectMask2D>();

        TextMeshProUGUI placeholder = CreateText(viewport, "Placeholder", placeholderText, fontSize, TextMuted, TextAlignmentOptions.MidlineLeft, FontStyles.Italic, false);
        placeholder.rectTransform.anchorMin = Vector2.zero;
        placeholder.rectTransform.anchorMax = Vector2.one;
        placeholder.rectTransform.offsetMin = Vector2.zero;
        placeholder.rectTransform.offsetMax = Vector2.zero;
        placeholder.textWrappingMode = TextWrappingModes.NoWrap;

        TextMeshProUGUI textComp = CreateText(viewport, "Text", "", fontSize, TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, false);
        textComp.rectTransform.anchorMin = Vector2.zero;
        textComp.rectTransform.anchorMax = Vector2.one;
        textComp.rectTransform.offsetMin = Vector2.zero;
        textComp.rectTransform.offsetMax = Vector2.zero;
        textComp.textWrappingMode = TextWrappingModes.NoWrap;

        TMP_InputField input = root.gameObject.AddComponent<TMP_InputField>();
        input.textViewport = viewport;
        input.textComponent = textComp;
        input.placeholder = placeholder;
        input.characterLimit = charLimit;
        input.contentType = contentType;
        input.caretColor = AccentGold;
        input.selectionColor = new Color(0.78f, 0.63f, 0.30f, 0.35f);

        return input;
    }

    public static GameObject CreateDivider(Transform parent, string name = "Divider", float height = 1.5f)
    {
        RectTransform rt = CreateRect(name, parent);
        Image img = rt.gameObject.AddComponent<Image>();
        img.color = BorderGoldSoft;
        img.raycastTarget = false;
        LayoutElement le = rt.gameObject.AddComponent<LayoutElement>();
        le.preferredHeight = height;
        le.minHeight = height;
        return rt.gameObject;
    }
}

/// <summary>
/// Smooth hover brightness, subtle scale punch, disabled dimming, and click SFX for any UGUI Button.
/// Uses unscaledDeltaTime so UI remains buttery smooth regardless of GameSpeed or pause.
/// </summary>
public class UIButtonPolish : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
{
    public bool playClickSound = true;
    public float hoverScale = 1.03f;
    public float pressScale = 0.96f;

    private Image targetImage;
    private Button button;
    private Color baseColor = UITheme.ButtonNeutral;
    private bool isHovered;
    private bool isPressed;
    private Vector3 originalScale = Vector3.one;
    private bool initialized;

    public void Configure(Image img, Color color)
    {
        targetImage = img;
        baseColor = color;
        if (targetImage != null) targetImage.color = color;
        button = GetComponent<Button>();
        originalScale = transform.localScale;
        initialized = true;
    }

    public void SetBaseColor(Color color)
    {
        baseColor = color;
        if (targetImage == null) targetImage = GetComponent<Image>();
        if (targetImage != null && !isHovered && !isPressed)
        {
            targetImage.color = IsInteractable() ? baseColor : GetDisabledColor();
        }
    }

    private void Awake()
    {
        if (!initialized)
        {
            targetImage = GetComponent<Image>();
            button = GetComponent<Button>();
            if (targetImage != null) baseColor = targetImage.color;
            originalScale = transform.localScale;
            initialized = true;
        }
    }

    private void OnDisable()
    {
        isHovered = false;
        isPressed = false;
        transform.localScale = originalScale;
        if (targetImage != null)
        {
            targetImage.color = IsInteractable() ? baseColor : GetDisabledColor();
        }
    }

    private void Update()
    {
        bool interactable = IsInteractable();
        float targetScaleMult = 1f;
        Color targetCol = baseColor;

        if (!interactable)
        {
            targetCol = GetDisabledColor();
            targetScaleMult = 1f;
        }
        else if (isPressed)
        {
            targetCol = AdjustBrightness(baseColor, 0.85f);
            targetScaleMult = pressScale;
        }
        else if (isHovered)
        {
            targetCol = AdjustBrightness(baseColor, 1.24f);
            targetScaleMult = hoverScale;
        }

        float dt = Mathf.Min(Time.unscaledDeltaTime * 16f, 1f);
        if (targetImage != null)
        {
            targetImage.color = Color.Lerp(targetImage.color, targetCol, dt);
        }

        Vector3 desiredScale = originalScale * targetScaleMult;
        if ((transform.localScale - desiredScale).sqrMagnitude > 0.00001f)
        {
            transform.localScale = Vector3.Lerp(transform.localScale, desiredScale, dt);
        }
    }

    private bool IsInteractable()
    {
        return button == null || button.interactable;
    }

    private Color GetDisabledColor()
    {
        return new Color(baseColor.r * 0.45f, baseColor.g * 0.45f, baseColor.b * 0.45f, baseColor.a * 0.65f);
    }

    private static Color AdjustBrightness(Color c, float factor)
    {
        return new Color(
            Mathf.Clamp01(c.r * factor + (factor > 1f ? 0.03f : 0f)),
            Mathf.Clamp01(c.g * factor + (factor > 1f ? 0.03f : 0f)),
            Mathf.Clamp01(c.b * factor + (factor > 1f ? 0.03f : 0f)),
            c.a);
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        if (!IsInteractable()) return;
        isHovered = true;
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        isHovered = false;
        isPressed = false;
    }

    public void OnPointerDown(PointerEventData eventData)
    {
        if (!IsInteractable()) return;
        isPressed = true;
        if (playClickSound) AudioManager.Instance?.PlaySelectSound();
    }

    public void OnPointerUp(PointerEventData eventData)
    {
        isPressed = false;
    }
}

/// <summary>
/// Smooth unscaled fade + subtle scale-in animator for modal dialogs and floating panels.
/// </summary>
public class UIPanelAnimator : MonoBehaviour
{
    private CanvasGroup canvasGroup;
    private float targetAlpha = 1f;
    private bool hiding;

    public void ShowAnimated()
    {
        EnsureCanvasGroup();
        hiding = false;
        gameObject.SetActive(true);
        canvasGroup.alpha = 0f;
        canvasGroup.interactable = true;
        canvasGroup.blocksRaycasts = true;
        transform.localScale = Vector3.one * 0.95f;
        targetAlpha = 1f;
    }

    public void HideAnimated()
    {
        if (!gameObject.activeSelf) return;
        EnsureCanvasGroup();
        hiding = true;
        canvasGroup.interactable = false;
        canvasGroup.blocksRaycasts = false;
        targetAlpha = 0f;
    }

    private void EnsureCanvasGroup()
    {
        if (canvasGroup == null)
            canvasGroup = GetComponent<CanvasGroup>() ?? gameObject.AddComponent<CanvasGroup>();
    }

    private void Update()
    {
        if (canvasGroup == null) return;
        float dt = Mathf.Min(Time.unscaledDeltaTime * 14f, 1f);
        canvasGroup.alpha = Mathf.Lerp(canvasGroup.alpha, targetAlpha, dt);

        Vector3 desiredScale = hiding ? Vector3.one * 0.96f : Vector3.one;
        transform.localScale = Vector3.Lerp(transform.localScale, desiredScale, dt);

        if (hiding && canvasGroup.alpha <= 0.03f)
        {
            canvasGroup.alpha = 0f;
            hiding = false;
            gameObject.SetActive(false);
        }
    }
}
