using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Flagship Isles-of-Wealth Maritime-Gold UI Design System:
/// - Cohesive Deep Maritime Obsidian + Warm Mahogany Slate + Burnished Antique Gold palette
/// - True sculpted 9-slice panel & button textures with real non-clamped specular rims & baked inner border
/// - Unified Resource/Mood/Unit/UI sprite icon registry & German localized display names
/// - Zero-allocation converging UIButtonPolish (click SFX on onClick, never on scroll drags)
/// - Inner-window spring UIPanelAnimator (fullscreen backdrops never shrink!)
/// - Canvas-space staggered UIResourcePop & centralized Escape-key priority guard
/// </summary>
public static class UITheme
{
    // ── Crafted Maritime-Obsidian & Burnished-Gold Palette ──
    public static readonly Color BackdropDim     = new Color(0.02f, 0.04f, 0.07f, 0.78f);
    public static readonly Color PanelBg         = new Color(0.045f, 0.135f, 0.166f, 0.98f);
    public static readonly Color PanelBgDeep     = new Color(0.026f, 0.075f, 0.106f, 0.98f);
    public static readonly Color CardBg          = new Color(0.074f, 0.190f, 0.222f, 0.97f);
    public static readonly Color CardBgHover     = new Color(0.11f, 0.29f, 0.32f, 0.99f);
    public static readonly Color InputBg         = new Color(0.05f, 0.08f, 0.12f, 0.99f);

    public static readonly Color BorderGold      = new Color(0.90f, 0.74f, 0.38f, 0.96f);
    public static readonly Color BorderGoldSoft  = new Color(0.84f, 0.68f, 0.34f, 0.54f);
    public static readonly Color BorderSubtle    = new Color(0.34f, 0.60f, 0.61f, 0.38f);

    public static readonly Color AccentGold      = new Color(0.98f, 0.83f, 0.42f, 1.00f);
    public static readonly Color AccentGreen     = new Color(0.18f, 0.56f, 0.36f, 1.00f);
    public static readonly Color AccentGreenHi   = new Color(0.32f, 0.86f, 0.52f, 1.00f);
    public static readonly Color AccentBlue      = new Color(0.16f, 0.46f, 0.74f, 1.00f);
    public static readonly Color AccentBlueHi    = new Color(0.34f, 0.72f, 0.98f, 1.00f);
    public static readonly Color AccentRed       = new Color(0.68f, 0.20f, 0.22f, 1.00f);
    public static readonly Color AccentRedHi     = new Color(0.94f, 0.34f, 0.36f, 1.00f);
    public static readonly Color AccentAmber     = new Color(0.84f, 0.56f, 0.16f, 1.00f);

    public static readonly Color ButtonNeutral   = new Color(0.084f, 0.228f, 0.255f, 0.99f);
    public static readonly Color ButtonPrimary   = new Color(0.17f, 0.48f, 0.32f, 0.98f);
    public static readonly Color ButtonGold      = new Color(0.53f, 0.337f, 0.105f, 1f);
    public static readonly Color ButtonDanger    = new Color(0.58f, 0.17f, 0.19f, 0.98f);
    public static readonly Color ButtonDisabled  = new Color(0.09f, 0.12f, 0.17f, 0.72f);

    public static readonly Color TextPrimary     = new Color(0.98f, 0.96f, 0.91f, 1.00f);
    public static readonly Color TextSecondary   = new Color(0.78f, 0.81f, 0.86f, 1.00f);
    public static readonly Color TextMuted       = new Color(0.54f, 0.59f, 0.67f, 1.00f);
    public static readonly Color TextGold        = new Color(0.99f, 0.86f, 0.50f, 1.00f);
    public static readonly Color TextPositive    = new Color(0.42f, 0.95f, 0.58f, 1.00f);
    public static readonly Color TextNegative    = new Color(0.99f, 0.46f, 0.46f, 1.00f);
    public static readonly Color TextWarning     = new Color(1.00f, 0.82f, 0.32f, 1.00f);

    // ── Centralized Same-Frame Escape Guard (Eliminates Double-Close Races!) ──
    private static int escapeConsumedFrame = -1;
    public static void ConsumeEscapeThisFrame() => escapeConsumedFrame = Time.frameCount;
    public static bool WasEscapeConsumedThisFrame => escapeConsumedFrame == Time.frameCount;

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
                glossyBarSprite = CreateGlossyBarSprite(32, 20);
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

    // ── Procedural Texture Generators (True Non-Clamped Specular & Gloss Curves!) ──

    private static Sprite CreateBeveledRoundedSprite(int size, int radius, int borderPx, bool addSpecularRim)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.name = $"UITheme_Bevel_{size}";
        tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;

