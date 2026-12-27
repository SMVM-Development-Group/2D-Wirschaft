using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;
using TMPro;

/// <summary>
/// Dwell-click Accessibility "Schulmodus":
/// - Cleanly releases virtual LMB on OnDestroy/OnDisable (never leaves LMB stuck!)
/// - Requires slight pointer movement before re-triggering (no accidental infinite toggle loops!)
/// - Clamps dwell cursor bar inside screen bounds on all resolutions/DPI
/// </summary>
public class SchoolModeUI : MonoBehaviour
{
    public static SchoolModeUI Instance { get; private set; }

    private const string PrefKey = "SchoolMode.Enabled";

    [Header("Timing")]
    [SerializeField] private float idleDelay = 1.0f;
    [SerializeField] private float fillDuration = 2.4f;
    [SerializeField] private bool repeatWhileIdle = false;

    [Header("Cursor Bar")]
    [SerializeField] private float barWidth = 88f;
    [SerializeField] private float barHeight = 11f;
    [SerializeField] private float barOffsetY = 26f;

    public bool IsEnabled { get; private set; }

    private RectTransform cursorBarRoot;
    private Image cursorBarFill;
    private GameObject activePillGO;

    private Vector2 lastMousePos;
    private float idleTimer;
    private bool hasClickedAtCurrentPos;
    private bool pendingRelease;

