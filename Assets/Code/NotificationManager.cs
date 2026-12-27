using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public enum NotificationType { Info, Success, Warning, Combat, Chat }

/// <summary>
/// Non-blocking, animated toast notification manager with severity accents and unscaled timing.
/// Fixes:
/// - raycastTarget = false on panel and cards (never blocks world clicks or camera pan!)
/// - Unscaled timing so animations aren't distorted by GameSpeed
/// - Severity accent strip + max visible cap (4)
/// </summary>
public class NotificationManager : MonoBehaviour
{
    private sealed class NotificationEntry
    {
        public string key;
        public string message;
        public NotificationType type;
    }

    public static NotificationManager Instance { get; private set; }

    private readonly Queue<NotificationEntry> queue = new Queue<NotificationEntry>();
    private readonly Dictionary<string, float> cooldowns = new Dictionary<string, float>();
    private readonly List<GameObject> activeCards = new List<GameObject>();
    private const int MaxVisibleToasts = 4;

    private RectTransform panel;
    private bool isShowing;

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
        if (Instance == this) Instance = null;
    }

    private void Start()
    {
        EnsureUi();
    }

    public void Notify(string key, string message, float cooldownSeconds = 8f, NotificationType type = NotificationType.Info)
    {
        if (string.IsNullOrEmpty(message)) return;

        if (!string.IsNullOrEmpty(key) &&
            cooldowns.TryGetValue(key, out float nextAllowed) &&
            Time.unscaledTime < nextAllowed)
        {
            return;
        }

        if (!string.IsNullOrEmpty(key))
        {
            cooldowns[key] = Time.unscaledTime + cooldownSeconds;
        }

        queue.Enqueue(new NotificationEntry { key = key, message = message, type = type });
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

        panel = UITheme.CreateRect("NotifierPanel", parent);
        panel.anchorMin = new Vector2(0f, 1f);
        panel.anchorMax = new Vector2(0f, 1f);
        panel.pivot = new Vector2(0f, 1f);
        panel.anchoredPosition = new Vector2(16f, -76f);
        panel.sizeDelta = new Vector2(340f, 340f);

        // NO Image / raycastTarget on container -> 100% click-through!
        VerticalLayoutGroup layout = panel.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(0, 0, 0, 0);
        layout.spacing = 8f;
        layout.childAlignment = TextAnchor.UpperLeft;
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
            SpawnNotification(entry.message, entry.type);
            AudioManager.Instance?.PlayNotificationSound(entry.key, entry.type);
            yield return new WaitForSecondsRealtime(0.28f);
        }
        isShowing = false;
    }

    private void SpawnNotification(string message, NotificationType type)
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

        Color accent = GetAccentColor(type);

        RectTransform cardRT = UITheme.CreateRect("ToastCard", panel);
        Image bg = UITheme.ApplyPanelStyle(cardRT.gameObject, UITheme.PanelBg, new Color(accent.r, accent.g, accent.b, 0.7f), true);
        bg.raycastTarget = false;

        LayoutElement le = cardRT.gameObject.AddComponent<LayoutElement>();
        le.minHeight = 46f;
        le.preferredWidth = 340f;

        CanvasGroup cg = cardRT.gameObject.AddComponent<CanvasGroup>();
        cg.blocksRaycasts = false;
        cg.interactable = false;

        // Left colored accent bar
        RectTransform barRT = UITheme.CreateRect("AccentBar", cardRT);
        barRT.anchorMin = new Vector2(0f, 0f);
        barRT.anchorMax = new Vector2(0f, 1f);
        barRT.pivot = new Vector2(0f, 0.5f);
        barRT.offsetMin = new Vector2(2f, 4f);
        barRT.offsetMax = new Vector2(7f, -4f);
        Image barImg = barRT.gameObject.AddComponent<Image>();
        barImg.color = accent;
        barImg.raycastTarget = false;

        TextMeshProUGUI tmp = UITheme.CreateText(cardRT, "Text", message, 14f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft, FontStyles.Normal, false);
        tmp.rectTransform.anchorMin = Vector2.zero;
        tmp.rectTransform.anchorMax = Vector2.one;
        tmp.rectTransform.offsetMin = new Vector2(16f, 8f);
        tmp.rectTransform.offsetMax = new Vector2(-12f, -8f);

        activeCards.Add(cardRT.gameObject);
        StartCoroutine(AnimateToastRoutine(cardRT.gameObject, cg));
    }

    private IEnumerator AnimateToastRoutine(GameObject cardGO, CanvasGroup cg)
    {
        if (cg != null)
        {
            cg.alpha = 0f;
            float t = 0f;
            while (t < 0.2f && cardGO != null)
            {
                t += Time.unscaledDeltaTime;
                cg.alpha = Mathf.Clamp01(t / 0.2f);
                yield return null;
            }
            if (cg != null) cg.alpha = 1f;
        }

        yield return new WaitForSecondsRealtime(4.6f);

        if (cg != null)
        {
            float t = 0f;
            while (t < 0.55f && cardGO != null)
            {
                t += Time.unscaledDeltaTime;
                cg.alpha = Mathf.Lerp(1f, 0f, t / 0.55f);
                yield return null;
            }
        }

        activeCards.Remove(cardGO);
        if (cardGO != null) Destroy(cardGO);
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
