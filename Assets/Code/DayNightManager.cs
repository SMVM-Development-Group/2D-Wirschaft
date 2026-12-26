using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Photon.Pun;

/// <summary>
/// Network-synchronized Day/Night cycle & HUD Clock.
/// Fixes:
/// - Synchronizes day & hour deterministically from PhotonNetwork.Time + GameStartTime
/// - Guards against cycleDuration <= 0 and missing singleton return
/// - Updates clock text only when the displayed minute changes (zero per-frame allocs)
/// - Uses Player_UI canvas layers when available (eliminates Start() canvas race condition)
/// - Non-blocking raycastTarget = false on both overlay and clock card
/// </summary>
public class DayNightManager : MonoBehaviour
{
    public static DayNightManager Instance;

    [Header("Day-Night Cycle Settings")]
    public float cycleDuration = 90f;
    public float currentHour = 8f;
    public int currentDay = 1;

    [Header("Night Overlay Color")]
    public Color nightColor = new Color(0.03f, 0.05f, 0.16f, 0.44f);

    private Image nightOverlay;
    private TextMeshProUGUI txtClockDay;
    private TextMeshProUGUI txtClockTime;
    private Image phaseDot;
    private GameObject clockPanel;

    private double syncedStartPhotonTime = -1.0;
    private float localElapsedSeconds = 0f;
    private float gameSpeedMultiplier = 1f;
    private int lastDisplayedDay = -1;
    private int lastDisplayedMinute = -1;
    private bool uiBuilt;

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
            {
                cycleDuration = Mathf.Max(15f, System.Convert.ToSingle(durationObj));
            }
            if (props.TryGetValue(LobbySettingsKeys.GameSpeed, out object speedObj))
            {
                gameSpeedMultiplier = Mathf.Clamp(System.Convert.ToSingle(speedObj), 0.25f, 4f);
            }
            if (props.TryGetValue(LobbySettingsKeys.GameStartTime, out object startTimeObj))
            {
                syncedStartPhotonTime = System.Convert.ToDouble(startTimeObj);
            }
        }
        cycleDuration = Mathf.Max(15f, cycleDuration);
    }

    private void Update()
    {
        if (!uiBuilt) TryBuildUI();

        if (PhotonNetwork.InRoom && syncedStartPhotonTime > 0.0)
        {
            double elapsed = PhotonNetwork.Time - syncedStartPhotonTime;
            if (elapsed < 0.0) elapsed = 0.0;
            // Start match at 08:00 AM on Day 1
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

        if (nightOverlay != null)
        {
            Color col = nightColor;
            col.a = GetNightAlpha();
            nightOverlay.color = col;
        }

        UpdateClockTextIfChanged();
    }

    public bool IsNight() => currentHour >= 20f || currentHour < 6f;

    private float GetNightAlpha()
    {
        if (currentHour >= 6f && currentHour < 8f)
            return Mathf.Lerp(nightColor.a, 0f, (currentHour - 6f) / 2f);
        if (currentHour >= 8f && currentHour < 17f)
            return 0f;
        if (currentHour >= 17f && currentHour < 19.5f)
            return Mathf.Lerp(0f, nightColor.a, (currentHour - 17f) / 2.5f);
        return nightColor.a;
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
        panelRT.sizeDelta = new Vector2(186f, 64f);
        panelRT.anchoredPosition = new Vector2(-16f, -74f);

        Image bg = UITheme.ApplyPanelStyle(clockPanel, UITheme.PanelBg, UITheme.BorderGoldSoft, true);
        bg.raycastTarget = false;

        // Sun/Moon indicator dot
        RectTransform dotRT = UITheme.CreateRect("PhaseDot", panelRT);
        dotRT.anchorMin = new Vector2(0f, 0.5f);
        dotRT.anchorMax = new Vector2(0f, 0.5f);
        dotRT.pivot = new Vector2(0f, 0.5f);
        dotRT.anchoredPosition = new Vector2(14f, 0f);
        dotRT.sizeDelta = new Vector2(16f, 16f);
        phaseDot = dotRT.gameObject.AddComponent<Image>();
        phaseDot.sprite = UITheme.CircleSprite;
        phaseDot.color = UITheme.AccentGold;
        phaseDot.raycastTarget = false;

        txtClockDay = UITheme.CreateText(panelRT, "DayText", "TAG 1", 12f, UITheme.TextGold, TextAlignmentOptions.Left, FontStyles.Bold, false);
        txtClockDay.rectTransform.anchorMin = new Vector2(0f, 0.55f);
        txtClockDay.rectTransform.anchorMax = new Vector2(1f, 0.94f);
        txtClockDay.rectTransform.offsetMin = new Vector2(40f, 0f);
        txtClockDay.rectTransform.offsetMax = new Vector2(-12f, 0f);

        txtClockTime = UITheme.CreateText(panelRT, "TimeText", "08:00 (Morgen)", 15f, UITheme.TextPrimary, TextAlignmentOptions.Left, FontStyles.Bold, false);
        txtClockTime.rectTransform.anchorMin = new Vector2(0f, 0.08f);
        txtClockTime.rectTransform.anchorMax = new Vector2(1f, 0.56f);
        txtClockTime.rectTransform.offsetMin = new Vector2(40f, 0f);
        txtClockTime.rectTransform.offsetMax = new Vector2(-12f, 0f);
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
        Color dotColor;
        if (currentHour >= 6f && currentHour < 10f)
        {
            period = "Morgen";
            dotColor = new Color(1.0f, 0.80f, 0.42f);
        }
        else if (currentHour >= 10f && currentHour < 17f)
        {
            period = "Tag";
            dotColor = new Color(1.0f, 0.90f, 0.35f);
        }
        else if (currentHour >= 17f && currentHour < 20f)
        {
            period = "Abend";
            dotColor = new Color(0.95f, 0.52f, 0.28f);
        }
        else
        {
            period = "Nacht";
            dotColor = new Color(0.55f, 0.72f, 1.0f);
        }

        txtClockTime.text = $"{hour:00}:{minute:00}  <size=11><color=#94A3B8>{period}</color></size>";
        if (phaseDot != null) phaseDot.color = dotColor;
    }
}
