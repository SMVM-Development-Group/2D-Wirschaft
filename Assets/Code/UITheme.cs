using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

/// <summary>Shared styles, icons and controls for the in-game canvas.</summary>
public static class UITheme
{
    public static readonly Color BackdropDim    = new Color32(3, 14, 21, 165);
    public static readonly Color PanelBg        = new Color32(12, 40, 50, 247);
    public static readonly Color PanelBgDeep    = new Color32(7, 26, 37, 245);
    public static readonly Color CardBg         = new Color32(24, 58, 68, 255);
    public static readonly Color CardBgHover    = new Color32(40, 80, 90, 255);
    public static readonly Color InputBg        = new Color32(11, 33, 42, 255);

    // Keep the existing theme keys for panels created by other game systems.
    public static readonly Color BorderGold     = new Color32(235, 190, 113, 100);
    public static readonly Color BorderGoldSoft = new Color32(235, 190, 113, 32);
    public static readonly Color BorderSubtle   = new Color32(191, 224, 216, 27);
    public static readonly Color AccentGold     = new Color32(245, 193, 104, 255);
    public static readonly Color AccentGreen    = new Color32(18, 117, 80, 255);
    public static readonly Color AccentGreenHi  = new Color32(78, 218, 154, 255);
    public static readonly Color AccentBlue     = new Color32(24, 90, 115, 255);
    public static readonly Color AccentBlueHi   = new Color32(104, 218, 210, 255);
    public static readonly Color AccentRed      = new Color32(174, 46, 60, 255);
    public static readonly Color AccentRedHi    = new Color32(240, 82, 91, 255);
    public static readonly Color AccentAmber    = new Color32(221, 147, 46, 255);

    public static readonly Color ButtonNeutral  = new Color32(36, 72, 81, 255);
    public static readonly Color ButtonPrimary  = new Color32(13, 112, 106, 255);
    public static readonly Color ButtonGold     = new Color32(131, 83, 30, 255);
    public static readonly Color ButtonDanger   = new Color32(149, 53, 46, 255);
    public static readonly Color ButtonDisabled = new Color32(23, 45, 54, 220);

    public static readonly Color TextPrimary    = new Color32(255, 249, 235, 255);
    public static readonly Color TextSecondary  = new Color32(201, 222, 220, 255);
    public static readonly Color TextMuted      = new Color32(167, 193, 194, 255);
    public static readonly Color TextGold       = new Color32(255, 218, 153, 255);
    public static readonly Color TextPositive   = new Color32(123, 236, 185, 255);
    public static readonly Color TextNegative   = new Color32(255, 145, 145, 255);
    public static readonly Color TextWarning    = new Color32(255, 210, 105, 255);

    private static int escapeConsumedFrame = -1;
    public static void ConsumeEscapeThisFrame() => escapeConsumedFrame = Time.frameCount;
    public static bool WasEscapeConsumedThisFrame => escapeConsumedFrame == Time.frameCount;

