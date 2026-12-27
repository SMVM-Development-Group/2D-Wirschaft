using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public enum NotificationType { Info, Success, Warning, Combat, Chat }

/// <summary>
/// Non-blocking, animated toast notification manager docked Top-Center (zero overlap with IslandGuide/Clock!).
/// Fixes & Upgrades:
/// - Auto-sizing cards (VerticalLayoutGroup + ContentSizeFitter -> ZERO multi-line text clipping!)
/// - Crisp severity icon badges + bottom countdown progress bar + slide-in animation
/// - Optional click-to-focus world position on combat/event alerts (NotifyAt)
/// - Periodic cooldown dictionary cleanup
/// </summary>
public class NotificationManager : MonoBehaviour
{
    private sealed class NotificationEntry
    {
        public string key;
        public string message;
        public NotificationType type;
        public Vector2? focusWorldPos;
    }

    public static NotificationManager Instance { get; private set; }

    private readonly Queue<NotificationEntry> queue = new Queue<NotificationEntry>();
    private readonly Dictionary<string, float> cooldowns = new Dictionary<string, float>();
    private readonly List<GameObject> activeCards = new List<GameObject>();
    private const int MaxVisibleToasts = 4;

    private RectTransform panel;
    private bool isShowing;
    private float nextPruneTime;

    private void Awake()
    {
        if (Instance == null) Instance = this;
        else { Destroy(gameObject); return; }
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        EnsureUi();
    }

    public void Notify(string key, string message, float cooldownSeconds = 8f, NotificationType type = NotificationType.Info)
    {
        NotifyInternal(key, message, cooldownSeconds, type, null);
    }

    public void NotifyAt(string key, string message, Vector2 worldPos, float cooldownSeconds = 8f, NotificationType type = NotificationType.Combat)
    {
        NotifyInternal(key, message, cooldownSeconds, type, worldPos);
    }

    private void NotifyInternal(string key, string message, float cooldownSeconds, NotificationType type, Vector2? focusPos)
    {
        if (string.IsNullOrEmpty(message)) return;

        float now = Time.unscaledTime;
        if (now >= nextPruneTime && cooldowns.Count > 32)
        {
            nextPruneTime = now + 20f;
            List<string> expired = new List<string>();
            foreach (var kv in cooldowns) if (kv.Value <= now) expired.Add(kv.Key);
            for (int i = 0; i < expired.Count; i++) cooldowns.Remove(expired[i]);
        }

        if (!string.IsNullOrEmpty(key) &&
            cooldowns.TryGetValue(key, out float nextAllowed) &&
            now < nextAllowed)
        {
            return;
        }

        if (!string.IsNullOrEmpty(key))
        {
            cooldowns[key] = now + cooldownSeconds;
        }

        queue.Enqueue(new NotificationEntry { key = key, message = message, type = type, focusWorldPos = focusPos });
        if (!isShowing)
        {
            StartCoroutine(ShowQueueRoutine());
        }
    }

    private void EnsureUi()
    {
        if (panel != null) return;

        Transform parent = Player_UI.Instance != null ? Player_UI.Instance.LayerToasts : null;
        if (parent == null)
        {
            Canvas canvas = FindAnyObjectByType<Canvas>();
            if (canvas == null) return;
            parent = canvas.transform;
        }

        // Top-Center below TopResourceBar — NEVER collides with IslandGuide (top-left) or ClockPanel (top-right)!
        panel = UITheme.CreateRect("NotifierPanel", parent);
        panel.anchorMin = new Vector2(0.5f, 1f);
        panel.anchorMax = new Vector2(0.5f, 1f);
        panel.pivot = new Vector2(0.5f, 1f);
        panel.anchoredPosition = new Vector2(0f, -74f);
        panel.sizeDelta = new Vector2(400f, 340f);

        VerticalLayoutGroup layout = panel.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(0, 0, 0, 0);
        layout.spacing = 7f;
        layout.childAlignment = TextAnchor.UpperCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
    }

    private IEnumerator ShowQueueRoutine()
    {
        isShowing = true;
        while (queue.Count > 0)
        {
            NotificationEntry entry = queue.Dequeue();
            SpawnNotification(entry);
            AudioManager.Instance?.PlayNotificationSound(entry.key, entry.type);
            yield return new WaitForSecondsRealtime(0.24f);
        }
        isShowing = false;
    }

