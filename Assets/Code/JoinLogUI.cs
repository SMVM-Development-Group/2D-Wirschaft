using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using TMPro;

/// <summary>
/// Handles the animated join/leave log feed in the Lobby.
/// Uses unscaledDeltaTime and supports clean runtime docking via SetContainer().
/// </summary>
public class JoinLogUI : MonoBehaviour
{
    [Header("Configuration")]
    [SerializeField] private GameObject logTextPrefab;
    [SerializeField] private Transform logContainer;
    [SerializeField] private int maxMessages = 4;
    [SerializeField] private float messageLifetime = 4f;
    [SerializeField] private float slideDuration = 0.25f;

    private readonly List<GameObject> activeMessages = new List<GameObject>();
    private bool isDocked;

    public void SetContainer(Transform newContainer)
    {
        logContainer = newContainer;
        isDocked = newContainer != null;
    }

    public void LogPlayerJoin(string playerName)
    {
        SpawnEntry($"<color=#6FE38B>[+]</color> {playerName} ist beigetreten");
    }

    public void LogPlayerLeave(string playerName)
    {
        SpawnEntry($"<color=#F56B6B>[-]</color> {playerName} hat verlassen");
    }

    private void SpawnEntry(string richText)
    {
        if (logContainer == null) return;

        GameObject go;
        TextMeshProUGUI tmp;
        if (!isDocked && logTextPrefab != null)
        {
            go = Instantiate(logTextPrefab, logContainer);
            go.SetActive(true);
            tmp = go.GetComponent<TextMeshProUGUI>();
        }
        else
        {
            tmp = UITheme.CreateText(logContainer, "JoinLogEntry", richText, 13f, UITheme.TextPrimary, TextAlignmentOptions.MidlineLeft);
            go = tmp.gameObject;
        }

        if (tmp != null)
        {
            tmp.text = richText;
            tmp.fontSize = 13f;
            tmp.raycastTarget = false;
        }

        activeMessages.Add(go);
        while (activeMessages.Count > maxMessages)
        {
            GameObject oldest = activeMessages[0];
            activeMessages.RemoveAt(0);
            if (oldest != null) Destroy(oldest);
        }

        StartCoroutine(AnimateAndExpire(go, tmp));
    }

    private IEnumerator AnimateAndExpire(GameObject go, TextMeshProUGUI tmp)
    {
        if (tmp != null)
        {
            Color c = tmp.color;
            c.a = 0f;
            tmp.color = c;
            float t = 0f;
            while (t < slideDuration && tmp != null)
            {
                t += Time.unscaledDeltaTime;
                c.a = Mathf.Clamp01(t / Mathf.Max(0.01f, slideDuration));
                tmp.color = c;
                yield return null;
            }
        }

        yield return new WaitForSecondsRealtime(messageLifetime);

        if (tmp != null)
        {
            Color c = tmp.color;
            float t = 0f;
            while (t < 0.6f && tmp != null)
            {
                t += Time.unscaledDeltaTime;
                c.a = Mathf.Lerp(1f, 0f, t / 0.6f);
                tmp.color = c;
                yield return null;
            }
        }

        activeMessages.Remove(go);
        if (go != null) Destroy(go);
    }
}
