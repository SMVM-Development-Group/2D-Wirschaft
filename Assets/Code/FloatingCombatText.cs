using System.Collections.Generic;
using UnityEngine;
using TMPro;

/// <summary>
/// Pooled crisp world-space TextMeshPro SDF floating combat/economy text:
/// - Sharp dark outline readable over bright desert/snow/plains terrain
/// - Uses unscaledDeltaTime so numbers stay crisp even at 2x/4x GameSpeed!
/// - Exponential drag + juicy punch scale pop-in
/// - Respects Fog of War visibility so unseen fights never leak numbers!
/// </summary>
public class FloatingCombatText : MonoBehaviour
{
    private static readonly Stack<FloatingCombatText> pool = new Stack<FloatingCombatText>(48);
    private static Transform poolRoot;

    private TextMeshPro tmp;
    private float elapsed;
    private float lifetime = 0.88f;
    private Vector3 velocity;
    private Color baseColor;
    private float targetScale = 1f;
    private bool in3D;

    public static void Spawn(Vector3 worldPos, string text, Color color, float scale = 0.11f, bool requireVisibility = true)
    {
        if (string.IsNullOrEmpty(text)) return;
        if (requireVisibility && !FogProjector.IsVisible(worldPos)) return;

        FloatingCombatText fct = Acquire();
        bool three = IslesView.IsActive3D;
        fct.in3D = three;
        fct.gameObject.layer = three ? IslesView.Layer3D : 0;

        if (three)
        {
            Vector3 p3 = IslesView.WorldPoint3D(new Vector2(worldPos.x, worldPos.y), 0.90f);
            p3.x += Random.Range(-0.22f, 0.22f);
            p3.z += Random.Range(-0.22f, 0.22f);
            fct.transform.position = p3;
            fct.transform.rotation = IslesView.CameraRotation3D;
        }
        else
        {
            fct.transform.position = new Vector3(
                worldPos.x + Random.Range(-0.26f, 0.26f),
                worldPos.y + 0.42f + Random.Range(-0.08f, 0.14f),
                -0.60f);
            fct.transform.rotation = Quaternion.identity;
        }

        fct.Initialize(text, color, scale);
    }

    private static FloatingCombatText Acquire()
    {
        while (pool.Count > 0)
        {
            FloatingCombatText item = pool.Pop();
            if (item != null)
            {
                item.gameObject.SetActive(true);
                return item;
            }
        }

        if (poolRoot == null)
        {
            GameObject root = new GameObject("FloatingCombatText_Pool");
            poolRoot = root.transform;
        }

        GameObject go = new GameObject("CombatText");
        go.transform.SetParent(poolRoot, false);
        FloatingCombatText fct = go.AddComponent<FloatingCombatText>();
        fct.SetupRenderer();
        return fct;
    }

    private void SetupRenderer()
    {
        tmp = gameObject.AddComponent<TextMeshPro>();
        tmp.alignment = TextAlignmentOptions.Center;
        tmp.fontStyle = FontStyles.Bold;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.fontSize = 4.2f;
        tmp.outlineWidth = 0.24f;
        tmp.outlineColor = new Color32(14, 10, 8, 235);
        tmp.sortingOrder = 65;
        RectTransform rt = tmp.rectTransform;
        rt.sizeDelta = new Vector2(6f, 1.4f);
    }

    private void Initialize(string text, Color color, float scale)
    {
        if (tmp == null) SetupRenderer();
        elapsed = 0f;
        baseColor = color;
        float zoomMult = in3D ? Mathf.Clamp(IslesView.CameraZoom3D / 14f, 0.85f, 1.75f) : 1f;
        targetScale = Mathf.Clamp(scale / 0.11f, 0.72f, 1.55f) * zoomMult;
        velocity = in3D
            ? new Vector3(Random.Range(-0.32f, 0.32f), 1.65f, Random.Range(-0.32f, 0.32f))
            : new Vector3(Random.Range(-0.36f, 0.36f), 1.48f, 0f);

        tmp.text = text;
        tmp.color = color;
        transform.localScale = Vector3.one * (targetScale * 0.65f);
    }

    private void Update()
    {
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        elapsed += dt;
        if (elapsed >= lifetime)
        {
            gameObject.SetActive(false);
            if (pool.Count < 80) pool.Push(this);
            else Destroy(gameObject);
            return;
        }

        transform.position += velocity * dt;
        velocity.y *= Mathf.Exp(-1.9f * dt);
        if (in3D && IslesView.IsActive3D)
        {
            transform.rotation = IslesView.CameraRotation3D;
        }

        // Juicy punch pop-in during first 0.14s
        float popT = Mathf.Clamp01(elapsed / 0.14f);
        float sc = popT < 0.65f
            ? Mathf.Lerp(0.65f, 1.18f, popT / 0.65f)
            : Mathf.Lerp(1.18f, 1.0f, (popT - 0.65f) / 0.35f);
        transform.localScale = Vector3.one * (targetScale * sc);

        float alpha = elapsed < lifetime * 0.58f
            ? 1f
            : Mathf.Lerp(1f, 0f, (elapsed - lifetime * 0.58f) / (lifetime * 0.42f));

        if (tmp != null)
        {
            Color c = baseColor;
            c.a = alpha;
            tmp.color = c;
        }
    }
}
