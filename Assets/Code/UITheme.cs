using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// High-craft Medieval-Strategy UI Design System:
/// - Sculpted beveled 9-slice panel & button sprites with top-edge specular highlight & soft drop shadows
/// - Glossy progress bar fill sprites & tapered golden filigree divider rules
/// - Cached Resources sprite loader (zero native Sprite leaks)
/// - Animated button micro-interactions (UIButtonPolish), spring modal transitions (UIPanelAnimator),
///   and juicy floating resource delta popups (UIResourcePop)
/// - Unified input-focus & pointer-over-UI safety guards
/// </summary>
public static class UITheme
{
    // ── Crafted Obsidian-Slate & Burnished-Gold Palette ──
    public static readonly Color BackdropDim     = new Color(0.02f, 0.03f, 0.05f, 0.78f);
    public static readonly Color PanelBg         = new Color(0.08f, 0.10f, 0.14f, 0.96f);
    public static readonly Color PanelBgDeep     = new Color(0.05f, 0.06f, 0.09f, 0.98f);
    public static readonly Color CardBg          = new Color(0.12f, 0.15f, 0.21f, 0.95f);
    public static readonly Color CardBgHover     = new Color(0.18f, 0.22f, 0.30f, 0.99f);
    public static readonly Color InputBg         = new Color(0.05f, 0.07f, 0.11f, 0.99f);

    public static readonly Color BorderGold      = new Color(0.84f, 0.68f, 0.32f, 0.95f);
    public static readonly Color BorderGoldSoft  = new Color(0.80f, 0.64f, 0.30f, 0.48f);
    public static readonly Color BorderSubtle    = new Color(0.36f, 0.42f, 0.52f, 0.55f);

    public static readonly Color AccentGold      = new Color(0.96f, 0.80f, 0.38f, 1.00f);
    public static readonly Color AccentGreen     = new Color(0.20f, 0.58f, 0.34f, 1.00f);
    public static readonly Color AccentGreenHi   = new Color(0.32f, 0.82f, 0.48f, 1.00f);
    public static readonly Color AccentBlue      = new Color(0.18f, 0.46f, 0.74f, 1.00f);
    public static readonly Color AccentBlueHi    = new Color(0.30f, 0.66f, 0.96f, 1.00f);
    public static readonly Color AccentRed       = new Color(0.68f, 0.20f, 0.22f, 1.00f);
    public static readonly Color AccentRedHi     = new Color(0.90f, 0.30f, 0.32f, 1.00f);
    public static readonly Color AccentAmber     = new Color(0.78f, 0.52f, 0.14f, 1.00f);

    public static readonly Color ButtonNeutral   = new Color(0.16f, 0.20f, 0.28f, 0.97f);
    public static readonly Color ButtonPrimary   = new Color(0.19f, 0.46f, 0.28f, 0.98f);
    public static readonly Color ButtonGold      = new Color(0.62f, 0.46f, 0.15f, 0.98f);
    public static readonly Color ButtonDanger    = new Color(0.56f, 0.16f, 0.18f, 0.97f);
    public static readonly Color ButtonDisabled  = new Color(0.10f, 0.12f, 0.16f, 0.72f);

    public static readonly Color TextPrimary     = new Color(0.97f, 0.96f, 0.93f, 1.00f);
    public static readonly Color TextSecondary   = new Color(0.75f, 0.78f, 0.84f, 1.00f);
    public static readonly Color TextMuted       = new Color(0.52f, 0.56f, 0.64f, 1.00f);
    public static readonly Color TextGold        = new Color(0.98f, 0.84f, 0.46f, 1.00f);
    public static readonly Color TextPositive    = new Color(0.42f, 0.94f, 0.56f, 1.00f);
    public static readonly Color TextNegative    = new Color(0.98f, 0.44f, 0.44f, 1.00f);
    public static readonly Color TextWarning     = new Color(1.00f, 0.80f, 0.30f, 1.00f);

