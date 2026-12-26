using System;
using UnityEngine;

/// <summary>
/// Arced, target-tracking Arrow & Naval Cannonball projectile with true impact-timed damage callback.
/// </summary>
public class ArrowProjectile : MonoBehaviour
{
    private static Sprite arrowSprite;
    private static Sprite cannonSprite;

    private Vector3 startPos;
    private Vector3 targetPos;
    private Transform trackedTarget;
    private float duration;
    private float elapsed;
    private float arcHeight;
    private bool isCannonball;
    private Action onImpact;

    public static void Spawn(Vector3 from, Vector3 to)
    {
        SpawnWithImpact(from, to, null, null, false);
    }

    public static void SpawnVisualOnly(Vector3 from, Vector3 to, bool isCannon = false)
    {
        SpawnWithImpact(from, to, null, null, isCannon);
    }

    public static void SpawnWithImpact(Vector3 from, Vector3 to, Transform targetTransform, Action onImpactCallback, bool isCannon = false)
    {
        GameObject obj = new GameObject(isCannon ? "CannonballProjectile" : "ArrowProjectile");
        obj.transform.position = new Vector3(from.x, from.y, -0.35f);
        ArrowProjectile proj = obj.AddComponent<ArrowProjectile>();
        proj.Initialize(from, to, targetTransform, onImpactCallback, isCannon);
    }

    private void Initialize(Vector3 from, Vector3 to, Transform targetTransform, Action onImpactCallback, bool isCannon)
    {
        startPos = new Vector3(from.x, from.y, -0.35f);
        targetPos = new Vector3(to.x, to.y, -0.35f);
        trackedTarget = targetTransform;
        onImpact = onImpactCallback;
        isCannonball = isCannon;

        float dist = Vector2.Distance(startPos, targetPos);
        float speed = isCannon ? 14f : 20f;
        duration = Mathf.Clamp(dist / speed, 0.08f, 1.35f);
        arcHeight = Mathf.Clamp(dist * (isCannon ? 0.16f : 0.10f), 0.15f, 2.2f);

        SpriteRenderer sr = gameObject.AddComponent<SpriteRenderer>();
        sr.sortingOrder = 32;

        if (isCannon)
        {
            sr.sprite = GetCannonSprite();
            sr.color = new Color(0.18f, 0.18f, 0.22f, 1f);
            transform.localScale = new Vector3(0.32f, 0.32f, 1f);
        }
        else
        {
            sr.sprite = GetArrowSprite();
            sr.color = new Color(0.95f, 0.85f, 0.58f, 1f);
            transform.localScale = new Vector3(0.75f, 0.14f, 1f);
        }
    }

    private void Update()
    {
        if (trackedTarget != null && trackedTarget.gameObject.activeInHierarchy)
        {
            targetPos = new Vector3(trackedTarget.position.x, trackedTarget.position.y, -0.35f);
        }

        elapsed += Time.deltaTime;
        float t = Mathf.Clamp01(elapsed / duration);

        Vector3 linear = Vector3.Lerp(startPos, targetPos, t);
        float arc = 4f * arcHeight * t * (1f - t);
        Vector3 nextPos = new Vector3(linear.x, linear.y + arc, -0.35f);

        if (!isCannonball)
        {
            Vector3 dir = nextPos - transform.position;
            if (dir.sqrMagnitude > 0.0001f)
            {
                float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
                transform.rotation = Quaternion.Euler(0f, 0f, angle);
            }
        }

        transform.position = nextPos;

        if (t >= 1f)
        {
            onImpact?.Invoke();
            Destroy(gameObject);
        }
    }

    private static Sprite GetArrowSprite()
    {
        if (arrowSprite != null) return arrowSprite;
        Texture2D tex = new Texture2D(16, 4, TextureFormat.RGBA32, false);
        Color[] px = new Color[64];
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 16; x++)
            {
                // Shaft + bright metallic tip + fletching tail
                if (x >= 12) px[y * 16 + x] = new Color(0.95f, 0.96f, 1f, (y == 1 || y == 2 || x < 14) ? 1f : 0f);
                else if (x <= 2) px[y * 16 + x] = new Color(0.92f, 0.35f, 0.25f, 1f);
                else px[y * 16 + x] = (y == 1 || y == 2) ? new Color(0.62f, 0.42f, 0.22f, 1f) : Color.clear;
            }
        }
        tex.SetPixels(px);
        tex.Apply();
        arrowSprite = Sprite.Create(tex, new Rect(0, 0, 16, 4), new Vector2(0.5f, 0.5f), 16f);
        return arrowSprite;
    }

    private static Sprite GetCannonSprite()
    {
        if (cannonSprite != null) return cannonSprite;
        cannonSprite = UITheme.CircleSprite;
        return cannonSprite;
    }
}
