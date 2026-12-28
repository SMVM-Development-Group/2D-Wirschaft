using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Rich, lightweight 2D Combat VFX engine powered by CC0 Kenney Particle Pack sprites
/// and custom projectile textures in Assets/Resources/VFX/.
/// Automatically respects Fog of War so unseen enemy fights never leak through fog!
/// </summary>
public class CombatVFX : MonoBehaviour
{
    private static readonly Dictionary<string, Sprite> spriteCache = new Dictionary<string, Sprite>();
    private static readonly Stack<VfxSpriteRunner> runnerPool = new Stack<VfxSpriteRunner>(128);
    private static Transform vfxRoot;
    private static int activeParticleCount;
    private const int MaxSimultaneousVfx = 240;
    private const int LowPriorityVfxCap = 190;

    private static Transform GetRoot()
    {
        if (vfxRoot == null)
        {
            GameObject go = new GameObject("CombatVFX_Root");
            vfxRoot = go.transform;
            runnerPool.Clear();
            activeParticleCount = 0;
        }
        return vfxRoot;
    }

    public static Sprite LoadVfxSprite(string fileNameWithoutExt)
    {
        if (string.IsNullOrEmpty(fileNameWithoutExt)) return null;
        if (spriteCache.TryGetValue(fileNameWithoutExt, out Sprite cached) && cached != null)
            return cached;

        string path = "VFX/" + fileNameWithoutExt;
        Texture2D tex = Resources.Load<Texture2D>(path);
        Sprite spr = null;
        if (tex != null)
        {
            int maxDim = Mathf.Max(tex.width, tex.height);
            // Large 512px Kenney particle textures use normalized world PPU (~320) instead of 100
            // (fixes 5.12x oversized VFX explosions!), while compact projectile sprites keep 100 PPU!
            float ppu = maxDim >= 256 ? (maxDim * 0.62f) : 100f;
            spr = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), ppu);
        }
        else
        {
            spr = Resources.Load<Sprite>(path);
        }

        if (spr != null) spriteCache[fileNameWithoutExt] = spr;
        return spr;
    }

    private static bool ShouldShowAt(Vector3 pos, bool highPriority = true)
    {
        int cap = highPriority ? MaxSimultaneousVfx : LowPriorityVfxCap;
        if (activeParticleCount >= cap) return false;
        return FogProjector.IsVisible(pos);
    }

    // ── Melee Slash & Thrust ─────────────────────────────────────────────────

    public static void SpawnMeleeSlash(Vector3 attackerPos, Vector3 targetPos, SoldierType type, bool isCounter, WeaponMod mod = WeaponMod.None)
    {
        IslesView.SpawnMeleeSlash3D(attackerPos, targetPos, type, isCounter, mod);
        Vector3 mid = Vector3.Lerp(attackerPos, targetPos, 0.62f);
        if (!ShouldShowAt(mid)) return;

        Vector2 dir = ((Vector2)(targetPos - attackerPos));
        float angle = dir.sqrMagnitude > 0.001f ? Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg : 0f;
        bool hasModCol = mod != WeaponMod.None;
        Color modCol = hasModCol ? WeaponUpgradeSystem.GetSpec(mod).accentColor : Color.white;

        if (type == SoldierType.Spear)
        {
            Color spearCol = hasModCol ? modCol : (isCounter ? new Color(1f, 0.88f, 0.35f, 0.95f) : new Color(0.95f, 0.96f, 1f, 0.9f));
            SpawnSpriteFx("trace_05", mid, angle - 90f,
                new Vector3(0.45f, 0.75f, 1f), new Vector3(0.65f, 1.35f, 1f),
                spearCol, 0.20f, 34, dir.normalized * 2.2f);
            SpawnSpriteFx("flare_01", targetPos, angle,
                Vector3.one * 0.25f, Vector3.one * 0.72f,
                hasModCol ? modCol : (isCounter ? new Color(1f, 0.82f, 0.25f, 0.95f) : new Color(1f, 0.95f, 0.8f, 0.85f)),
                0.18f, 35);
        }
        else if (type == SoldierType.Shield)
        {
            Color shCol = hasModCol ? modCol : new Color(0.55f, 0.88f, 1f, 0.88f);
            SpawnSpriteFx("circle_02", targetPos, angle,
                Vector3.one * 0.25f, Vector3.one * 1.10f,
                shCol, 0.24f, 34);
            SpawnSpriteFx("spark_01", targetPos, Random.Range(0f, 360f),
                Vector3.one * 0.3f, Vector3.one * 0.85f,
                hasModCol ? modCol : new Color(1f, 0.92f, 0.6f, 0.9f), 0.20f, 35);
        }
        else
        {
            int variant = Random.Range(0, 3);
            string slashName = variant == 0 ? "slash_01" : (variant == 1 ? "slash_02" : "slash_03");
            Color slashCol = hasModCol
                ? modCol
                : (isCounter ? new Color(1f, 0.78f, 0.22f, 0.98f) : new Color(0.96f, 0.92f, 0.82f, 0.94f));
            SpawnSpriteFx(slashName, mid, angle - 45f,
                Vector3.one * 0.45f, Vector3.one * (isCounter ? 1.38f : 1.12f),
                slashCol, 0.22f, 34, Vector2.zero, rotSpeed: 180f);
        }

        // Metallic impact sparks
        int sparkCount = isCounter ? 5 : 3;
        for (int i = 0; i < sparkCount; i++)
        {
            float spread = (angle + Random.Range(-70f, 70f)) * Mathf.Deg2Rad;
            Vector2 vel = new Vector2(Mathf.Cos(spread), Mathf.Sin(spread)) * Random.Range(2.2f, 4.8f);
            Color spCol = isCounter ? new Color(1f, 0.82f, 0.28f, 1f) : new Color(1f, 0.72f, 0.35f, 0.95f);
            SpawnSpriteFx("spark_04", targetPos, spread * Mathf.Rad2Deg,
                Vector3.one * 0.22f, Vector3.one * 0.42f, spCol, Random.Range(0.18f, 0.30f), 35, vel);
        }

        if (isCounter)
        {
            SpawnSpriteFx("circle_05", targetPos, 0f,
                Vector3.one * 0.25f, Vector3.one * 1.45f,
                new Color(1f, 0.82f, 0.25f, 0.85f), 0.28f, 33);
        }
    }

    // ── Shield Block Ripple ──────────────────────────────────────────────────

    public static void SpawnShieldBlock(Vector3 pos)
    {
        IslesView.SpawnShieldBlock3D(pos);
        if (!ShouldShowAt(pos)) return;
        SpawnSpriteFx("circle_02", pos, 0f,
            Vector3.one * 0.35f, Vector3.one * 1.15f,
            new Color(0.38f, 0.84f, 1f, 0.92f), 0.26f, 35);
        SpawnSpriteFx("magic_03", pos, Random.Range(0f, 360f),
            Vector3.one * 0.3f, Vector3.one * 0.9f,
            new Color(0.65f, 0.94f, 1f, 0.85f), 0.24f, 36, Vector2.zero, rotSpeed: 120f);
    }

    // ── Arrow & Firebolt Impact ──────────────────────────────────────────────

    public static void SpawnArrowImpact(Vector3 pos, bool isFireBolt, WeaponMod mod = WeaponMod.None)
    {
        IslesView.SpawnArrowImpact3D(pos, isFireBolt, mod);
        if (!ShouldShowAt(pos)) return;

        if (mod == WeaponMod.Bow_Poison)
        {
            SpawnSpriteFx("smoke_01", pos, Random.Range(0f, 360f),
                Vector3.one * 0.26f, Vector3.one * 0.95f,
                new Color(0.24f, 0.92f, 0.34f, 0.80f), 0.42f, 35, Vector2.up * 0.55f);
            SpawnSpriteFx("circle_02", pos, 0f,
                Vector3.one * 0.20f, Vector3.one * 0.88f,
                new Color(0.35f, 1f, 0.42f, 0.85f), 0.28f, 34);
            return;
        }
        if (mod == WeaponMod.Bow_Frost)
        {
            SpawnSpriteFx("circle_02", pos, 0f,
                Vector3.one * 0.22f, Vector3.one * 1.02f,
                new Color(0.45f, 0.92f, 1f, 0.90f), 0.30f, 35);
            SpawnSpriteFx("star_07", pos, Random.Range(0f, 360f),
                Vector3.one * 0.22f, Vector3.one * 0.72f,
                new Color(0.75f, 0.98f, 1f, 0.95f), 0.28f, 36, Vector2.zero, rotSpeed: 140f);
            return;
        }

        if (isFireBolt)
        {
            SpawnSpriteFx("fire_01", pos, Random.Range(0f, 360f),
                Vector3.one * 0.35f, Vector3.one * 1.15f,
                new Color(1f, 0.62f, 0.18f, 0.95f), 0.28f, 35);
            SpawnSpriteFx("smoke_01", pos, Random.Range(0f, 360f),
                Vector3.one * 0.3f, Vector3.one * 1.0f,
                new Color(0.35f, 0.32f, 0.30f, 0.6f), 0.42f, 33, Vector2.up * 0.9f);
            for (int i = 0; i < 4; i++)
            {
                float a = Random.Range(0f, 360f) * Mathf.Deg2Rad;
                Vector2 vel = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Random.Range(1.8f, 3.6f);
                SpawnSpriteFx("spark_06", pos, a * Mathf.Rad2Deg,
                    Vector3.one * 0.20f, Vector3.one * 0.36f,
                    new Color(1f, 0.78f, 0.25f, 1f), 0.26f, 36, vel);
            }
        }
        else
        {
            SpawnSpriteFx("spark_01", pos, Random.Range(0f, 360f),
                Vector3.one * 0.18f, Vector3.one * 0.60f,
                new Color(1f, 0.95f, 0.82f, 0.9f), 0.18f, 35);
            SpawnSpriteFx("dirt_02", pos, Random.Range(0f, 360f),
                Vector3.one * 0.2f, Vector3.one * 0.65f,
                new Color(0.75f, 0.68f, 0.56f, 0.65f), 0.26f, 33, Vector2.up * 0.5f);
        }
    }

    // ── Tower Firebolt Muzzle Flash ──────────────────────────────────────────

    public static void SpawnTowerMuzzleFlash(Vector3 towerPos, Vector3 targetPos)
    {
        IslesView.SpawnMuzzleFlash3D(towerPos, targetPos, false);
        if (!ShouldShowAt(towerPos)) return;
        Vector2 dir = ((Vector2)(targetPos - towerPos)).normalized;
        float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
        SpawnSpriteFx("muzzle_01", towerPos, angle - 90f,
            Vector3.one * 0.35f, Vector3.one * 0.95f,
            new Color(1f, 0.76f, 0.28f, 0.96f), 0.16f, 36);
        SpawnSpriteFx("spark_06", towerPos, Random.Range(0f, 360f),
            Vector3.one * 0.25f, Vector3.one * 0.65f,
            new Color(1f, 0.90f, 0.55f, 0.90f), 0.20f, 37, dir * 1.4f);
    }

    // ── Naval Cannon Muzzle Flash & Explosion ────────────────────────────────

    public static void SpawnCannonMuzzleFlash(Vector3 shipPos, Vector3 targetPos)
    {
        IslesView.SpawnMuzzleFlash3D(shipPos, targetPos, true);
        if (!ShouldShowAt(shipPos)) return;
        Vector2 dir = ((Vector2)(targetPos - shipPos)).normalized;
        float angle = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
        Vector3 muzzlePos = shipPos + new Vector3(dir.x, dir.y, 0f) * 0.55f;

        SpawnSpriteFx("muzzle_05", muzzlePos, angle - 90f,
            Vector3.one * 0.45f, Vector3.one * 1.15f,
            new Color(1f, 0.84f, 0.38f, 0.96f), 0.18f, 36);
        SpawnSpriteFx("smoke_04", muzzlePos, Random.Range(0f, 360f),
            Vector3.one * 0.35f, Vector3.one * 1.35f,
            new Color(0.75f, 0.76f, 0.80f, 0.65f), 0.55f, 34, dir * 1.4f, rotSpeed: 40f);
    }

    public static void SpawnCannonExplosion(Vector3 pos)
    {
        IslesView.SpawnCannonExplosion3D(pos);
        if (!ShouldShowAt(pos)) return;

        // Subtle camera shake for nearby cannon blasts
        if (Camera.main != null && Vector2.Distance(Camera.main.transform.position, pos) < 34f)
        {
            CameraController.Instance?.AddShake(0.24f, 0.18f);
        }

        // Scorch decal on land OR water plume on open sea!
        if (IslandManager.IsLand(pos))
        {
            SpawnSpriteFx("scorch_02", pos, Random.Range(0f, 360f),
                Vector3.one * 0.95f, Vector3.one * 1.25f,
                new Color(0.10f, 0.08f, 0.07f, 0.65f), 2.8f, 12);
        }
        else
        {
            SpawnWaterSplash(pos, 1.35f);
        }

        // Blinding core flash + shockwave ring
        SpawnSpriteFx("flare_01", pos, Random.Range(0f, 360f),
            Vector3.one * 0.45f, Vector3.one * 1.85f,
            new Color(1f, 0.95f, 0.72f, 0.98f), 0.22f, 38);
        SpawnSpriteFx("circle_05", pos, 0f,
            Vector3.one * 0.35f, Vector3.one * 2.50f,
            new Color(1f, 0.68f, 0.22f, 0.85f), 0.38f, 34);

        // Multi-layered fireball
        for (int i = 0; i < 3; i++)
        {
            Vector3 off = new Vector3(Random.Range(-0.35f, 0.35f), Random.Range(-0.35f, 0.35f), 0f);
            string fName = i == 0 ? "fire_01" : (i == 1 ? "fire_02" : "flame_01");
            SpawnSpriteFx(fName, pos + off, Random.Range(0f, 360f),
                Vector3.one * 0.45f, Vector3.one * Random.Range(1.45f, 2.05f),
                new Color(1f, Random.Range(0.45f, 0.75f), 0.15f, 0.95f),
                Random.Range(0.32f, 0.48f), 36, Vector2.up * 0.6f, rotSpeed: Random.Range(-90f, 90f));
        }

        // Billowing smoke clouds
        for (int i = 0; i < 4; i++)
        {
            float a = Random.Range(0f, 360f) * Mathf.Deg2Rad;
            Vector2 vel = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Random.Range(0.8f, 2.1f) + Vector2.up * 0.5f;
            SpawnSpriteFx(i % 2 == 0 ? "smoke_04" : "smoke_07", pos, Random.Range(0f, 360f),
                Vector3.one * 0.4f, Vector3.one * Random.Range(1.6f, 2.4f),
                new Color(0.28f, 0.28f, 0.32f, 0.72f), Random.Range(0.55f, 0.85f), 33, vel, rotSpeed: Random.Range(-60f, 60f));
        }

        // Flying embers & sparks
        for (int i = 0; i < 6; i++)
        {
            float a = Random.Range(0f, 360f) * Mathf.Deg2Rad;
            Vector2 vel = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Random.Range(3.0f, 6.2f);
            SpawnSpriteFx("spark_04", pos, a * Mathf.Rad2Deg,
                Vector3.one * 0.26f, Vector3.one * 0.45f,
                new Color(1f, 0.76f, 0.24f, 1f), Random.Range(0.25f, 0.42f), 37, vel);
        }
    }

    // ── Projectile Motion Trail Puff (Low-Priority Reserve Safe!) ────────────

    public static void SpawnTrailPuff(Vector3 pos, bool isCannon, bool isFireBolt, WeaponMod mod = WeaponMod.None)
    {
        if (!ShouldShowAt(pos, highPriority: false)) return;
        if (mod == WeaponMod.Bow_Poison)
        {
            SpawnSpriteFx("smoke_01", pos, Random.Range(0f, 360f),
                Vector3.one * 0.14f, Vector3.one * 0.36f,
                new Color(0.26f, 0.92f, 0.36f, 0.72f), 0.22f, 31, Vector2.up * 0.2f);
            return;
        }
        if (mod == WeaponMod.Bow_Frost)
        {
            SpawnSpriteFx("star_04", pos, Random.Range(0f, 360f),
                Vector3.one * 0.12f, Vector3.one * 0.28f,
                new Color(0.52f, 0.94f, 1f, 0.82f), 0.20f, 31);
            return;
        }
        if (isCannon)
        {
            SpawnSpriteFx("smoke_01", pos, Random.Range(0f, 360f),
                Vector3.one * 0.22f, Vector3.one * 0.65f,
                new Color(0.42f, 0.40f, 0.42f, 0.58f), 0.34f, 31, Vector2.up * 0.35f);
            SpawnSpriteFx("fire_02", pos, Random.Range(0f, 360f),
                Vector3.one * 0.16f, Vector3.one * 0.35f,
                new Color(1f, 0.62f, 0.20f, 0.75f), 0.16f, 32);
        }
        else if (isFireBolt)
        {
            SpawnSpriteFx("flame_01", pos, Random.Range(0f, 360f),
                Vector3.one * 0.18f, Vector3.one * 0.42f,
                new Color(1f, 0.68f, 0.22f, 0.82f), 0.20f, 31);
        }
        else
        {
            SpawnSpriteFx("spark_01", pos, Random.Range(0f, 360f),
                Vector3.one * 0.10f, Vector3.one * 0.22f,
                new Color(1f, 0.96f, 0.86f, 0.45f), 0.14f, 31);
        }
    }

    // ── Water Splash, Ship Bow Wake, Placement Burst & Damage Smoke ──────────

    public static void SpawnWaterSplash(Vector3 pos, float scale = 1f)
    {
        IslesView.SpawnWaterSplash3D(pos, scale);
        if (!ShouldShowAt(pos)) return;
        SpawnSpriteFx("circle_02", pos, 0f,
            Vector3.one * (0.28f * scale), Vector3.one * (1.45f * scale),
            new Color(0.76f, 0.93f, 1.00f, 0.82f), 0.48f, 25);
        for (int i = 0; i < 3; i++)
        {
            float a = Random.Range(0f, 360f) * Mathf.Deg2Rad;
            Vector2 vel = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Random.Range(0.7f, 1.8f) + Vector2.up * 0.5f;
            SpawnSpriteFx("smoke_01", pos, Random.Range(0f, 360f),
                Vector3.one * (0.22f * scale), Vector3.one * (0.72f * scale),
                new Color(0.86f, 0.96f, 1.00f, 0.72f), 0.42f, 26, vel);
        }
    }

    public static void SpawnShipWake(Vector3 pos, float rotZ, float scale = 1f)
    {
        if (!ShouldShowAt(pos, highPriority: false)) return;
        float rad = (rotZ + 90f) * Mathf.Deg2Rad;
        Vector2 back = new Vector2(-Mathf.Cos(rad), -Mathf.Sin(rad));
        Vector2 side = new Vector2(-back.y, back.x);
        Vector3 wakePos = pos + new Vector3(back.x, back.y, 0f) * (0.65f * scale);

        SpawnSpriteFx("trace_01", wakePos + new Vector3(side.x, side.y, 0f) * (0.22f * scale), rotZ - 16f,
            new Vector3(0.28f * scale, 0.45f * scale, 1f), new Vector3(0.55f * scale, 0.95f * scale, 1f),
            new Color(0.82f, 0.95f, 1.00f, 0.42f), 0.72f, 14, (back * 0.45f + side * 0.28f));
        SpawnSpriteFx("trace_01", wakePos - new Vector3(side.x, side.y, 0f) * (0.22f * scale), rotZ + 16f,
            new Vector3(0.28f * scale, 0.45f * scale, 1f), new Vector3(0.55f * scale, 0.95f * scale, 1f),
            new Color(0.82f, 0.95f, 1.00f, 0.42f), 0.72f, 14, (back * 0.45f - side * 0.28f));
    }

    public static void SpawnPlacementBurst(Vector3 pos, bool isWater)
    {
        IslesView.SpawnPlacementBurst3D(pos, isWater);
        if (!ShouldShowAt(pos)) return;
        if (isWater)
        {
            SpawnWaterSplash(pos, 0.92f);
            return;
        }
        SpawnSpriteFx("circle_02", pos, 0f,
            Vector3.one * 0.35f, Vector3.one * 1.45f,
            new Color(0.95f, 0.85f, 0.56f, 0.65f), 0.34f, 24);
        for (int i = 0; i < 4; i++)
        {
            float a = i * 90f * Mathf.Deg2Rad + Random.Range(-0.3f, 0.3f);
            Vector2 vel = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Random.Range(0.9f, 1.7f);
            SpawnSpriteFx("dirt_02", pos, Random.Range(0f, 360f),
                Vector3.one * 0.25f, Vector3.one * 0.72f,
                new Color(0.78f, 0.70f, 0.54f, 0.65f), 0.38f, 25, vel);
        }
    }

    public static void SpawnDamageSmoke(Vector3 pos, bool onFire)
    {
        IslesView.SpawnDamageSmoke3D(pos, onFire);
        if (!ShouldShowAt(pos, highPriority: false)) return;
        SpawnSpriteFx("smoke_07", pos, Random.Range(0f, 360f),
            Vector3.one * 0.26f, Vector3.one * 0.92f,
            new Color(0.20f, 0.20f, 0.22f, 0.62f), 0.95f, 32, new Vector2(Random.Range(-0.25f, 0.25f), 0.75f), rotSpeed: 35f);
        if (onFire)
        {
            SpawnSpriteFx("flame_01", pos, Random.Range(-15f, 15f),
                Vector3.one * 0.24f, Vector3.one * 0.58f,
                new Color(1.00f, 0.54f, 0.16f, 0.88f), 0.42f, 33, Vector2.up * 0.45f);
        }
    }

    // ── Unit Death & Building Damage / Collapse ──────────────────────────────

    public static void SpawnUnitDeathBurst(Vector3 pos, Color teamColor)
    {
        IslesView.SpawnUnitDeath3D(pos, teamColor);
        if (!ShouldShowAt(pos)) return;
        SpawnSpriteFx("smoke_07", pos, Random.Range(0f, 360f),
            Vector3.one * 0.35f, Vector3.one * 1.25f,
            new Color(0.32f, 0.34f, 0.38f, 0.72f), 0.55f, 33, Vector2.up * 0.6f);
        SpawnSpriteFx("circle_02", pos, 0f,
            Vector3.one * 0.25f, Vector3.one * 1.15f,
            new Color(teamColor.r, teamColor.g, teamColor.b, 0.75f), 0.36f, 34);
        for (int i = 0; i < 3; i++)
        {
            Vector2 vel = new Vector2(Random.Range(-1.2f, 1.2f), Random.Range(1.0f, 2.2f));
            SpawnSpriteFx("star_04", pos, Random.Range(0f, 360f),
                Vector3.one * 0.18f, Vector3.one * 0.36f,
                new Color(teamColor.r, teamColor.g, teamColor.b, 0.9f), 0.48f, 35, vel);
        }
    }

    public static void SpawnBuildingHitSparks(Vector3 pos, bool heavy = false)
    {
        IslesView.SpawnBuildingHit3D(pos, heavy);
        if (!ShouldShowAt(pos)) return;
        SpawnSpriteFx("dirt_02", pos, Random.Range(0f, 360f),
            Vector3.one * 0.28f, Vector3.one * (heavy ? 1.25f : 0.85f),
            new Color(0.68f, 0.58f, 0.46f, 0.75f), 0.32f, 34, Vector2.up * 0.6f);
        SpawnSpriteFx("spark_04", pos, Random.Range(0f, 360f),
            Vector3.one * 0.22f, Vector3.one * (heavy ? 0.85f : 0.55f),
            new Color(1f, 0.78f, 0.35f, 0.90f), 0.22f, 35);
    }

    public static void SpawnBuildingCollapse(Vector3 pos, float footprintSize)
    {
        IslesView.SpawnBuildingCollapse3D(pos, footprintSize);
        if (!ShouldShowAt(pos)) return;
        float scale = Mathf.Clamp(footprintSize * 0.7f, 1.0f, 2.4f);
        if (IslandManager.IsLand(pos))
        {
            SpawnSpriteFx("scorch_02", pos, Random.Range(0f, 360f),
                Vector3.one * (0.9f * scale), Vector3.one * (1.2f * scale),
                new Color(0.12f, 0.10f, 0.08f, 0.60f), 3.2f, 12);
        }
        SpawnSpriteFx("circle_05", pos, 0f,
            Vector3.one * 0.4f, Vector3.one * (scale * 1.6f),
            new Color(0.95f, 0.72f, 0.38f, 0.75f), 0.42f, 34);
        for (int i = 0; i < 5; i++)
        {
            float a = Random.Range(0f, 360f) * Mathf.Deg2Rad;
            Vector2 vel = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Random.Range(0.9f, 2.4f) + Vector2.up * 0.5f;
            SpawnSpriteFx(i % 2 == 0 ? "smoke_04" : "dirt_02", pos, Random.Range(0f, 360f),
                Vector3.one * (0.4f * scale), Vector3.one * (1.5f * scale),
                new Color(0.45f, 0.40f, 0.36f, 0.78f), Random.Range(0.55f, 0.90f), 35, vel, rotSpeed: Random.Range(-70f, 70f));
        }
        SpawnSpriteFx("fire_01", pos, Random.Range(0f, 360f),
            Vector3.one * 0.4f, Vector3.one * (1.2f * scale),
            new Color(1f, 0.58f, 0.18f, 0.88f), 0.38f, 36);
    }

    // ── Soldier Regeneration & Fruit-Boost Heal Sparkles ─────────────────────

    public static void SpawnHealSparkles(Vector3 pos, bool isFruitBoosted)
    {
        IslesView.SpawnHealSparkles3D(pos, isFruitBoosted);
        if (!ShouldShowAt(pos)) return;
        int count = isFruitBoosted ? 3 : 1;
        for (int i = 0; i < count; i++)
        {
            Vector3 off = new Vector3(Random.Range(-0.32f, 0.32f), Random.Range(-0.10f, 0.25f), 0f);
            Color col = isFruitBoosted
                ? (i == 0 ? new Color(1f, 0.42f, 0.72f, 0.95f) : new Color(0.42f, 1f, 0.58f, 0.95f))
                : new Color(0.42f, 0.96f, 0.58f, 0.82f);
            string spr = isFruitBoosted ? (i == 0 ? "star_07" : "magic_03") : "star_04";
            SpawnSpriteFx(spr, pos + off, Random.Range(0f, 360f),
                Vector3.one * 0.16f, Vector3.one * (isFruitBoosted ? 0.44f : 0.32f),
                col, Random.Range(0.48f, 0.72f), 34, new Vector2(Random.Range(-0.25f, 0.25f), Random.Range(0.9f, 1.6f)), rotSpeed: 80f);
        }
    }

    public static void SpawnStatusEffectTick(Vector3 pos, Color color, bool isRing = false)
    {
        IslesView.SpawnStatusEffect3D(pos, color, isRing);
        if (!ShouldShowAt(pos, highPriority: false)) return;
        if (isRing)
        {
            SpawnSpriteFx("circle_02", pos, 0f,
                Vector3.one * 0.18f, Vector3.one * 0.86f,
                color, 0.30f, 34);
        }
        else
        {
            Vector3 off = new Vector3(Random.Range(-0.22f, 0.22f), Random.Range(-0.08f, 0.18f), 0f);
            SpawnSpriteFx("spark_04", pos + off, Random.Range(0f, 360f),
                Vector3.one * 0.14f, Vector3.one * 0.34f,
                color, 0.38f, 34, new Vector2(Random.Range(-0.3f, 0.3f), Random.Range(0.7f, 1.3f)));
        }
    }

    // ── Core Pooled Animated Sprite Spawner ──────────────────────────────────

    private static void SpawnSpriteFx(
        string spriteName,
        Vector3 worldPos,
        float startAngleDeg,
        Vector3 startScale,
        Vector3 endScale,
        Color color,
        float duration,
        int sortingOrder,
        Vector2 velocity = default,
        float rotSpeed = 0f)
    {
        Sprite spr = LoadVfxSprite(spriteName);
        if (spr == null) spr = UITheme.CircleSprite;

        Transform root = GetRoot();
        VfxSpriteRunner runner = null;
        while (runnerPool.Count > 0 && runner == null)
        {
            runner = runnerPool.Pop();
        }

        SpriteRenderer sr;
        if (runner == null)
        {
            GameObject go = new GameObject("VFX_Pooled");
            go.transform.SetParent(root, false);
            sr = go.AddComponent<SpriteRenderer>();
            runner = go.AddComponent<VfxSpriteRunner>();
        }
        else
        {
            sr = runner.GetComponent<SpriteRenderer>();
            runner.gameObject.SetActive(true);
        }

        runner.transform.position = new Vector3(worldPos.x, worldPos.y, -0.38f);
        runner.transform.rotation = Quaternion.Euler(0f, 0f, startAngleDeg);
        runner.transform.localScale = startScale;

        sr.sprite = spr;
        sr.color = color;
        sr.sortingOrder = sortingOrder;

        runner.Configure(sr, startScale, endScale, color, duration, velocity, rotSpeed);
    }

    private sealed class VfxSpriteRunner : MonoBehaviour
    {
        private SpriteRenderer sr;
        private Vector3 startScale;
        private Vector3 endScale;
        private Color baseColor;
        private float duration;
        private float elapsed;
        private Vector2 velocity;
        private float rotSpeed;
        private bool countedActive;

        public void Configure(SpriteRenderer renderer, Vector3 s0, Vector3 s1, Color col, float dur, Vector2 vel, float rSpd)
        {
            sr = renderer;
            startScale = s0;
            endScale = s1;
            baseColor = col;
            duration = Mathf.Max(0.05f, dur);
            elapsed = 0f;
            velocity = vel;
            rotSpeed = rSpd;
            if (!countedActive)
            {
                countedActive = true;
                activeParticleCount++;
            }
        }

        private void OnDestroy()
        {
            if (countedActive)
            {
                countedActive = false;
                activeParticleCount = Mathf.Max(0, activeParticleCount - 1);
            }
        }

        private void ReturnToPool()
        {
            if (countedActive)
            {
                countedActive = false;
                activeParticleCount = Mathf.Max(0, activeParticleCount - 1);
            }
            if (runnerPool.Count < 160 && vfxRoot != null)
            {
                gameObject.SetActive(false);
                runnerPool.Push(this);
            }
            else
            {
                Destroy(gameObject);
            }
        }

        private void Update()
        {
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            float easeOut = 1f - (1f - t) * (1f - t);

            transform.localScale = Vector3.LerpUnclamped(startScale, endScale, easeOut);
            if (velocity.sqrMagnitude > 0.0001f)
            {
                float drag = 1f - t * 0.65f;
                transform.position += new Vector3(velocity.x * drag, velocity.y * drag, 0f) * Time.deltaTime;
            }
            if (Mathf.Abs(rotSpeed) > 0.01f)
            {
                transform.Rotate(0f, 0f, rotSpeed * Time.deltaTime);
            }

            if (sr != null)
            {
                Color c = baseColor;
                float fade = t < 0.35f ? 1f : Mathf.Clamp01(1f - (t - 0.35f) / 0.65f);
                c.a = baseColor.a * fade;
                sr.color = c;
            }

            if (t >= 1f)
            {
                ReturnToPool();
            }
        }
    }
}
