using UnityEngine;
using UnityEngine.UI;
using TMPro;
using System.Collections.Generic;

/// <summary>
/// High-craft Line Chart rendered via a single custom MaskableGraphic mesh:
/// - Smooth thick polyline + soft vertical gradient area fill underneath
/// - Highlighted 0 break-even baseline when values cross zero
/// - Crisp Y-axis values (no 1000+ clipping), X-axis time ticks (-5m .. Jetzt) & Current/Min/Max summary header
/// - Zero 129-GameObject churn per tab switch!
/// </summary>
public class UI_LineChart : MonoBehaviour
{
    public Sprite circleSprite;
    public Color graphColor = new Color(0.96f, 0.80f, 0.38f, 1f);

    private RectTransform graphContainer;
    private readonly List<GameObject> labelObjects = new List<GameObject>();
    private ChartMeshGraphic meshGraphic;

    private void Awake()
    {
        graphContainer = GetComponent<RectTransform>();
    }

    public void ShowGraph(List<float> valueList, Color? lineColorOverride = null)
    {
        if (graphContainer == null) graphContainer = GetComponent<RectTransform>();
        if (graphContainer == null) return;

        ClearLabels();
        EnsureMeshGraphic();

        Canvas.ForceUpdateCanvases();
        float graphHeight = graphContainer.rect.height;
        float graphWidth = graphContainer.rect.width;
        if (graphWidth < 20f) graphWidth = 680f;
        if (graphHeight < 20f) graphHeight = 420f;

        if (valueList == null || valueList.Count == 0)
        {
            meshGraphic.SetData(null, Color.clear, 0f, false);
            TextMeshProUGUI empty = UITheme.CreateText(graphContainer, "EmptyGraph", "Noch keine Daten gesammelt …", 16f, UITheme.TextMuted, TextAlignmentOptions.Center);
            empty.rectTransform.anchorMin = Vector2.zero;
            empty.rectTransform.anchorMax = Vector2.one;
            empty.rectTransform.offsetMin = Vector2.zero;
            empty.rectTransform.offsetMax = Vector2.zero;
            labelObjects.Add(empty.gameObject);
            return;
        }

        Color lineColor = lineColorOverride ?? graphColor;
        const float padLeft = 66f;
        const float padRight = 22f;
        const float padBottom = 30f;
        const float padTop = 30f;

        float plotW = Mathf.Max(40f, graphWidth - padLeft - padRight);
        float plotH = Mathf.Max(40f, graphHeight - padTop - padBottom);

        float dataMax = float.MinValue;
        float dataMin = float.MaxValue;
        for (int i = 0; i < valueList.Count; i++)
        {
            if (valueList[i] > dataMax) dataMax = valueList[i];
            if (valueList[i] < dataMin) dataMin = valueList[i];
        }

        float yMin = dataMin > 0f ? 0f : dataMin * 1.15f;
        float yMax = dataMax < 0f ? 0f : dataMax;
        float span = yMax - yMin;
        if (span < 1f) { yMax = yMin + 10f; span = 10f; }
        else { yMax += span * 0.14f; span = yMax - yMin; }

        // Summary badge (Aktuell / Min / Max) at top-right of plot
        float curVal = valueList[valueList.Count - 1];
        string curCol = curVal < 0f ? "#FB7185" : "#86EFAC";
        TextMeshProUGUI summary = UITheme.CreateText(graphContainer, "SummaryStats",
            $"Aktuell: <color={curCol}><b>{curVal:0.#}</b></color>   ·   Min: {dataMin:0.#}   ·   Max: {dataMax:0.#}",
            12.5f, UITheme.TextSecondary, TextAlignmentOptions.MidlineRight);
        summary.rectTransform.anchorMin = new Vector2(0f, 1f);
        summary.rectTransform.anchorMax = new Vector2(1f, 1f);
        summary.rectTransform.pivot = new Vector2(1f, 1f);
        summary.rectTransform.offsetMin = new Vector2(padLeft, -26f);
        summary.rectTransform.offsetMax = new Vector2(-padRight, -4f);
        labelObjects.Add(summary.gameObject);

        // 4 horizontal gridlines + crisp Y-axis labels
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
            glImg.color = new Color(1f, 1f, 1f, g == 0 ? 0.24f : 0.08f);
            glImg.raycastTarget = false;
            labelObjects.Add(gl.gameObject);

            TextMeshProUGUI lbl = UITheme.CreateText(graphContainer, "YLabel_" + g, $"{val:0.#}", 11.5f, UITheme.TextMuted, TextAlignmentOptions.MidlineRight);
            lbl.rectTransform.anchorMin = Vector2.zero;
            lbl.rectTransform.anchorMax = Vector2.zero;
            lbl.rectTransform.pivot = new Vector2(1f, 0.5f);
            lbl.rectTransform.anchoredPosition = new Vector2(padLeft - 8f, y);
            lbl.rectTransform.sizeDelta = new Vector2(58f, 20f);
            labelObjects.Add(lbl.gameObject);
        }

