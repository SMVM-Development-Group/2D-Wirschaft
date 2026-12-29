using System;
using UnityEngine;

/// <summary>
/// Upgraded arced, target-tracking Arrow, Flaming Tower Bolt & Naval Cannonball projectile
/// with custom CC0 VFX sprites, live motion trails, muzzle flash, and juicy impact explosions!
/// </summary>
public class ArrowProjectile : MonoBehaviour
{
    private Vector3 startPos;
    private Vector3 targetPos;
    private Transform trackedTarget;
    private float duration;
    private float elapsed;
    private float arcHeight;
    private bool isCannonball;
    private bool isFireBolt;
    private WeaponMod weaponMod;
    private float trailTimer;
    private Action onImpact;
    private Action<Vector2> onAreaImpact;
    private SpriteRenderer mainSr;
    private SpriteRenderer shadowSr;
    private Transform shadowTrans;
    private Vector3 baseScale;

    public static void Spawn(Vector3 from, Vector3 to)
    {
        SpawnWithImpact(from, to, null, null, false, false);
    }

    public static void SpawnVisualOnly(Vector3 from, Vector3 to, bool isCannon = false, bool isFireBolt = false, WeaponMod mod = WeaponMod.None)
    {
        SpawnWithImpact(from, to, null, null, isCannon, isFireBolt, mod);
    }

    public static void SpawnWithImpact(
        Vector3 from,
        Vector3 to,
        Transform targetTransform,
        Action onImpactCallback,
        bool isCannon = false,
        bool isFireBolt = false,
        WeaponMod mod = WeaponMod.None,
        Action<Vector2> onAreaImpact = null)
    {
        // Hide visual if both ends are completely outside live sight, still execute gameplay impact!
        GameObject obj = new GameObject(isCannon ? "CannonballProjectile" : (isFireBolt ? "FireBoltProjectile" : "ArrowProjectile"));
        obj.transform.position = new Vector3(from.x, from.y, -0.36f);
        ArrowProjectile proj = obj.AddComponent<ArrowProjectile>();
        proj.onAreaImpact = onAreaImpact;
        proj.Initialize(from, to, targetTransform, onImpactCallback, isCannon, isFireBolt, mod);
    }