    private static Sprite hudSprite;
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
                roundedPanelSprite = CreateRoundedSprite(64, 21);
            return roundedPanelSprite;
        }
    }

    public static Sprite RoundedSmallSprite
    {
        get
        {
            if (roundedSmallSprite == null)
                roundedSmallSprite = CreateRoundedSprite(36, 11);
            return roundedSmallSprite;
        }
    }

    public static Sprite GlossyBarSprite => WhiteSprite;
    public static Sprite TaperedRuleSprite => WhiteSprite;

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
                tex.name = "UITheme_White";
                tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
                tex.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
                tex.Apply();
                whiteSprite = Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f), 100f);
                whiteSprite.name = "UITheme_WhiteSprite";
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

    // ── Unified Game Icon & Localized Name Registry ──

    public static Sprite GetUiIcon(string iconName)
    {
        if (string.IsNullOrEmpty(iconName)) return null;
        return LoadCachedSprite("UI/" + iconName);
    }

    public static Sprite GetResourceIcon(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        switch (id.ToLowerInvariant())
        {
            case "holz": return GetUiIcon("icon_wood") ?? LoadCachedSprite("Wood_Overlay");
            case "stein": return GetUiIcon("icon_stone") ?? LoadCachedSprite("Stone_Overlay");
            case "eisen": return GetUiIcon("icon_iron") ?? LoadCachedSprite("Iron_Overlay");
            case "gold": return GetUiIcon("icon_gold") ?? LoadCachedSprite("Gold_Overlay");
            case "weizen": return GetUiIcon("icon_wheat") ?? LoadCachedSprite("Wheat_Overlay");
            case "fleisch": return GetUiIcon("icon_meat") ?? LoadCachedSprite("Meat_Overlay");
            case "wüstenfrucht":
            case "wuestenfrucht":
            case "frucht": return GetUiIcon("icon_fruit") ?? LoadCachedSprite("Fruit_Overlay");
            case "bevolkerung":
            case "bevölkerung": return GetUiIcon("icon_population");
            case "soldaten": return GetUiIcon("icon_soldiers") ?? LoadCachedSprite("Textures/schwertkämpfer");
            case "stimmung": return GetMoodIcon(VillagerManager.Instance != null ? VillagerManager.Instance.globalMood : 65f);
            default: return null;
        }
    }

    public static Sprite GetMoodIcon(float mood)
    {
        if (mood >= 60f) return GetUiIcon("mood_good") ?? LoadCachedSprite("Textures/Gutemood");
        if (mood >= 35f) return GetUiIcon("mood_ok") ?? LoadCachedSprite("Textures/okemood");
        return GetUiIcon("mood_bad") ?? LoadCachedSprite("Textures/schlechtemood");
    }

    public static Sprite GetSoldierIcon(SoldierType type)
    {
        switch (type)
        {
            case SoldierType.Spear:  return LoadCachedSprite("Textures/speersoldat");
            case SoldierType.Shield: return LoadCachedSprite("Textures/schildsoldat");
            case SoldierType.Sword:  return LoadCachedSprite("Textures/schwertkämpfer");
            case SoldierType.Bow:    return LoadCachedSprite("Textures/bogensoldat");
            default: return GetUiIcon("icon_soldiers");
        }
    }

    public static string GetResourceDisplayName(string id)
    {
        if (string.IsNullOrEmpty(id)) return "";
        switch (id.ToLowerInvariant())
        {
            case "holz": return "Holz";
            case "stein": return "Stein";
            case "eisen": return "Eisen";
            case "gold": return "Gold";
            case "weizen": return "Weizen";
            case "fleisch": return "Fleisch";
            case "wüstenfrucht":
            case "wuestenfrucht":
            case "frucht": return "Wüstenfrucht";
            case "bevolkerung":
            case "bevölkerung": return "Bevölkerung";
            case "soldaten": return "Soldaten";
            case "stimmung": return "Stimmung";
            default: return char.ToUpperInvariant(id[0]) + (id.Length > 1 ? id.Substring(1) : "");
        }
    }

    public static string GetLocalizedBuildingName(BuildingData data)
    {
        if (data == null) return "Gebäude";
        switch (data.buildingName)
        {
            case "Eisenmiene": return "Eisenmine";
            case "Goldmiene": return "Goldmine";
            case "Viehof": return "Viehhof";
            case "Small Ship": return "Kleines Handelsschiff";
            case "Medium Ship": return "Mittleres Handelsschiff";
            case "Big Ship":
            case "Large Ship": return "Großes Kriegsschiff";
            default: return data.buildingName;
        }
    }

    public static string FormatCompact(int value)
    {
        int abs = Mathf.Abs(value);
        if (abs >= 100000) return $"{value / 1000f:0}k";
        if (abs >= 10000) return $"{value / 1000f:0.0}k";
        return value.ToString();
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

    public static bool IsPointerOverUI() => PointerInput.IsAnyPointerOverUI();
    public static bool IsPointerOverUI(int pointerId) => PointerInput.IsTouchOverUI(pointerId);

    private static Sprite CreateRoundedSprite(int size, int radius, bool hud = false)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = $"UITheme_Rounded_{size}",
            hideFlags = HideFlags.DontUnloadUnusedAsset,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        var pixels = new Color32[size * size];
        float center = size * .5f;
        for (int y = 0; y < size; y++)
        {
            float dy = Mathf.Max(0, Mathf.Abs(y + .5f - center) - center + radius);
            float t = (float)y / (size - 1);
            // The HUD's sea glass and brass edge share a single nine-sliced texture.
            Color surface = Color.Lerp(PanelBgDeep, PanelBg, t);
            Color rim = Color.Lerp(new Color32(88, 75, 52, 255), new Color32(208, 172, 103, 255), t);
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(0, Mathf.Abs(x + .5f - center) - center + radius);
                float edge = radius - Mathf.Sqrt(dx * dx + dy * dy);
                Color pixel = hud ? Color.Lerp(rim, surface, Mathf.Clamp01(edge - .45f)) : Color.white;
                pixel.a *= Mathf.Clamp01(edge + .5f);
                pixels[y * size + x] = pixel;
            }
        }
        tex.SetPixels32(pixels);
        tex.Apply(false, true);
        return Sprite.Create(tex, new Rect(0, 0, size, size), Vector2.one * .5f, 100f, 0,
            SpriteMeshType.FullRect, Vector4.one * (radius + 1));
    }

    private static Sprite CreateCircleSprite(int size)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.name = "UITheme_Circle";
        tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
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
        Sprite s = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
        s.name = "UITheme_Circle_Sprite";
        return s;
    }

    // ── Safe Unity Component & Scroll Helpers ──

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

    public static Image ApplyHudStyle(GameObject go)
    {
        if (hudSprite == null) hudSprite = CreateRoundedSprite(56, 16, true);
        Image img = GetOrAdd<Image>(go);
        img.sprite = hudSprite;
        img.type = Image.Type.Sliced;
        img.color = Color.white;
        return img;
    }

    public static Image ApplyPanelStyle(GameObject go, Color? bg = null, Color? border = null, bool smallRadius = false)
    {
        Image img = GetOrAdd<Image>(go);
        img.sprite = smallRadius ? RoundedSmallSprite : RoundedPanelSprite;
        img.type = Image.Type.Sliced;
        img.color = bg ?? PanelBg;

        if (border.HasValue && border.Value != BorderGoldSoft && border.Value != BorderSubtle)
        {
            Outline outline = GetOrAdd<Outline>(go);
            outline.effectColor = border.Value;
            outline.effectDistance = new Vector2(.75f, -.75f);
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

    public static Image CreateIcon(Transform parent, string name, Sprite sprite, float size, Color? tint = null)
    {
        RectTransform rt = CreateRect(name, parent);
        rt.sizeDelta = new Vector2(size, size);
        Image img = rt.gameObject.AddComponent<Image>();
        img.sprite = sprite;
        img.preserveAspect = true;
        img.color = tint ?? Color.white;
        img.raycastTarget = false;
        LayoutElement le = rt.gameObject.AddComponent<LayoutElement>();
        le.preferredWidth = size;
        le.preferredHeight = size;
        le.minWidth = size;
        le.minHeight = size;
        return img;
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
            TextMeshProUGUI txt = CreateText(rt, "Label", label, PointerInput.Mobile ? Mathf.Max(14f, fontSize) : fontSize, TextPrimary, TextAlignmentOptions.Center, FontStyles.Bold, false);
            txt.rectTransform.anchorMin = Vector2.zero;
            txt.rectTransform.anchorMax = Vector2.one;
            float inset = label.Length == 1 ? 1f : 5f;
            txt.rectTransform.offsetMin = new Vector2(inset, 1f);
            txt.rectTransform.offsetMax = -txt.rectTransform.offsetMin;
            polish.label = txt;
            txt.enableAutoSizing = true;
            txt.fontSizeMax = txt.fontSize;
            txt.fontSizeMin = Mathf.Min(txt.fontSize, Mathf.Max(10f, txt.fontSize * .78f));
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
        input.caretColor = AccentBlueHi;
        input.selectionColor = new Color(0.17f, 0.68f, .65f, 0.42f);
        return input;
    }

    public static GameObject CreateDivider(Transform parent, string name = "GoldRule", float height = 1f)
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
/// Tactile button polish with zero-overhead convergence:
/// - Stops mutating Image/Outline colors once settled (eliminates per-frame Canvas mesh rebuilds!)
/// - Fires click SFX on Button.onClick instead of PointerDown (scrolling never triggers phantom clicks!)
/// </summary>
public class UIButtonPolish : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
{
    internal TextMeshProUGUI label;
    public bool playClickSound = true;
    public float hoverScale = 1f;
    public float pressScale = 0.975f;

    private Image targetImage;
    private Outline targetOutline;
    private Button button;
    private Color baseColor = UITheme.ButtonNeutral;
    private Color baseBorderColor = UITheme.BorderGoldSoft;
    private bool isHovered;
    private bool isPressed;
    private bool lastInteractable = true;
    private bool dirty = true;
    private Vector3 originalScale = Vector3.one;
    private bool initialized;
    private bool clickHooked;

    public void Configure(Image img, Color color, Outline outline = null, Color? borderCol = null)
    {
        targetImage = img;
        targetOutline = outline;
        baseColor = color;
        baseBorderColor = borderCol ?? UITheme.BorderGoldSoft;
        if (targetImage != null) targetImage.color = color;
        if (targetOutline != null) targetOutline.effectColor = baseBorderColor;
        button = GetComponent<Button>();
        HookClickAudio();
        originalScale = transform.localScale;
        lastInteractable = IsInteractable();
        initialized = true;
        dirty = true;
    }

    public void SetBaseColor(Color color)
    {
        if (ColorsNearlyEqual(baseColor, color)) return;
        baseColor = color;
        if (targetImage == null) targetImage = GetComponent<Image>();
        dirty = true;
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
            lastInteractable = IsInteractable();
            initialized = true;
            dirty = true;
        }
        HookClickAudio();
    }

    private void HookClickAudio()
    {
        if (clickHooked || button == null) return;
        clickHooked = true;
        button.onClick.AddListener(OnButtonClickedAudio);
    }

    private void OnButtonClickedAudio()
    {
        if (playClickSound && IsInteractable())
            AudioManager.Instance?.PlaySelectSound();
    }

    private void OnDisable()
    {
        isHovered = false;
        isPressed = false;
        dirty = true;
        transform.localScale = originalScale;
        if (targetImage != null)
            targetImage.color = IsInteractable() ? baseColor : GetDisabledColor();
        if (targetOutline != null)
            targetOutline.effectColor = baseBorderColor;
    }

    private void Update()
    {
        bool interactable = IsInteractable();
        if (interactable != lastInteractable)
        {
            lastInteractable = interactable;
            if (!interactable) { isHovered = false; isPressed = false; }
            dirty = true;
        }

        if (!dirty) return;
        if (label != null) label.canvasRenderer.SetAlpha(interactable ? 1f : .68f);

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
            targetCol = baseColor.a == 0 ? UITheme.CardBg : Color.Lerp(baseColor, Color.black, .15f);
            targetBorder = UITheme.BorderGold;
            targetScaleMult = pressScale;
        }
        else if (isHovered)
        {
            targetCol = baseColor.a == 0 ? UITheme.CardBgHover :
                Color.Lerp(baseColor, Color.white, baseColor == UITheme.ButtonPrimary ? .025f : .07f);
            targetBorder = UITheme.BorderGold;
            targetScaleMult = hoverScale;
        }

        float dt = Mathf.Min(Time.unscaledDeltaTime * 18f, 1f);
        bool stillMoving = false;

        if (targetImage != null)
        {
            if (ColorsNearlyEqual(targetImage.color, targetCol)) targetImage.color = targetCol;
            else { targetImage.color = Color.Lerp(targetImage.color, targetCol, dt); stillMoving = true; }
        }

        if (targetOutline != null)
        {
            if (ColorsNearlyEqual(targetOutline.effectColor, targetBorder)) targetOutline.effectColor = targetBorder;
            else { targetOutline.effectColor = Color.Lerp(targetOutline.effectColor, targetBorder, dt); stillMoving = true; }
        }

        Vector3 desiredScale = originalScale * targetScaleMult;
        if ((transform.localScale - desiredScale).sqrMagnitude > 0.00002f)
        {
            transform.localScale = Vector3.Lerp(transform.localScale, desiredScale, dt);
            stillMoving = true;
        }
        else if (transform.localScale != desiredScale)
        {
            transform.localScale = desiredScale;
        }

        dirty = stillMoving;
    }

    private bool IsInteractable() => button == null || button.interactable;

    private static bool ColorsNearlyEqual(Color a, Color b) =>
        Mathf.Abs(a.r - b.r) < 0.004f &&
        Mathf.Abs(a.g - b.g) < 0.004f &&
        Mathf.Abs(a.b - b.b) < 0.004f &&
        Mathf.Abs(a.a - b.a) < 0.004f;

    private Color GetDisabledColor() => UITheme.ButtonDisabled;

    public void OnPointerEnter(PointerEventData eventData) { if (IsInteractable()) { isHovered = true; dirty = true; } }
    public void OnPointerExit(PointerEventData eventData)  { isHovered = false; isPressed = false; dirty = true; }
    public void OnPointerDown(PointerEventData eventData)  { if (IsInteractable()) { isPressed = true; dirty = true; } }
    public void OnPointerUp(PointerEventData eventData)    { isPressed = false; dirty = true; }
}

