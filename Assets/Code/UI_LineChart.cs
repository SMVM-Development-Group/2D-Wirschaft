using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections.Generic;

/// <summary>
/// Clean, readable Line Chart with horizontal gridlines, Y-axis labels, smooth circular points,
/// and forced canvas layout rebuild so it NEVER renders blank/collapsed on first open!
/// </summary>
public class UI_LineChart : MonoBehaviour
{
    public Sprite circleSprite;
    public Color graphColor = new Color(0.92f, 0.76f, 0.36f, 1f);

    private RectTransform graphContainer;
    private readonly List<GameObject> gameObjectList = new List<GameObject>();

    private void Awake()
    {
        graphContainer = GetComponent<RectTransform>();
    }

    public void ShowGraph(List<float> valueList, Color? lineColorOverride = null)
    {
        if (graphContainer == null) graphContainer = GetComponent<RectTransform>();
        if (graphContainer == null) return;

        ClearGraph();

        Canvas.ForceUpdateCanvases();
        float graphHeight = graphContainer.rect.height;
        float graphWidth = graphContainer.rect.width;
        if (graphWidth < 20f) graphWidth = 680f;
        if (graphHeight < 20f) graphHeight = 420f;

        if (valueList == null || valueList.Count == 0)
        {
            TextMeshProUGUI empty = UITheme.CreateText(graphContainer, "EmptyGraph", "Noch keine Daten gesammelt...", 16f, UITheme.TextMuted, TextAlignmentOptions.Center);
            empty.rectTransform.anchorMin = Vector2.zero;
            empty.rectTransform.anchorMax = Vector2.one;
            empty.rectTransform.offsetMin = Vector2.zero;
            empty.rectTransform.offsetMax = Vector2.zero;
            gameObjectList.Add(empty.gameObject);
            return;
        }

        Color lineColor = lineColorOverride ?? graphColor;
        const float padLeft = 54f;
        const float padRight = 18f;
        const float padBottom = 26f;
        const float padTop = 20f;

        float plotW = Mathf.Max(40f, graphWidth - padLeft - padRight);
        float plotH = Mathf.Max(40f, graphHeight - padTop - padBottom);

        float yMax = float.MinValue;
        float yMin = float.MaxValue;
        for (int i = 0; i < valueList.Count; i++)
        {
            if (valueList[i] > yMax) yMax = valueList[i];
            if (valueList[i] < yMin) yMin = valueList[i];
        }

        if (yMin > 0f) yMin = 0f;
        float span = yMax - yMin;
        if (span < 1f) { yMax = yMin + 10f; span = 10f; }
        else { yMax += span * 0.12f; span = yMax - yMin; }

        // Draw 4 horizontal gridlines + Y-axis labels
        const int gridLines = 4;
        for (int g = 0; g <= gridLines; g++)
        {
            float t = (float)g / gridLines;
            float y = padBottom + t * plotH;
            float val = Mathf.Lerp(yMin, yMax, t);

            RectTransform gl = UITheme.CreateRect("GridLine_" + g, graphContainer);
            gl.anchorMin = Vector2.zero;
            gl.anchorMax = Vector2.zero;
            gl.pivot = new Vector2(0f, 0.5f);
            gl.anchoredPosition = new Vector2(padLeft, y);
            gl.sizeDelta = new Vector2(plotW, 1f);
            Image glImg = gl.gameObject.AddComponent<Image>();
            glImg.color = new Color(1f, 1f, 1f, g == 0 ? 0.25f : 0.09f);
            glImg.raycastTarget = false;
            gameObjectList.Add(gl.gameObject);

            TextMeshProUGUI lbl = UITheme.CreateText(graphContainer, "YLabel_" + g, $"{val:0.#}", 12f, UITheme.TextMuted, TextAlignmentOptions.MidlineRight);
            lbl.rectTransform.anchorMin = Vector2.zero;
            lbl.rectTransform.anchorMax = Vector2.zero;
            lbl.rectTransform.pivot = new Vector2(1f, 0.5f);
            lbl.rectTransform.anchoredPosition = new Vector2(padLeft - 8f, y);
            lbl.rectTransform.sizeDelta = new Vector2(46f, 20f);
            gameObjectList.Add(lbl.gameObject);
        }

        // Plot points & connecting lines
        float xStep = valueList.Count > 1 ? plotW / (valueList.Count - 1) : plotW;
        Vector2? prevPos = null;

        for (int i = 0; i < valueList.Count; i++)
        {
            float x = padLeft + i * xStep;
            float y = padBottom + ((valueList[i] - yMin) / span) * plotH;
            Vector2 pos = new Vector2(x, y);

            if (prevPos.HasValue)
            {
                CreateLineSegment(prevPos.Value, pos, lineColor);
            }
            CreateDot(pos, lineColor);
            prevPos = pos;
        }
    }

    private void CreateDot(Vector2 pos, Color color)
    {
        RectTransform rt = UITheme.CreateRect("Point", graphContainer);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.zero;
        rt.anchoredPosition = pos;
        rt.sizeDelta = new Vector2(8f, 8f);
        Image img = rt.gameObject.AddComponent<Image>();
        img.sprite = circleSprite != null ? circleSprite : UITheme.CircleSprite;
        img.color = color;
        img.raycastTarget = false;
        gameObjectList.Add(rt.gameObject);
    }

    private void CreateLineSegment(Vector2 a, Vector2 b, Color color)
    {
        RectTransform rt = UITheme.CreateRect("Line", graphContainer);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.zero;
        Vector2 dir = (b - a).normalized;
        float dist = Vector2.Distance(a, b);
        rt.sizeDelta = new Vector2(dist, 3f);
        rt.anchoredPosition = a + dir * (dist * 0.5f);
        rt.localEulerAngles = new Vector3(0f, 0f, Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg);

        Image img = rt.gameObject.AddComponent<Image>();
        img.color = new Color(color.r, color.g, color.b, 0.85f);
        img.raycastTarget = false;
        gameObjectList.Add(rt.gameObject);
    }

    private void ClearGraph()
    {
        for (int i = 0; i < gameObjectList.Count; i++)
        {
            if (gameObjectList[i] != null) Destroy(gameObjectList[i]);
        }
        gameObjectList.Clear();
    }
}