        // Highlighted 0 break-even line when negative values exist
        float zeroY = padBottom + ((0f - yMin) / span) * plotH;
        bool hasNeg = yMin < -0.01f && yMax > 0.01f;
        if (hasNeg)
        {
            RectTransform zl = UITheme.CreateRect("ZeroBaseline", graphContainer);
            zl.anchorMin = Vector2.zero;
            zl.anchorMax = Vector2.zero;
            zl.pivot = new Vector2(0f, 0.5f);
            zl.anchoredPosition = new Vector2(padLeft, zeroY);
            zl.sizeDelta = new Vector2(plotW, 1.5f);
            Image zlImg = zl.gameObject.AddComponent<Image>();
            zlImg.color = new Color(0.98f, 0.82f, 0.40f, 0.45f);
            zlImg.raycastTarget = false;
            labelObjects.Add(zl.gameObject);
        }

        // X-axis time ticks (RecordInterval = 5s per sample)
        float totalSec = Mathf.Max(5f, (valueList.Count - 1) * 5f);
        string[] xTexts = { FormatAgo(totalSec), FormatAgo(totalSec * 0.5f), "Jetzt" };
        float[] xFracs = { 0f, 0.5f, 1f };
        for (int i = 0; i < 3; i++)
        {
            TextMeshProUGUI xLbl = UITheme.CreateText(graphContainer, "XLabel_" + i, xTexts[i], 11f, UITheme.TextMuted,
                i == 0 ? TextAlignmentOptions.MidlineLeft : (i == 2 ? TextAlignmentOptions.MidlineRight : TextAlignmentOptions.Center));
            xLbl.rectTransform.anchorMin = Vector2.zero;
            xLbl.rectTransform.anchorMax = Vector2.zero;
            xLbl.rectTransform.pivot = new Vector2(xFracs[i], 0.5f);
            xLbl.rectTransform.anchoredPosition = new Vector2(padLeft + xFracs[i] * plotW, 14f);
            xLbl.rectTransform.sizeDelta = new Vector2(68f, 18f);
            labelObjects.Add(xLbl.gameObject);
        }

        // Compute normalized points in local mesh coordinates (origin at bottom-left of graphContainer)
        List<Vector2> pts = new List<Vector2>(Mathf.Max(2, valueList.Count));
        if (valueList.Count == 1)
        {
            float y = padBottom + ((valueList[0] - yMin) / span) * plotH;
            pts.Add(new Vector2(padLeft, y));
            pts.Add(new Vector2(padLeft + plotW, y));
        }
        else
        {
            float xStep = plotW / (valueList.Count - 1);
            for (int i = 0; i < valueList.Count; i++)
            {
                float x = padLeft + i * xStep;
                float y = padBottom + ((valueList[i] - yMin) / span) * plotH;
                pts.Add(new Vector2(x, y));
            }
        }