/// <summary>
/// Smooth unscaled fade + spring scale transition for modals & overlays.
/// Assign windowTarget on fullscreen dimmed modals so only the inner window scales while the backdrop stays full-bleed!
/// </summary>
public class UIPanelAnimator : MonoBehaviour
{
    public Transform windowTarget;

    private CanvasGroup canvasGroup;
    private float animProgress;
    private bool showing;
    private bool animating;

    public bool IsShowing => gameObject.activeSelf && showing;

    public void ShowAnimated()
    {
        EnsureCanvasGroup();
        showing = true;
        animating = true;
        animProgress = 0f;
        gameObject.SetActive(true);
        canvasGroup.alpha = 0f;
        canvasGroup.interactable = true;
        canvasGroup.blocksRaycasts = true;
        GetScaleTarget().localScale = Vector3.one * 0.97f;
    }

    public void HideAnimated()
    {
        if (!gameObject.activeSelf) { showing = false; return; }
        EnsureCanvasGroup();
        showing = false;
        animating = true;
        animProgress = 0f;
        canvasGroup.interactable = false;
        canvasGroup.blocksRaycasts = false;
    }

    private Transform GetScaleTarget() => windowTarget != null ? windowTarget : transform;

    private void EnsureCanvasGroup()
    {
        if (canvasGroup == null)
            canvasGroup = UITheme.GetOrAdd<CanvasGroup>(gameObject);
    }