    public static SchoolModeUI Install(Transform layerParent)
    {
        if (Instance != null) return Instance;
        GameObject go = new GameObject("SchoolModeUI");
        go.transform.SetParent(layerParent, false);
        SchoolModeUI ui = go.AddComponent<SchoolModeUI>();
        ui.BuildUI(layerParent);
        return ui;
    }

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }
        IsEnabled = PlayerPrefs.GetInt(PrefKey, 0) == 1;
    }

    private void OnDisable()
    {
        ReleaseVirtualMouseIfNeeded();
    }

    private void OnDestroy()
    {
        ReleaseVirtualMouseIfNeeded();
        if (Instance == this) Instance = null;
    }

    private void ReleaseVirtualMouseIfNeeded()
    {
        if (!pendingRelease) return;
        pendingRelease = false;
        InjectLeftMouseButton(false);
    }

    public void SetEnabled(bool enabled)
    {
        IsEnabled = enabled;
        PlayerPrefs.SetInt(PrefKey, IsEnabled ? 1 : 0);
        PlayerPrefs.Save();

        idleTimer = 0f;
        hasClickedAtCurrentPos = false;
        ReleaseVirtualMouseIfNeeded();
        if (cursorBarRoot != null) cursorBarRoot.gameObject.SetActive(false);
        if (activePillGO != null) activePillGO.SetActive(IsEnabled);
    }

    public void Toggle() => SetEnabled(!IsEnabled);

    private void BuildUI(Transform hudParent)
    {
        Transform tooltipLayer = Player_UI.Instance != null ? Player_UI.Instance.LayerTooltips : hudParent;

        Button pillBtn = UITheme.CreateButton(hudParent, "SchoolModeActivePill", "SCHULMODUS: AN", UITheme.ButtonGold, UITheme.BorderGold, 11f, () => SetEnabled(false));
        activePillGO = pillBtn.gameObject;
        RectTransform pRT = pillBtn.GetComponent<RectTransform>();
        pRT.anchorMin = new Vector2(1f, 1f);
        pRT.anchorMax = new Vector2(1f, 1f);
        pRT.pivot = new Vector2(1f, 1f);
        pRT.anchoredPosition = new Vector2(-212f, -74f);
        pRT.sizeDelta = new Vector2(142f, 34f);
        activePillGO.SetActive(IsEnabled);

        cursorBarRoot = UITheme.CreateRect("SchoolModeCursorBar", tooltipLayer);
        cursorBarRoot.anchorMin = Vector2.zero;
        cursorBarRoot.anchorMax = Vector2.zero;
        cursorBarRoot.pivot = new Vector2(0.5f, 0f);
        cursorBarRoot.sizeDelta = new Vector2(barWidth, barHeight);

        Image bg = UITheme.ApplyPanelStyle(cursorBarRoot.gameObject, UITheme.PanelBgDeep, UITheme.BorderGold, true);
        bg.raycastTarget = false;

        RectTransform fillRT = UITheme.CreateRect("Fill", cursorBarRoot);
        fillRT.anchorMin = Vector2.zero;
        fillRT.anchorMax = Vector2.one;
        fillRT.offsetMin = new Vector2(2f, 2f);
        fillRT.offsetMax = new Vector2(-2f, -2f);
        cursorBarFill = fillRT.gameObject.AddComponent<Image>();
        cursorBarFill.sprite = UITheme.GlossyBarSprite;
        cursorBarFill.type = Image.Type.Filled;
        cursorBarFill.fillMethod = Image.FillMethod.Horizontal;
        cursorBarFill.color = UITheme.AccentGold;
        cursorBarFill.raycastTarget = false;

        cursorBarRoot.gameObject.SetActive(false);
    }

    private void Update()
    {
        if (Voyage.Loading) return;
        ReleaseVirtualMouseIfNeeded();

        if (!IsEnabled || Mouse.current == null || UITheme.IsTypingInInputField())
        {
            if (cursorBarRoot != null && cursorBarRoot.gameObject.activeSelf)
                cursorBarRoot.gameObject.SetActive(false);
            return;
        }

        Vector2 curPos = Mouse.current.position.ReadValue();
        bool moved = Vector2.Distance(curPos, lastMousePos) > 5f;
        bool manualClick = Mouse.current.leftButton.isPressed || Mouse.current.rightButton.isPressed;

        if (moved || manualClick)
        {
            lastMousePos = curPos;
            idleTimer = 0f;
            hasClickedAtCurrentPos = false;
            if (cursorBarRoot != null) cursorBarRoot.gameObject.SetActive(false);
            return;
        }

        if (hasClickedAtCurrentPos && !repeatWhileIdle) return;

        idleTimer += Time.unscaledDeltaTime;
        if (idleTimer < idleDelay)
        {
            if (cursorBarRoot != null) cursorBarRoot.gameObject.SetActive(false);
            return;
        }

        float progress = Mathf.Clamp01((idleTimer - idleDelay) / Mathf.Max(0.25f, fillDuration));
        if (cursorBarRoot != null)
        {
            cursorBarRoot.gameObject.SetActive(true);
            float x = Mathf.Clamp(curPos.x, 56f, Mathf.Max(56f, Screen.width - 56f));
            float y = curPos.y + barOffsetY + 20f > Screen.height ? curPos.y - barOffsetY - 12f : curPos.y + barOffsetY;
            cursorBarRoot.position = new Vector3(x, Mathf.Clamp(y, 12f, Mathf.Max(12f, Screen.height - 20f)), 0f);
            if (cursorBarFill != null) cursorBarFill.fillAmount = progress;
        }

        if (progress >= 1f)
        {
            idleTimer = idleDelay * 0.5f;
            hasClickedAtCurrentPos = true;
            if (cursorBarRoot != null) cursorBarRoot.gameObject.SetActive(false);
            InjectLeftMouseButton(true);
            pendingRelease = true;
            AudioManager.Instance?.PlaySelectSound();
        }
    }

    private static void InjectLeftMouseButton(bool pressed)
    {
        Mouse mouse = Mouse.current;
        if (mouse == null) return;

        ushort buttons = 0;
        if (pressed) buttons |= (ushort)(1 << (int)MouseButton.Left);
        if (mouse.rightButton.isPressed) buttons |= (ushort)(1 << (int)MouseButton.Right);
        if (mouse.middleButton.isPressed) buttons |= (ushort)(1 << (int)MouseButton.Middle);

        MouseState state = new MouseState
        {
            position = mouse.position.ReadValue(),
            buttons = buttons
        };
        InputSystem.QueueStateEvent(mouse, state);
    }
}