        meshGraphic.transform.SetAsLastSibling();
        meshGraphic.SetData(pts, lineColor, Mathf.Clamp(zeroY, padBottom, padBottom + plotH), true);
    }

    private static string FormatAgo(float sec)
    {
        if (sec >= 60f) return $"-{sec / 60f:0.#}m";
        return $"-{Mathf.RoundToInt(sec)}s";
    }

    private void EnsureMeshGraphic()
    {
        if (meshGraphic != null) return;
        RectTransform rt = UITheme.CreateRect("ChartMesh", graphContainer);
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
        meshGraphic = rt.gameObject.AddComponent<ChartMeshGraphic>();
        meshGraphic.raycastTarget = false;
    }

    private void ClearLabels()
    {
        for (int i = 0; i < labelObjects.Count; i++)
        {
            if (labelObjects[i] != null) Destroy(labelObjects[i]);
        }
        labelObjects.Clear();
    }

    /// <summary>Single-draw-call smooth polyline + soft gradient area fill + circular point markers.</summary>
    private sealed class ChartMeshGraphic : MaskableGraphic
    {
        private List<Vector2> points;
        private Color lineCol = Color.white;
        private float baselineY;
        private bool drawFill;

        public void SetData(List<Vector2> pts, Color col, float baseY, bool fill)
        {
            points = pts;
            lineCol = col;
            baselineY = baseY;
            drawFill = fill;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (points == null || points.Count < 2) return;

            Rect r = rectTransform.rect;
            Vector2 origin = new Vector2(r.xMin, r.yMin);

            // 1. Soft vertical gradient area fill underneath curve
            if (drawFill)
            {
                Color topCol = new Color(lineCol.r, lineCol.g, lineCol.b, 0.24f);
                Color botCol = new Color(lineCol.r, lineCol.g, lineCol.b, 0.01f);
                for (int i = 0; i < points.Count - 1; i++)
                {
                    Vector2 a = origin + points[i];
                    Vector2 b = origin + points[i + 1];
                    Vector2 a0 = origin + new Vector2(points[i].x, baselineY);
                    Vector2 b0 = origin + new Vector2(points[i + 1].x, baselineY);
                    AddQuad(vh, a0, a, b, b0, botCol, topCol, topCol, botCol);
                }
            }

            // 2. Smooth joined polyline with thickness 3.2px
            const float halfThick = 1.6f;
            for (int i = 0; i < points.Count - 1; i++)
            {
                Vector2 a = origin + points[i];
                Vector2 b = origin + points[i + 1];
                Vector2 dir = b - a;
                float len = dir.magnitude;
                if (len < 0.001f) continue;
                Vector2 perp = new Vector2(-dir.y / len, dir.x / len) * halfThick;
                AddQuad(vh, a - perp, a + perp, b + perp, b - perp, lineCol, lineCol, lineCol, lineCol);
            }

            // 3. Crisp octagonal dot on every sampled point (and larger highlight dot on latest point!)
            int step = points.Count > 36 ? 2 : 1;
            for (int i = 0; i < points.Count; i += step)
            {
                bool isLast = i >= points.Count - step;
                AddDisc(vh, origin + points[i], isLast ? 5.2f : 3.2f, isLast ? Color.white : lineCol);
            }
            if ((points.Count - 1) % step != 0)
            {
                AddDisc(vh, origin + points[points.Count - 1], 5.2f, Color.white);
            }
        }

        private static void AddQuad(VertexHelper vh, Vector2 p0, Vector2 p1, Vector2 p2, Vector2 p3, Color c0, Color c1, Color c2, Color c3)
        {
            int idx = vh.currentVertCount;
            vh.AddVert(p0, c0, Vector2.zero);
            vh.AddVert(p1, c1, Vector2.zero);
            vh.AddVert(p2, c2, Vector2.zero);
            vh.AddVert(p3, c3, Vector2.zero);
            vh.AddTriangle(idx, idx + 1, idx + 2);
            vh.AddTriangle(idx, idx + 2, idx + 3);
        }

        private static void AddDisc(VertexHelper vh, Vector2 center, float radius, Color col)
        {
            const int segs = 10;
            int centerIdx = vh.currentVertCount;
            vh.AddVert(center, col, Vector2.zero);
            for (int i = 0; i < segs; i++)
            {
                float a = i * Mathf.PI * 2f / segs;
                vh.AddVert(center + new Vector2(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius), col, Vector2.zero);
            }
            for (int i = 0; i < segs; i++)
            {
                vh.AddTriangle(centerIdx, centerIdx + 1 + i, centerIdx + 1 + ((i + 1) % segs));
            }
        }
    }
}