    private void Update()
    {
        if (!animating || canvasGroup == null) return;
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        Transform target = GetScaleTarget();

        if (showing)
        {
            animProgress = Mathf.Clamp01(animProgress + dt / 0.18f);
            float easeOut = 1f - Mathf.Pow(1f - animProgress, 3f);
            canvasGroup.alpha = easeOut;
            target.localScale = Vector3.one * Mathf.Lerp(.97f, 1f, easeOut);

            if (animProgress >= 1f)
            {
                canvasGroup.alpha = 1f;
                target.localScale = Vector3.one;
                animating = false;
            }
        }
        else
        {
            animProgress = Mathf.Clamp01(animProgress + dt / 0.14f);
            canvasGroup.alpha = 1f - animProgress;
            target.localScale = Vector3.one * Mathf.Lerp(1f, 0.95f, animProgress);

            if (animProgress >= 1f)
            {
                canvasGroup.alpha = 0f;
                target.localScale = Vector3.one;
                animating = false;
                gameObject.SetActive(false);
            }
        }
    }
}

/// <summary>
/// Juicy scale punch & Canvas-space staggered "+X" / "-X" delta badge whenever a resource changes!
/// </summary>
public class UIResourcePop : MonoBehaviour
{
    private TextMeshProUGUI valueLabel;
    private float punchTimer;
    private Color flashColor;
    private Color savedNormalColor = UITheme.TextPrimary;
    private Transform popupLayer;
    private int staggerIndex;