    // ── Procedural High-Craft Sprites (Cached) ──
    private static Sprite roundedPanelSprite;
    private static Sprite roundedSmallSprite;
    private static Sprite glossyBarSprite;
    private static Sprite taperedRuleSprite;
    private static Sprite circleSprite;
    private static Sprite whiteSprite;
    private static readonly Dictionary<string, Sprite> cachedResourceSprites = new Dictionary<string, Sprite>();

    public static Sprite RoundedPanelSprite
    {
        get
        {
            if (roundedPanelSprite == null)
                roundedPanelSprite = CreateBeveledRoundedSprite(64, 13, 2, addSpecularRim: true);
            return roundedPanelSprite;
        }
    }

    public static Sprite RoundedSmallSprite
    {
        get
        {
            if (roundedSmallSprite == null)
                roundedSmallSprite = CreateBeveledRoundedSprite(36, 8, 1, addSpecularRim: true);
            return roundedSmallSprite;
        }
    }

    public static Sprite GlossyBarSprite
    {
        get
        {
            if (glossyBarSprite == null)
                glossyBarSprite = CreateGlossyBarSprite(32, 16);
            return glossyBarSprite;
        }
    }

    public static Sprite TaperedRuleSprite
    {
        get
        {
            if (taperedRuleSprite == null)
                taperedRuleSprite = CreateTaperedRuleSprite(128, 4);
            return taperedRuleSprite;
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
                tex.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
                tex.Apply();
                whiteSprite = Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f), 100f);
            }
            return whiteSprite;
        }
    }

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

    public static bool IsPointerOverUI()
    {
        return PointerInput.IsAnyPointerOverUI();
    }

    public static bool IsPointerOverUI(int pointerId)
    {
        return PointerInput.IsTouchOverUI(pointerId);
    }

    // ── Procedural Texture Generators ──

    private static Sprite CreateBeveledRoundedSprite(int size, int radius, int borderPx, bool addSpecularRim)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;

        Color[] pixels = new Color[size * size];
        float r = radius;

        for (int y = 0; y < size; y++)
        {
            float ny = (float)y / (size - 1);
            // Rich vertical depth gradient: brighter top edge, grounded bottom
            float vGrad = Mathf.Lerp(0.84f, 1.08f, Mathf.Pow(ny, 0.8f));

            for (int x = 0; x < size; x++)
            {
                float dx = 0f, dy = 0f;
                if (x < r) dx = r - x - 0.5f;
                else if (x >= size - r) dx = x - (size - r) + 0.5f;

                if (y < r) dy = r - y - 0.5f;
                else if (y >= size - r) dy = y - (size - r) + 0.5f;

                float dist = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01(r - dist + 0.5f);

                float c = vGrad;

                // Subtle crisp inner highlight along top rim (makes panels/buttons feel sculpted!)
                if (addSpecularRim && alpha > 0.6f)
                {
                    float edgeDist = r - dist;
                    if (y >= size - 3 && edgeDist >= 0.8f && edgeDist <= 2.4f)
                        c = Mathf.Min(1.22f, c + 0.16f);
                    else if (y <= 2 && edgeDist >= 0.8f && edgeDist <= 2.2f)
                        c *= 0.88f;
                }

                float clamped = Mathf.Clamp01(c);
                pixels[y * size + x] = new Color(clamped, clamped, clamped, alpha);
            }
        }

        tex.SetPixels(pixels);
        tex.Apply();

        float pad = radius + borderPx + 2;
        Vector4 border = new Vector4(pad, pad, pad, pad);
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
    }

    private static Sprite CreateGlossyBarSprite(int w, int h)
    {
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;

        Color[] px = new Color[w * h];
        for (int y = 0; y < h; y++)
        {
            float ny = (float)y / (h - 1);
            // Crisp glossy highlight in upper half of bar
            float lum = ny > 0.55f ? Mathf.Lerp(1.06f, 1.18f, (ny - 0.55f) / 0.45f) : Mathf.Lerp(0.82f, 1.0f, ny / 0.55f);
            float c = Mathf.Clamp01(lum);
            for (int x = 0; x < w; x++) px[y * w + x] = new Color(c, c, c, 1f);
        }
        tex.SetPixels(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
    }

    private static Sprite CreateTaperedRuleSprite(int w, int h)
    {
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;

        Color[] px = new Color[w * h];
        for (int y = 0; y < h; y++)
        {
            float vy = 1f - Mathf.Abs(((float)y / (h - 1)) * 2f - 1f);
            for (int x = 0; x < w; x++)
            {
                float nx = Mathf.Abs(((float)x / (w - 1)) * 2f - 1f);
                float alpha = Mathf.Clamp01(1f - nx * nx) * Mathf.Clamp01(vy * 1.4f);
                px[y * w + x] = new Color(1f, 1f, 1f, alpha);
            }
        }
        tex.SetPixels(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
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

    // ── Safe Unity Component & Scroll Helpers (Avoids Unity fake-null ?? trap!) ──

    public static T GetOrAdd<T>(GameObject go) where T : Component
    {
        if (go == null) return null;
        T comp = go.GetComponent<T>();
        if (comp == null) comp = go.AddComponent<T>();
        return comp;
    }

    public static Shader FindSafeShader(params string[] names)
    {
        for (int i = 0; i < names.Length; i++)
        {
            Shader s = Shader.Find(names[i]);
            if (s != null) return s;
        }
        return Shader.Find("Sprites/Default");
    }

    private const string ScrollPrefKey = "UI.ScrollSensitivity";
    private static readonly List<ScrollRect> activeScrollRects = new List<ScrollRect>();
    private static float cachedScrollSensitivity = -1f;

    public const float MinScrollSensitivity = 0.5f;
    public const float MaxScrollSensitivity = 35f;
    public const float DefaultScrollSensitivity = 6.0f;

    public static float ScrollSensitivity
    {
        get
        {
            if (cachedScrollSensitivity < 0f)
            {
                cachedScrollSensitivity = Mathf.Clamp(
                    PlayerPrefs.GetFloat(ScrollPrefKey, DefaultScrollSensitivity),
                    MinScrollSensitivity,
                    MaxScrollSensitivity);
            }
            return cachedScrollSensitivity;
        }
    }

    public static void SetScrollSensitivity(float value)
    {
        cachedScrollSensitivity = Mathf.Clamp(value, MinScrollSensitivity, MaxScrollSensitivity);
        PlayerPrefs.SetFloat(ScrollPrefKey, cachedScrollSensitivity);
        PlayerPrefs.Save();

        for (int i = activeScrollRects.Count - 1; i >= 0; i--)
        {
            if (activeScrollRects[i] == null)
            {
                activeScrollRects.RemoveAt(i);
                continue;
            }
            activeScrollRects[i].scrollSensitivity = cachedScrollSensitivity;
        }
    }

    /// <summary>
    /// Configures ScrollRect with smooth inertia & user-configurable persisted scroll speed.
    /// Automatically receives live updates whenever the player adjusts the Scroll Speed slider!
    /// </summary>
    public static void ConfigureScrollRect(ScrollRect sr)
    {
        if (sr == null) return;
        sr.scrollSensitivity = ScrollSensitivity;
        sr.inertia = true;
        sr.decelerationRate = 0.12f;
        sr.movementType = ScrollRect.MovementType.Clamped;
        sr.elasticity = 0.05f;

        activeScrollRects.RemoveAll(x => x == null);
        if (!activeScrollRects.Contains(sr)) activeScrollRects.Add(sr);
    }

    /// <summary>
    /// Creates a full-bleed, aspect-ratio-preserved background image (never stretches/distorts on any screen!).
    /// </summary>
    public static Image CreateCoverBackground(RectTransform parent, string resourcePath, Color tint)
    {
        RectTransform clip = CreateRect("BackgroundClip", parent);
        clip.anchorMin = Vector2.zero;
        clip.anchorMax = Vector2.one;
        clip.offsetMin = Vector2.zero;
        clip.offsetMax = Vector2.zero;
        clip.gameObject.AddComponent<RectMask2D>();

        RectTransform bgRT = CreateRect("BackgroundImage", clip);
        bgRT.anchorMin = Vector2.zero;
        bgRT.anchorMax = Vector2.one;
        bgRT.offsetMin = Vector2.zero;
        bgRT.offsetMax = Vector2.zero;

        Image img = bgRT.gameObject.AddComponent<Image>();
        img.raycastTarget = false;

        Sprite spr = LoadCachedSprite(resourcePath);
        if (spr != null)
        {
            img.sprite = spr;
            img.color = tint;
            AspectRatioFitter fitter = bgRT.gameObject.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            fitter.aspectRatio = spr.rect.height > 0f ? (spr.rect.width / spr.rect.height) : (16f / 9f);
        }
        else
        {
            img.color = new Color(0.05f, 0.08f, 0.13f, 1f);
        }

        return img;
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
        Image img = GetOrAdd<Image>(go);
        img.sprite = smallRadius ? RoundedSmallSprite : RoundedPanelSprite;
        img.type = Image.Type.Sliced;
        img.color = bg ?? PanelBg;

        if (border.HasValue)
        {
            Outline outline = GetOrAdd<Outline>(go);
            outline.effectColor = border.Value;
            outline.effectDistance = new Vector2(1.4f, -1.4f);
        }

        // Subtle grounded drop shadow on main panels for crisp layered elevation
        if (!smallRadius)
        {
            Shadow shadow = go.GetComponent<Shadow>();
            if (shadow == null)
            {
                shadow = go.AddComponent<Shadow>();
                shadow.effectColor = new Color(0f, 0f, 0f, 0.42f);
                shadow.effectDistance = new Vector2(0f, -4f);
            }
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
        Color effectiveBorder = borderColor ?? BorderGoldSoft;
        Image img = ApplyPanelStyle(rt.gameObject, baseColor, effectiveBorder, smallRadius);
        Outline outline = rt.GetComponent<Outline>();

        Button btn = rt.gameObject.AddComponent<Button>();
        btn.targetGraphic = img;
        btn.transition = Selectable.Transition.None;

        UIButtonPolish polish = rt.gameObject.AddComponent<UIButtonPolish>();
        polish.Configure(img, baseColor, outline, effectiveBorder);

        if (!string.IsNullOrEmpty(label))
        {
            TextMeshProUGUI txt = CreateText(rt, "Label", label, fontSize, TextPrimary, TextAlignmentOptions.Center, FontStyles.Bold, false);
            txt.rectTransform.anchorMin = Vector2.zero;
            txt.rectTransform.anchorMax = Vector2.one;
            txt.rectTransform.offsetMin = new Vector2(8f, 2f);
            txt.rectTransform.offsetMax = new Vector2(-8f, -2f);
        }

        if (onClick != null) btn.onClick.AddListener(onClick);
        return btn;
    }

    public static void SetButtonBaseColor(Button btn, Color newColor)
    {
        if (btn == null) return;
        UIButtonPolish polish = btn.GetComponent<UIButtonPolish>();
        Image img = btn.GetComponent<Image>();
        if (polish != null) polish.SetBaseColor(newColor);
        else if (img != null) img.color = newColor;
    }

    public static TMP_InputField CreateInputField(
        Transform parent,
        string name,
        string placeholderText,
        float fontSize = 15f,
        int charLimit = 64,
        TMP_InputField.ContentType contentType = TMP_InputField.ContentType.Standard)
    {
        RectTransform root = CreateRect(name, parent);
        ApplyPanelStyle(root.gameObject, InputBg, BorderGoldSoft, true);

        RectTransform viewport = CreateRect("TextArea", root);
        viewport.anchorMin = Vector2.zero;
        viewport.anchorMax = Vector2.one;
        viewport.offsetMin = new Vector2(12f, 4f);
        viewport.offsetMax = new Vector2(-12f, -4f);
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
        input.selectionColor = new Color(0.84f, 0.68f, 0.32f, 0.35f);
        return input;
    }

    /// <summary>
    /// Creates a sleek tapered golden filigree divider rule that fades smoothly at both ends.
    /// </summary>
    public static GameObject CreateDivider(Transform parent, string name = "GoldRule", float height = 3f)
    {
        RectTransform rt = CreateRect(name, parent);
        Image img = rt.gameObject.AddComponent<Image>();
        img.sprite = TaperedRuleSprite;
        img.color = BorderGold;
        img.raycastTarget = false;
        LayoutElement le = rt.gameObject.AddComponent<LayoutElement>();
        le.preferredHeight = height;
        le.minHeight = height;
        return rt.gameObject;
    }
}

/// <summary>
/// Tactile button polish: hover lift + warm brightness + golden border glow + press squash + click SFX.
/// </summary>
public class UIButtonPolish : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
{
    public bool playClickSound = true;
    public float hoverScale = 1.035f;
    public float pressScale = 0.955f;

    private Image targetImage;
    private Outline targetOutline;
    private Button button;
    private Color baseColor = UITheme.ButtonNeutral;
    private Color baseBorderColor = UITheme.BorderGoldSoft;
    private bool isHovered;
    private bool isPressed;
    private Vector3 originalScale = Vector3.one;
    private bool initialized;

    public void Configure(Image img, Color color, Outline outline = null, Color? borderCol = null)
    {
        targetImage = img;
        targetOutline = outline;
        baseColor = color;
        baseBorderColor = borderCol ?? UITheme.BorderGoldSoft;
        if (targetImage != null) targetImage.color = color;
        if (targetOutline != null) targetOutline.effectColor = baseBorderColor;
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
            targetOutline = GetComponent<Outline>();
            button = GetComponent<Button>();
            if (targetImage != null) baseColor = targetImage.color;
            if (targetOutline != null) baseBorderColor = targetOutline.effectColor;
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
            targetImage.color = IsInteractable() ? baseColor : GetDisabledColor();
        if (targetOutline != null)
            targetOutline.effectColor = baseBorderColor;
    }

    private void Update()
    {
        bool interactable = IsInteractable();
        float targetScaleMult = 1f;
        Color targetCol = baseColor;
        Color targetBorder = baseBorderColor;

        if (!interactable)
        {
            targetCol = GetDisabledColor();
            targetBorder = new Color(baseBorderColor.r, baseBorderColor.g, baseBorderColor.b, baseBorderColor.a * 0.4f);
        }
        else if (isPressed)
        {
            targetCol = AdjustBrightness(baseColor, 0.84f);
            targetBorder = UITheme.AccentGold;
            targetScaleMult = pressScale;
        }
        else if (isHovered)
        {
            targetCol = AdjustBrightness(baseColor, 1.26f);
            targetBorder = UITheme.AccentGold;
            targetScaleMult = hoverScale;
        }

        float dt = Mathf.Min(Time.unscaledDeltaTime * 18f, 1f);
        if (targetImage != null)
            targetImage.color = Color.Lerp(targetImage.color, targetCol, dt);

        if (targetOutline != null)
            targetOutline.effectColor = Color.Lerp(targetOutline.effectColor, targetBorder, dt);

        Vector3 desiredScale = originalScale * targetScaleMult;
        if ((transform.localScale - desiredScale).sqrMagnitude > 0.00001f)
            transform.localScale = Vector3.Lerp(transform.localScale, desiredScale, dt);
    }

    private bool IsInteractable() => button == null || button.interactable;

    private Color GetDisabledColor() =>
        new Color(baseColor.r * 0.44f, baseColor.g * 0.44f, baseColor.b * 0.44f, baseColor.a * 0.65f);

    private static Color AdjustBrightness(Color c, float factor) =>
        new Color(
            Mathf.Clamp01(c.r * factor + (factor > 1f ? 0.035f : 0f)),
            Mathf.Clamp01(c.g * factor + (factor > 1f ? 0.032f : 0f)),
            Mathf.Clamp01(c.b * factor + (factor > 1f ? 0.025f : 0f)),
            c.a);

    public void OnPointerEnter(PointerEventData eventData) { if (IsInteractable()) isHovered = true; }
    public void OnPointerExit(PointerEventData eventData)  { isHovered = false; isPressed = false; }
    public void OnPointerDown(PointerEventData eventData)
    {
        if (!IsInteractable()) return;
        isPressed = true;
        if (playClickSound) AudioManager.Instance?.PlaySelectSound();
    }
    public void OnPointerUp(PointerEventData eventData) => isPressed = false;
}

/// <summary>
/// Smooth unscaled fade + subtle scale transition for modals, drawers, and overlays.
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
        transform.localScale = Vector3.one * 0.94f;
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
            canvasGroup = UITheme.GetOrAdd<CanvasGroup>(gameObject);
    }

    private void Update()
    {
        if (canvasGroup == null) return;
        float dt = Mathf.Min(Time.unscaledDeltaTime * 16f, 1f);
        canvasGroup.alpha = Mathf.Lerp(canvasGroup.alpha, targetAlpha, dt);

        Vector3 desiredScale = hiding ? Vector3.one * 0.95f : Vector3.one;
        transform.localScale = Vector3.Lerp(transform.localScale, desiredScale, dt);

        if (hiding && canvasGroup.alpha <= 0.03f)
        {
            canvasGroup.alpha = 0f;
            hiding = false;
            gameObject.SetActive(false);
        }
    }
}

/// <summary>
/// Juicy scale punch & floating "+X" / "-X" delta badge whenever a resource changes in the top HUD bar!
/// </summary>
public class UIResourcePop : MonoBehaviour
{
    private TextMeshProUGUI valueLabel;
    private float punchTimer;
    private Color flashColor;
    private Color normalColor = UITheme.TextPrimary;
    private Transform popupLayer;

    public void Configure(TextMeshProUGUI label, Transform layer)
    {
        valueLabel = label;
        popupLayer = layer;
    }

    public void TriggerDelta(int delta)
    {
        if (delta == 0 || valueLabel == null) return;
        punchTimer = 0.35f;
        flashColor = delta > 0 ? UITheme.TextPositive : UITheme.TextNegative;
        valueLabel.transform.localScale = Vector3.one * 1.24f;

        if (popupLayer != null && Mathf.Abs(delta) < 500)
        {
            SpawnDeltaPill(delta);
        }
    }

    private void Update()
    {
        if (punchTimer <= 0f || valueLabel == null) return;
        punchTimer -= Time.unscaledDeltaTime;
        float t = Mathf.Clamp01(punchTimer / 0.35f);
        valueLabel.transform.localScale = Vector3.Lerp(Vector3.one, Vector3.one * 1.24f, t);
        valueLabel.color = Color.Lerp(normalColor, flashColor, t);
        if (punchTimer <= 0f)
        {
            valueLabel.transform.localScale = Vector3.one;
            valueLabel.color = normalColor;
        }
    }

    private void SpawnDeltaPill(int delta)
    {
        string txt = delta > 0 ? $"+{delta}" : delta.ToString();
        Color col = delta > 0 ? UITheme.TextPositive : UITheme.TextNegative;
        TextMeshProUGUI floater = UITheme.CreateText(popupLayer, "DeltaPop", txt, 13f, col, TextAlignmentOptions.Center, FontStyles.Bold, false);
        floater.rectTransform.sizeDelta = new Vector2(56f, 22f);
        floater.rectTransform.position = transform.position + new Vector3(0f, -24f, 0f);
        floater.gameObject.AddComponent<UIFloatingDelta>().Init(floater, col);
    }

    private sealed class UIFloatingDelta : MonoBehaviour
    {
        private TextMeshProUGUI tmp;
        private Color baseCol;
        private float elapsed;

        public void Init(TextMeshProUGUI t, Color c) { tmp = t; baseCol = c; }

        private void Update()
        {
            elapsed += Time.unscaledDeltaTime;
            if (elapsed >= 0.75f) { Destroy(gameObject); return; }
            transform.position += new Vector3(0f, -26f * Time.unscaledDeltaTime, 0f);
            if (tmp != null)
            {
                Color c = baseCol;
                c.a = 1f - (elapsed / 0.75f);
                tmp.color = c;
            }
        }
    }
}