    private void Initialize(Vector3 from, Vector3 to, Transform targetTransform, Action onImpactCallback, bool isCannon, bool fireBolt, WeaponMod mod)
    {
        startPos = new Vector3(from.x, from.y, -0.36f);
        targetPos = new Vector3(to.x, to.y, -0.36f);
        trackedTarget = targetTransform;
        onImpact = onImpactCallback;
        isCannonball = isCannon;
        isFireBolt = fireBolt || WeaponUpgradeSystem.IsFireMod(mod);
        weaponMod = mod;

        float dist = Vector2.Distance(startPos, targetPos);
        float speed = isCannon ? 14.5f : (isFireBolt ? 19f : 21f);
        duration = Mathf.Clamp(dist / speed, 0.08f, 1.35f);
        arcHeight = Mathf.Clamp(dist * (isCannon ? 0.18f : 0.11f), 0.15f, 2.4f);

        mainSr = gameObject.AddComponent<SpriteRenderer>();
        mainSr.sortingOrder = 35;

        if (isCannon)
        {
            Sprite spr = CombatVFX.LoadVfxSprite("cannonball_proj");
            mainSr.sprite = spr != null ? spr : UITheme.CircleSprite;
            mainSr.color = Color.white;
            baseScale = new Vector3(0.55f, 0.55f, 1f);
            CombatVFX.SpawnCannonMuzzleFlash(from, to);
        }
        else if (isFireBolt)
        {
            Sprite spr = CombatVFX.LoadVfxSprite("firebolt_proj");
            mainSr.sprite = spr != null ? spr : UITheme.CircleSprite;
            mainSr.color = Color.white;
            baseScale = new Vector3(1.15f, 1.15f, 1f);
        }
        else
        {
            Sprite spr = CombatVFX.LoadVfxSprite("arrow_proj");
            mainSr.sprite = spr != null ? spr : UITheme.CircleSprite;
            mainSr.color = weaponMod == WeaponMod.Bow_Poison
                ? new Color(0.35f, 1f, 0.45f, 1f)
                : (weaponMod == WeaponMod.Bow_Frost ? new Color(0.45f, 0.92f, 1f, 1f) : Color.white);
            baseScale = new Vector3(1.05f, 1.05f, 1f);
        }
        transform.localScale = baseScale;

        // Ground shadow follows linear path beneath the arced projectile!
        GameObject shadowGO = new GameObject("ProjShadow");
        shadowTrans = shadowGO.transform;
        shadowTrans.position = new Vector3(startPos.x, startPos.y, -0.20f);
        shadowTrans.localScale = isCannon ? new Vector3(0.45f, 0.24f, 1f) : new Vector3(0.32f, 0.14f, 1f);
        shadowSr = shadowGO.AddComponent<SpriteRenderer>();
        shadowSr.sprite = UITheme.CircleSprite;
        shadowSr.color = new Color(0.02f, 0.03f, 0.05f, 0.38f);
        shadowSr.sortingOrder = 19;

        // Respect Fog of War immediately on spawn
        bool visible = FogProjector.IsVisible(startPos);
        mainSr.enabled = visible;
        shadowSr.enabled = visible;

        // Initial orientation toward target
        Vector2 initDir = (Vector2)(targetPos - startPos);
        if (initDir.sqrMagnitude > 0.001f)
        {
            transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(initDir.y, initDir.x) * Mathf.Rad2Deg);
        }
    }

    private void OnDestroy()
    {
        if (shadowTrans != null) Destroy(shadowTrans.gameObject);
    }

    private void Update()
    {
        if (trackedTarget != null && trackedTarget.gameObject.activeInHierarchy)
        {
            targetPos = new Vector3(trackedTarget.position.x, trackedTarget.position.y, -0.36f);
        }

        elapsed += Time.deltaTime;
        float t = Mathf.Clamp01(elapsed / duration);

        Vector3 linear = Vector3.Lerp(startPos, targetPos, t);
        float arc = 4f * arcHeight * t * (1f - t);
        float horizDist = Mathf.Max(0.25f, Vector2.Distance(startPos, targetPos));
        float dArcDt = 4f * arcHeight * (1f - 2f * t);
        float pitchDeg = Mathf.Atan2(dArcDt, horizDist) * Mathf.Rad2Deg;
        IslesView.Projectile(linear, targetPos - startPos, arc, isCannonball, isFireBolt, pitchDeg, weaponMod);
        Vector3 nextPos = new Vector3(linear.x, linear.y + arc, -0.36f);

        Vector3 dir = nextPos - transform.position;
        if (!isCannonball && dir.sqrMagnitude > 0.0001f)
        {
            float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
            transform.rotation = Quaternion.Euler(0f, 0f, angle);
        }
        else if (isCannonball)
        {
            transform.Rotate(0f, 0f, 360f * Time.deltaTime);
        }

        transform.position = nextPos;
        // Subtle 2.5D height swell at arc apex
        transform.localScale = baseScale * (1f + arc * 0.12f);

        bool visible = FogProjector.IsVisible(linear);
        if (mainSr != null && mainSr.enabled != visible) mainSr.enabled = visible;
        if (shadowTrans != null)
        {
            shadowTrans.position = new Vector3(linear.x, linear.y, -0.20f);
            if (shadowSr != null && shadowSr.enabled != visible) shadowSr.enabled = visible;
        }

        // Live motion trail puffs!
        trailTimer -= Time.deltaTime;
        if (trailTimer <= 0f)
        {
            trailTimer = isCannonball ? 0.045f : (isFireBolt ? 0.055f : 0.08f);
            if (visible)
            {
                CombatVFX.SpawnTrailPuff(nextPos, isCannonball, isFireBolt, weaponMod);
                IslesView.SpawnTrailPuff3D(linear, arc, isCannonball, isFireBolt, weaponMod);
            }
        }

        if (t >= 1f)
        {
            if (isCannonball)
                CombatVFX.SpawnCannonExplosion(targetPos);
            else if (!IslandManager.IsLand(targetPos))
                CombatVFX.SpawnWaterSplash(targetPos, 0.72f);
            else
                CombatVFX.SpawnArrowImpact(targetPos, isFireBolt, weaponMod);

            onImpact?.Invoke();
            onAreaImpact?.Invoke(targetPos);
            Destroy(gameObject);
        }
    }
}