    private void SpawnNotification(NotificationEntry entry)
    {
        EnsureUi();
        if (panel == null) return;

        activeCards.RemoveAll(c => c == null);
        while (activeCards.Count >= MaxVisibleToasts)
        {
            GameObject oldest = activeCards[0];
            activeCards.RemoveAt(0);
            if (oldest != null) Destroy(oldest);
        }

        Color accent = GetAccentColor(entry.type);
        bool clickable = entry.focusWorldPos.HasValue;

        RectTransform cardRT = UITheme.CreateRect("ToastCard", panel);
        Image bg = UITheme.ApplyPanelStyle(cardRT.gameObject, UITheme.PanelBg, new Color(accent.r, accent.g, accent.b, 0.78f), true);
        bg.raycastTarget = clickable;

        CanvasGroup cg = cardRT.gameObject.AddComponent<CanvasGroup>();
        cg.blocksRaycasts = clickable;
        cg.interactable = clickable;

        // Auto-sizing layout so multi-line messages NEVER bleed outside the card!
        HorizontalLayoutGroup hlg = cardRT.gameObject.AddComponent<HorizontalLayoutGroup>();
        hlg.padding = new RectOffset(10, 12, 9, 11);
        hlg.spacing = 10f;
        hlg.childAlignment = TextAnchor.MiddleLeft;
        hlg.childControlWidth = true;
        hlg.childControlHeight = true;
        hlg.childForceExpandWidth = false;
        hlg.childForceExpandHeight = false;

        ContentSizeFitter csf = cardRT.gameObject.AddComponent<ContentSizeFitter>();
        csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
        csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        LayoutElement cardLE = cardRT.gameObject.AddComponent<LayoutElement>();
        cardLE.minHeight = 44f;
        cardLE.preferredWidth = 400f;

        // Crisp severity icon badge
        Sprite badgeSpr = GetBadgeSprite(entry.type);
        if (badgeSpr != null)
        {
            UITheme.CreateIcon(cardRT, "BadgeIcon", badgeSpr, 24f);
        }

        string display = clickable
            ? $"{entry.message}  <size=11><color=#FFE08A>[Klick = Fokus]</color></size>"
            : entry.message;

        TextMeshProUGUI tmp = UITheme.CreateText(cardRT, "Text", display, 13.5f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, false);
        LayoutElement txtLE = tmp.gameObject.AddComponent<LayoutElement>();
        txtLE.flexibleWidth = 1f;

        // Bottom thin timer progress bar (ignoreLayout so it sits flush along bottom edge!)
        RectTransform barRT = UITheme.CreateRect("TimerBar", cardRT);
        barRT.anchorMin = new Vector2(0f, 0f);
        barRT.anchorMax = new Vector2(1f, 0f);
        barRT.pivot = new Vector2(0f, 0f);
        barRT.offsetMin = new Vector2(4f, 1f);
        barRT.offsetMax = new Vector2(-4f, 4f);
        LayoutElement barLE = barRT.gameObject.AddComponent<LayoutElement>();
        barLE.ignoreLayout = true;
        Image barImg = barRT.gameObject.AddComponent<Image>();
        barImg.sprite = UITheme.GlossyBarSprite;
        barImg.type = Image.Type.Filled;
        barImg.fillMethod = Image.FillMethod.Horizontal;
        barImg.color = accent;
        barImg.raycastTarget = false;

        if (clickable)
        {
            Vector2 focusPos = entry.focusWorldPos.Value;
            Button btn = cardRT.gameObject.AddComponent<Button>();
            btn.targetGraphic = bg;
            btn.transition = Selectable.Transition.None;
            btn.onClick.AddListener(() =>
            {
                CameraController.Instance?.FocusOnWorldPosition(focusPos);
                AudioManager.Instance?.PlaySelectSound();
            });
        }

        activeCards.Add(cardRT.gameObject);
        StartCoroutine(AnimateToastRoutine(cardRT.gameObject, cg, barImg));
    }

    private IEnumerator AnimateToastRoutine(GameObject cardGO, CanvasGroup cg, Image timerBar)
    {
        const float holdDuration = 4.6f;

        if (cg != null && cardGO != null)
        {
            cg.alpha = 0f;
            cardGO.transform.localScale = new Vector3(0.95f, 0.95f, 1f);
            float t = 0f;
            while (t < 0.18f && cardGO != null)
            {
                t += Time.unscaledDeltaTime;
                float u = Mathf.Clamp01(t / 0.18f);
                cg.alpha = u;
                cardGO.transform.localScale = Vector3.Lerp(new Vector3(0.95f, 0.95f, 1f), Vector3.one, u);
                yield return null;
            }
            if (cardGO != null)
            {
                cg.alpha = 1f;
                cardGO.transform.localScale = Vector3.one;
            }
        }

        float elapsedHold = 0f;
        while (elapsedHold < holdDuration && cardGO != null)
        {
            elapsedHold += Time.unscaledDeltaTime;
            if (timerBar != null) timerBar.fillAmount = 1f - Mathf.Clamp01(elapsedHold / holdDuration);
            yield return null;
        }

        if (cg != null)
        {
            float t = 0f;
            while (t < 0.45f && cardGO != null)
            {
                t += Time.unscaledDeltaTime;
                cg.alpha = Mathf.Lerp(1f, 0f, t / 0.45f);
                yield return null;
            }
        }

        activeCards.Remove(cardGO);
        if (cardGO != null) Destroy(cardGO);
    }

    private static Sprite GetBadgeSprite(NotificationType type)
    {
        switch (type)
        {
            case NotificationType.Success: return UITheme.GetUiIcon("badge_success");
            case NotificationType.Warning: return UITheme.GetUiIcon("badge_warning");
            case NotificationType.Combat:  return UITheme.GetUiIcon("badge_combat");
            case NotificationType.Chat:    return UITheme.GetUiIcon("icon_chat");
            default:                       return UITheme.GetUiIcon("badge_info");
        }
    }

    private static Color GetAccentColor(NotificationType type)
    {
        switch (type)
        {
            case NotificationType.Success: return UITheme.AccentGreenHi;
            case NotificationType.Warning: return UITheme.TextWarning;
            case NotificationType.Combat:  return UITheme.AccentRedHi;
            case NotificationType.Chat:    return UITheme.AccentBlueHi;
            default:                       return UITheme.AccentGold;
        }
    }
}
