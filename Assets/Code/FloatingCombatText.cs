using UnityEngine;

/// <summary>
/// Lightweight world-space floating combat text for damage numbers, counter callouts, and heals.
/// </summary>
public class FloatingCombatText : MonoBehaviour
{
    private TextMesh textMesh;
    private float elapsed;
    private float lifetime = 0.85f;
    private Vector3 velocity;
    private Color baseColor;

    public static void Spawn(Vector3 worldPos, string text, Color color, float scale = 0.11f)
    {
        if (string.IsNullOrEmpty(text)) return;

        GameObject go = new GameObject("CombatText");
        go.transform.position = new Vector3(worldPos.x + Random.Range(-0.22f, 0.22f), worldPos.y + 0.35f, -0.55f);
        go.transform.localScale = Vector3.one * scale;

        FloatingCombatText fct = go.AddComponent<FloatingCombatText>();
        fct.Initialize(text, color);
    }

    private void Initialize(string text, Color color)
    {
        baseColor = color;
        velocity = new Vector3(Random.Range(-0.35f, 0.35f), 1.35f, 0f);

        textMesh = gameObject.AddComponent<TextMesh>();
        textMesh.text = text;
        textMesh.fontSize = 36;
        textMesh.fontStyle = FontStyle.Bold;
        textMesh.alignment = TextAlignment.Center;
        textMesh.anchor = TextAnchor.MiddleCenter;
        textMesh.color = color;

        MeshRenderer mr = GetComponent<MeshRenderer>();
        if (mr != null) mr.sortingOrder = 60;
    }

    private void Update()
    {
        elapsed += Time.deltaTime;
        if (elapsed >= lifetime)
        {
            Destroy(gameObject);
            return;
        }

        transform.position += velocity * Time.deltaTime;
        velocity.y *= (1f - Time.deltaTime * 1.6f);

        float alpha = elapsed < lifetime * 0.55f
            ? 1f
            : Mathf.Lerp(1f, 0f, (elapsed - lifetime * 0.55f) / (lifetime * 0.45f));

        if (textMesh != null)
        {
            Color c = baseColor;
            c.a = alpha;
            textMesh.color = c;
        }
    }
}
