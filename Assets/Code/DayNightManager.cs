using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Photon.Pun;

/// <summary>
/// Atmospheric 4-Phase Day/Night Cycle & Maritime HUD Clock:
/// - Unified night boundary (19:00–06:00) matching DayOnly worker schedules & bird ambience
/// - 4-phase color curve: Dawn (peach-gold) -> Day (clear) -> Golden Sunset (amber-rose) -> Moonlit Night (indigo)
/// - Exposes NightFactor (0..1) + global _DayLightTint shader uniform for night lantern glows & sunset clouds
/// - Pauses smoothly while Voyage.Loading is active so matches start cleanly at 08:00 Tag 1
/// - Crisp Sun / Sunset / Moon icon + daylight progress bar inside ClockPanel
/// </summary>
public class DayNightManager : MonoBehaviour
{
    public static DayNightManager Instance;

    [Header("Day-Night Cycle Settings")]
    public float cycleDuration = 90f;
    public float currentHour = 8f;
    public int currentDay = 1;

    [Header("Atmospheric Colors")]
    public Color dawnColor   = new Color(0.98f, 0.64f, 0.40f, 0.12f);
    public Color duskColor   = new Color(0.96f, 0.52f, 0.28f, 0.16f);
    public Color nightColor  = new Color(0.06f, 0.14f, 0.30f, 0.22f);

    /// <summary>0 = full daylight, 1 = deep night. Used by settlement night lantern glows.</summary>
    public float NightFactor { get; private set; }

    private Image nightOverlay;
    private TextMeshProUGUI txtClockDay;
    private TextMeshProUGUI txtClockTime;
    private Image phaseIcon;
    private Image dayProgressFill;
    private GameObject clockPanel;