        Color[] pixels = new Color[size * size];
        float r = radius;

        for (int y = 0; y < size; y++)
        {
            float ny = (float)y / (size - 1);
            // Keep base luminance strictly in [0.76 .. 0.90] so the top specular rim shines brightly at 1.00!
            float vGrad = Mathf.Lerp(0.76f, 0.90f, Mathf.Pow(ny, 0.78f));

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

                if (addSpecularRim && alpha > 0.55f)
                {
                    float edgeDist = r - dist;
                    if (y >= size - 4 && edgeDist >= 0.7f && edgeDist <= 2.8f)
                    {
                        float rim = 1f - Mathf.Abs(edgeDist - 1.6f) / 1.4f;
                        c = Mathf.Lerp(c, 1.0f, Mathf.Clamp01(rim) * 0.92f);
                    }
                    else if (y <= 3 && edgeDist >= 0.7f && edgeDist <= 2.4f)
                    {
                        c *= 0.80f;
                    }
                    else if (edgeDist <= 1.6f)
                    {
                        c *= 0.90f;
                    }
                }

                float clamped = Mathf.Clamp01(c);
                pixels[y * size + x] = new Color(clamped, clamped, clamped, alpha);
            }
        }

        tex.SetPixels(pixels);
        tex.Apply();

        float pad = radius + borderPx + 2;
        Vector4 border = new Vector4(pad, pad, pad, pad);
        Sprite s = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
        s.name = tex.name + "_Sprite";
        return s;
    }

    private static Sprite CreateGlossyBarSprite(int w, int h)
    {
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        tex.name = "UITheme_GlossyBar";
        tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;

        Color[] px = new Color[w * h];
        for (int y = 0; y < h; y++)
        {
            float ny = (float)y / (h - 1);
            // Crisp liquid-gloss highlight band in upper half without clamping flat!
            float lum = ny > 0.54f
                ? Mathf.Lerp(0.92f, 1.00f, Mathf.Sin(((ny - 0.54f) / 0.46f) * Mathf.PI * 0.85f))
                : Mathf.Lerp(0.72f, 0.88f, ny / 0.54f);
            float c = Mathf.Clamp01(lum);
            for (int x = 0; x < w; x++) px[y * w + x] = new Color(c, c, c, 1f);
        }
        tex.SetPixels(px);
        tex.Apply();
        Sprite s = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
        s.name = "UITheme_GlossyBar_Sprite";
        return s;
    }

    private static Sprite CreateTaperedRuleSprite(int w, int h)
    {
        Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        tex.name = "UITheme_TaperedRule";
        tex.hideFlags = HideFlags.DontUnloadUnusedAsset;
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
        Sprite s = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 100f);
        s.name = "UITheme_TaperedRule_Sprite";
        return s;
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
            outline.effectDistance = new Vector2(1.35f, -1.35f);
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
/// Tactile button polish with zero-overhead convergence:
/// - Stops mutating Image/Outline colors once settled (eliminates per-frame Canvas mesh rebuilds!)
/// - Fires click SFX on Button.onClick instead of PointerDown (scrolling never triggers phantom clicks!)
/// </summary>
public class UIButtonPolish : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
{
    public bool playClickSound = true;
    public float hoverScale = 1.035f;
    public float pressScale = 0.96f;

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
            targetCol = AdjustBrightness(baseColor, 0.85f);
            targetBorder = UITheme.AccentGold;
            targetScaleMult = pressScale;
        }
        else if (isHovered)
        {
            targetCol = AdjustBrightness(baseColor, 1.24f);
            targetBorder = UITheme.AccentGold;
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

    private Color GetDisabledColor() =>
        new Color(baseColor.r * 0.44f, baseColor.g * 0.44f, baseColor.b * 0.44f, baseColor.a * 0.65f);

    private static Color AdjustBrightness(Color c, float factor) =>
        new Color(
            Mathf.Clamp01(c.r * factor + (factor > 1f ? 0.035f : 0f)),
            Mathf.Clamp01(c.g * factor + (factor > 1f ? 0.032f : 0f)),
            Mathf.Clamp01(c.b * factor + (factor > 1f ? 0.025f : 0f)),
            c.a);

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
        GetScaleTarget().localScale = Vector3.one * 0.93f;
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
            // Subtle spring overshoot (0.93 -> 1.012 -> 1.0)
            float spring = animProgress < 0.72f
                ? Mathf.Lerp(0.93f, 1.012f, animProgress / 0.72f)
                : Mathf.Lerp(1.012f, 1.0f, (animProgress - 0.72f) / 0.28f);

            canvasGroup.alpha = easeOut;
            target.localScale = Vector3.one * spring;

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