    public void Configure(TextMeshProUGUI label, Transform layer)
    {
        valueLabel = label;
        popupLayer = layer;
    }

    public void TriggerDelta(int delta)
    {
        if (delta == 0 || valueLabel == null) return;
        if (punchTimer <= 0f) savedNormalColor = valueLabel.color;
        punchTimer = 0.34f;
        flashColor = delta > 0 ? UITheme.TextPositive : UITheme.TextNegative;
        valueLabel.transform.localScale = Vector3.one * 1.22f;

        if (popupLayer != null && Mathf.Abs(delta) < 500)
        {
            SpawnDeltaPill(delta);
        }
    }

    private void Update()
    {
        if (punchTimer <= 0f || valueLabel == null) return;
        punchTimer -= Time.unscaledDeltaTime;
        float t = Mathf.Clamp01(punchTimer / 0.34f);
        valueLabel.transform.localScale = Vector3.Lerp(Vector3.one, Vector3.one * 1.22f, t);
        valueLabel.color = Color.Lerp(savedNormalColor, flashColor, t);
        if (punchTimer <= 0f)
        {
            valueLabel.transform.localScale = Vector3.one;
            valueLabel.color = savedNormalColor;
        }
    }

    private void SpawnDeltaPill(int delta)
    {
        RectTransform layerRT = popupLayer as RectTransform;
        if (layerRT == null) return;

        string txt = delta > 0 ? $"+{delta}" : delta.ToString();
        Color col = delta > 0 ? UITheme.TextPositive : UITheme.TextNegative;
        TextMeshProUGUI floater = UITheme.CreateText(popupLayer, "DeltaPop", txt, 13f, col, TextAlignmentOptions.Center, FontStyles.Bold, false);
        floater.rectTransform.sizeDelta = new Vector2(64f, 22f);

        Vector2 localPos = layerRT.InverseTransformPoint(transform.position);
        float staggerY = (staggerIndex % 3) * -14f;
        staggerIndex++;
        floater.rectTransform.anchoredPosition = localPos + new Vector2(0f, -26f + staggerY);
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
            if (elapsed >= 0.78f) { Destroy(gameObject); return; }
            RectTransform rt = transform as RectTransform;
            if (rt != null) rt.anchoredPosition += new Vector2(0f, -28f * Time.unscaledDeltaTime);
            if (tmp != null)
            {
                Color c = baseCol;
                c.a = 1f - (elapsed / 0.78f);
                tmp.color = c;
            }
        }
    }
}