    private double syncedStartPhotonTime = -1.0;
    private float localElapsedSeconds = 0f;
    private float gameSpeedMultiplier = 1f;
    private int lastDisplayedDay = -1;
    private int lastDisplayedMinute = -1;
    private int lastPhaseBucket = -1;
    private bool uiBuilt;

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }
    }

    private void OnDestroy()
    {
        Shader.SetGlobalColor("_DayLightTint", Color.white);
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        ApplyLobbySettings();
        TryBuildUI();
    }

    private void ApplyLobbySettings()
    {
        if (PhotonNetwork.InRoom && PhotonNetwork.CurrentRoom != null)
        {
            var props = PhotonNetwork.CurrentRoom.CustomProperties;
            if (props.TryGetValue(LobbySettingsKeys.DayLength, out object durationObj))
                cycleDuration = Mathf.Max(15f, System.Convert.ToSingle(durationObj));
            if (props.TryGetValue(LobbySettingsKeys.GameSpeed, out object speedObj))
                gameSpeedMultiplier = Mathf.Clamp(System.Convert.ToSingle(speedObj), 0.25f, 4f);
            if (props.TryGetValue(LobbySettingsKeys.GameStartTime, out object startTimeObj))
                syncedStartPhotonTime = System.Convert.ToDouble(startTimeObj);
        }
        cycleDuration = Mathf.Max(15f, cycleDuration);
    }

    internal void RestoreLocalClock(int day, float hour)
    {
        currentDay = Mathf.Max(1, day); currentHour = Mathf.Clamp(hour, 0f, 23.999f);
        localElapsedSeconds = Mathf.Max(0, ((currentDay - 1) * 24f + currentHour - 8f) * cycleDuration / 24f);
    }
    private void Update()
    {
        if (!uiBuilt) TryBuildUI();
        if (Voyage.Loading) return;

        if (PhotonNetwork.InRoom && syncedStartPhotonTime > 0.0 && !PhotonNetwork.OfflineMode)
        {
            double elapsed = PhotonNetwork.Time - syncedStartPhotonTime;
            if (elapsed < 0.0) elapsed = 0.0;
            double totalHours = 8.0 + (elapsed * gameSpeedMultiplier / cycleDuration) * 24.0;
            currentDay = 1 + (int)(totalHours / 24.0);
            currentHour = (float)(totalHours % 24.0);
        }
        else
        {
            localElapsedSeconds += Time.deltaTime;
            float totalHours = 8f + (localElapsedSeconds / Mathf.Max(15f, cycleDuration)) * 24f;
            currentDay = 1 + Mathf.FloorToInt(totalHours / 24f);
            currentHour = totalHours % 24f;
        }

        Color overlay = EvaluateAtmosphericOverlay(out float nightFactor, out Color cloudTint);
        NightFactor = nightFactor;

        if (nightOverlay != null) nightOverlay.color = overlay;
        Shader.SetGlobalColor("_DayLightTint", cloudTint);

        if (dayProgressFill != null) dayProgressFill.fillAmount = Mathf.Clamp01(currentHour / 24f);
        UpdateClockTextIfChanged();
    }

    // Unified with BuildingInstance DayOnly stop (19:00) & start (06:00)!
    public bool IsNight() => currentHour >= 19f || currentHour < 6f;

    private Color EvaluateAtmosphericOverlay(out float nightFactor, out Color cloudTint)
    {
        // 06:00–07:30: Night -> Warm Dawn -> Clear Day
        if (currentHour >= 6f && currentHour < 7.5f)
        {
            float t = (currentHour - 6f) / 1.5f;
            Color c = t < 0.45f
                ? Color.Lerp(nightColor, dawnColor, t / 0.45f)
                : Color.Lerp(dawnColor, new Color(dawnColor.r, dawnColor.g, dawnColor.b, 0f), (t - 0.45f) / 0.55f);
            nightFactor = Mathf.Lerp(1f, 0f, t);
            cloudTint = Color.Lerp(new Color(0.68f, 0.74f, 0.92f, 1f), new Color(1.06f, 0.95f, 0.88f, 1f), Mathf.Sin(t * Mathf.PI));
            if (t > 0.5f) cloudTint = Color.Lerp(cloudTint, Color.white, (t - 0.5f) * 2f);
            return c;
        }
        // 07:30–16:45: Crisp sunlit day
        if (currentHour >= 7.5f && currentHour < 16.75f)
        {
            nightFactor = 0f;
            cloudTint = Color.white;
            return new Color(0f, 0f, 0f, 0f);
        }
        // 16:45–19:15: Day -> Golden Sunset -> Moonlit Night
        if (currentHour >= 16.75f && currentHour < 19.25f)
        {
            float t = (currentHour - 16.75f) / 2.5f;
            Color c = t < 0.48f
                ? Color.Lerp(new Color(duskColor.r, duskColor.g, duskColor.b, 0f), duskColor, t / 0.48f)
                : Color.Lerp(duskColor, nightColor, (t - 0.48f) / 0.52f);
            nightFactor = Mathf.SmoothStep(0f, 1f, t);
            Color sunsetCloud = new Color(1.06f, 0.88f, 0.74f, 1f);
            Color nightCloud = new Color(0.76f, 0.84f, 0.96f, 1f);
            cloudTint = t < 0.5f ? Color.Lerp(Color.white, sunsetCloud, t * 2f) : Color.Lerp(sunsetCloud, nightCloud, (t - 0.5f) * 2f);
            return c;
        }
        // 19:15–06:00: Moonlit Night (calm luminous silver-blue, never gloomy!)
        nightFactor = 1f;
        cloudTint = new Color(0.76f, 0.84f, 0.96f, 1f);
        return nightColor;
    }

    private void TryBuildUI()
    {
        Transform overlayParent = Player_UI.Instance != null ? Player_UI.Instance.LayerWorldOverlay : null;
        Transform hudParent = Player_UI.Instance != null ? Player_UI.Instance.LayerHUD : null;

        if (overlayParent == null || hudParent == null)
        {
            Canvas canvas = FindAnyObjectByType<Canvas>();
            if (canvas == null) return;
            overlayParent = canvas.transform;
            hudParent = canvas.transform;
        }

        CreateNightOverlay(overlayParent);
        CreateClockUI(hudParent);
        uiBuilt = true;
        UpdateClockTextIfChanged(force: true);
    }

    private void CreateNightOverlay(Transform parent)
    {
        if (nightOverlay != null) return;
        RectTransform rect = UITheme.CreateRect("NightOverlay", parent);
        rect.SetAsFirstSibling();
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;

        nightOverlay = rect.gameObject.AddComponent<Image>();
        nightOverlay.color = new Color(0f, 0f, 0f, 0f);
        nightOverlay.raycastTarget = false;
    }

    private void CreateClockUI(Transform parent)
    {
        if (clockPanel != null) return;
        RectTransform panelRT = UITheme.CreateRect("ClockPanel", parent);
        clockPanel = panelRT.gameObject;
        panelRT.anchorMin = new Vector2(1f, 1f);
        panelRT.anchorMax = new Vector2(1f, 1f);
        panelRT.pivot = new Vector2(1f, 1f);
        panelRT.sizeDelta = new Vector2(198f, 64f);
        panelRT.anchoredPosition = new Vector2(-16f, -74f);

        Image bg = UITheme.ApplyPanelStyle(clockPanel, UITheme.PanelBg, UITheme.BorderGoldSoft, true);
        bg.raycastTarget = false;

        // Crisp Sun / Sunset / Moon emblem
        RectTransform iconRT = UITheme.CreateRect("PhaseIcon", panelRT);
        iconRT.anchorMin = new Vector2(0f, 0.5f);
        iconRT.anchorMax = new Vector2(0f, 0.5f);
        iconRT.pivot = new Vector2(0f, 0.5f);
        iconRT.anchoredPosition = new Vector2(10f, 2f);
        iconRT.sizeDelta = new Vector2(34f, 34f);
        phaseIcon = iconRT.gameObject.AddComponent<Image>();
        phaseIcon.preserveAspect = true;
        phaseIcon.sprite = UITheme.GetUiIcon("icon_sun") ?? UITheme.CircleSprite;
        phaseIcon.raycastTarget = false;

        txtClockDay = UITheme.CreateText(panelRT, "DayText", "TAG 1", 11.5f, UITheme.TextGold, TextAlignmentOptions.Left, FontStyles.Bold, false);
        txtClockDay.rectTransform.anchorMin = new Vector2(0f, 0.56f);
        txtClockDay.rectTransform.anchorMax = new Vector2(1f, 0.94f);
        txtClockDay.rectTransform.offsetMin = new Vector2(52f, 0f);
        txtClockDay.rectTransform.offsetMax = new Vector2(-10f, 0f);

        txtClockTime = UITheme.CreateText(panelRT, "TimeText", "08:00  Morgen", 14.5f, UITheme.TextPrimary, TextAlignmentOptions.Left, FontStyles.Bold, false);
        txtClockTime.rectTransform.anchorMin = new Vector2(0f, 0.16f);
        txtClockTime.rectTransform.anchorMax = new Vector2(1f, 0.58f);
        txtClockTime.rectTransform.offsetMin = new Vector2(52f, 0f);
        txtClockTime.rectTransform.offsetMax = new Vector2(-10f, 0f);

        // Sleek 24h cycle bar along bottom edge of ClockPanel
        RectTransform barBg = UITheme.CreateRect("CycleBarBg", panelRT);
        barBg.anchorMin = new Vector2(0f, 0f);
        barBg.anchorMax = new Vector2(1f, 0f);
        barBg.pivot = new Vector2(0.5f, 0f);
        barBg.offsetMin = new Vector2(8f, 4f);
        barBg.offsetMax = new Vector2(-8f, 8f);
        Image barBgImg = barBg.gameObject.AddComponent<Image>();
        barBgImg.color = new Color(0.03f, 0.05f, 0.08f, 0.85f);
        barBgImg.raycastTarget = false;

        RectTransform barFill = UITheme.CreateRect("CycleBarFill", barBg);
        barFill.anchorMin = Vector2.zero;
        barFill.anchorMax = Vector2.one;
        barFill.offsetMin = Vector2.zero;
        barFill.offsetMax = Vector2.zero;
        dayProgressFill = barFill.gameObject.AddComponent<Image>();
        dayProgressFill.sprite = UITheme.GlossyBarSprite;
        dayProgressFill.type = Image.Type.Filled;
        dayProgressFill.fillMethod = Image.FillMethod.Horizontal;
        dayProgressFill.color = UITheme.AccentGold;
        dayProgressFill.raycastTarget = false;
    }

    private void UpdateClockTextIfChanged(bool force = false)
    {
        if (txtClockDay == null || txtClockTime == null) return;

        int hour = Mathf.FloorToInt(currentHour);
        int minute = Mathf.FloorToInt((currentHour - hour) * 60f);
        int totalMin = hour * 60 + minute;

        if (!force && currentDay == lastDisplayedDay && totalMin == lastDisplayedMinute) return;
        lastDisplayedDay = currentDay;
        lastDisplayedMinute = totalMin;

        txtClockDay.text = $"TAG {currentDay}";

        string period;
        int bucket;
        Color barCol;
        if (currentHour >= 6f && currentHour < 10f)
        {
            period = "Morgen";
            bucket = 0;
            barCol = new Color(1.0f, 0.80f, 0.42f);
        }
        else if (currentHour >= 10f && currentHour < 16.75f)
        {
            period = "Tag";
            bucket = 1;
            barCol = UITheme.AccentGold;
        }
        else if (currentHour >= 16.75f && currentHour < 19f)
        {
            period = "Abend";
            bucket = 2;
            barCol = new Color(0.96f, 0.52f, 0.28f);
        }
        else
        {
            period = "Nacht";
            bucket = 3;
            barCol = new Color(0.54f, 0.72f, 1.0f);
        }

        txtClockTime.text = $"{hour:00}:{minute:00}  <size=11><color=#A5B4C8>{period}</color></size>";
        if (dayProgressFill != null) dayProgressFill.color = barCol;

        if (phaseIcon != null && (force || bucket != lastPhaseBucket))
        {
            lastPhaseBucket = bucket;
            Sprite spr = bucket == 3
                ? UITheme.GetUiIcon("icon_moon")
                : (bucket == 2 ? UITheme.GetUiIcon("icon_sunset") : UITheme.GetUiIcon("icon_sun"));
            if (spr != null)
            {
                phaseIcon.sprite = spr;
                phaseIcon.color = Color.white;
            }
            else
            {
                phaseIcon.sprite = UITheme.CircleSprite;
                phaseIcon.color = barCol;
            }
        }
    }
}
