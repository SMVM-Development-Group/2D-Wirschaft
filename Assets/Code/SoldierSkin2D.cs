using UnityEngine;

/// <summary>
/// Procedural Ink-Outlined 2D War-Gear & Elemental Skin Evolution for Soldiers (Stufe I -> II -> III).
/// Matches the hand-drawn dark-ink cartoon art style of the 2D unit sprites and dynamically adapts to
/// all 4 directional facings (Down, Up, Left, Right), walking flutter, attack surges, death fades,
/// and per-soldier shader armor darkening + elemental silhouette rim glow!
/// </summary>
public class SoldierSkin2D : MonoBehaviour
{
    private static readonly int ArmorTintId = Shader.PropertyToID("_ArmorTint");
    private static readonly int RimGlowId   = Shader.PropertyToID("_RimGlow");

    // Shared procedural ink-outlined sprites (built once on demand)
    private static Sprite sprHorn;
    private static Sprite sprCrest;
    private static Sprite sprCrown;
    private static Sprite sprPauldron;
    private static Sprite sprCape;
    private static Sprite sprEyesFront;
    private static Sprite sprEyeSide;
    private static Sprite sprWeaponFlare;
    private static Sprite sprRuneRing;
    private static Sprite sprShard;

    private SpriteRenderer bodyRenderer;
    private MaterialPropertyBlock propBlock;

    private SoldierType soldierType;
    private WeaponMod mod = WeaponMod.None;
    private int tier = 1;
    private Color armorCol, trimCol, secCol;
    private bool isAggressiveHorn;
    private bool isRangerCrown;
    private bool activeSkin;

    // 2D Gear Renderers (all parented under UnitBody so they inherit walk bob, lunge, spin & slam!)
    private Transform gearRoot;
    private SpriteRenderer capeSR;
    private SpriteRenderer pauldronLSR;
    private SpriteRenderer pauldronRSR;
    private SpriteRenderer eyesSR;
    private SpriteRenderer helmCenterSR;
    private SpriteRenderer hornLSR;
    private SpriteRenderer hornRSR;
    private SpriteRenderer weaponFlareSR;
    private SpriteRenderer[] shardSRs;

    public static Sprite GetRuneRingSprite()
    {
        EnsureSprites();
        return sprRuneRing;
    }

    public void Initialize(SpriteRenderer targetBodyRenderer)
    {
        bodyRenderer = targetBodyRenderer;
        propBlock = new MaterialPropertyBlock();
        EnsureSprites();
        EnsureHierarchy();
    }

    public void Configure(SoldierType type, WeaponMod newMod, int newTier)
    {
        soldierType = type;
        mod = newMod;
        tier = Mathf.Clamp(newTier, 1, WeaponUpgradeSystem.MaxTier);
        EnsureSprites();
        EnsureHierarchy();

        activeSkin = mod != WeaponMod.None;
        if (gearRoot != null) gearRoot.gameObject.SetActive(activeSkin);

        if (!activeSkin)
        {
            ClearShaderOverlay();
            return;
        }

        WeaponUpgradeSystem.GetSkinAndAuraPalette(mod, out armorCol, out trimCol, out secCol);
        isAggressiveHorn = mod == WeaponMod.Sword_Flame || mod == WeaponMod.Sword_Bleed
                        || mod == WeaponMod.Spear_Halberd || mod == WeaponMod.Shield_Thorns
                        || mod == WeaponMod.Bow_Fire;
        isRangerCrown = mod == WeaponMod.Bow_Frost || mod == WeaponMod.Bow_Poison;

        // Tier-scaled forged metal & glowing elemental colors
        Color forgedSteel = Color.Lerp(armorCol, new Color(0.14f, 0.14f, 0.18f, 1f), 0.32f);
        Color vibrantTrim = Color.Lerp(trimCol, Color.white, tier >= 3 ? 0.22f : 0.08f);
        Color capeTint    = Color.Lerp(armorCol, trimCol, tier >= 3 ? 0.55f : 0.35f);

        // 1. Fierce Glowing War-Eyes (Stufe I+)
        if (eyesSR != null)
        {
            eyesSR.gameObject.SetActive(true);
            eyesSR.color = Color.Lerp(trimCol, secCol, 0.35f);
        }

        // 2. Weapon Elemental Flare (Stufe I+, scales dramatically with tier!)
        if (weaponFlareSR != null)
        {
            weaponFlareSR.gameObject.SetActive(true);
            weaponFlareSR.color = new Color(vibrantTrim.r, vibrantTrim.g, vibrantTrim.b, tier == 1 ? 0.68f : (tier == 2 ? 0.84f : 0.96f));
        }

        // 3. Headgear (Stufe I: subtle war-crown/mini horns; Stufe II: bold horns/crest; Stufe III: massive champion horns/crest + glow!)
        if (hornLSR != null && hornRSR != null && helmCenterSR != null)
        {
            bool showHorns = isAggressiveHorn;
            bool showCrown = isRangerCrown;
            bool showCrest = !showHorns && !showCrown;

            hornLSR.gameObject.SetActive(showHorns);
            hornRSR.gameObject.SetActive(showHorns);
            if (showHorns)
            {
                Color hornCol = tier >= 3 ? Color.Lerp(trimCol, secCol, 0.45f) : Color.Lerp(forgedSteel, trimCol, tier == 2 ? 0.60f : 0.35f);
                hornLSR.color = hornCol;
                hornRSR.color = hornCol;
            }

            helmCenterSR.gameObject.SetActive(showCrest || showCrown);
            if (showCrest)
            {
                helmCenterSR.sprite = sprCrest;
                helmCenterSR.color = Color.Lerp(trimCol, secCol, tier >= 3 ? 0.38f : 0.15f);
            }
            else if (showCrown)
            {
                helmCenterSR.sprite = sprCrown;
                helmCenterSR.color = Color.Lerp(trimCol, secCol, tier >= 3 ? 0.50f : 0.22f);
            }
        }

        // 4. Spiked Armored Pauldrons (Stufe II+)
        bool showPauldrons = tier >= 2;
        if (pauldronLSR != null && pauldronRSR != null)
        {
            pauldronLSR.gameObject.SetActive(showPauldrons);
            pauldronRSR.gameObject.SetActive(showPauldrons);
            Color paulCol = tier >= 3 ? Color.Lerp(forgedSteel, trimCol, 0.52f) : Color.Lerp(forgedSteel, trimCol, 0.30f);
            pauldronLSR.color = paulCol;
            pauldronRSR.color = paulCol;
        }

        // 5. Flowing Jagged War-Cape (Stufe II+)
        if (capeSR != null)
        {
            capeSR.gameObject.SetActive(tier >= 2);
            capeSR.color = capeTint;
        }

        // 6. Orbiting Elemental Champion Shards (Stufe III!)
        if (shardSRs != null)
        {
            for (int i = 0; i < shardSRs.Length; i++)
            {
                if (shardSRs[i] == null) continue;
                shardSRs[i].gameObject.SetActive(tier >= 3);
                shardSRs[i].color = Color.Lerp(trimCol, secCol, i % 2 == 0 ? 0.2f : 0.75f);
            }
        }

        ApplyShaderOverlay(0f, 1f);
    }

    public void SetVisible(bool visible)
    {
        if (gearRoot != null) gearRoot.gameObject.SetActive(visible && activeSkin);
        if (!visible) ClearShaderOverlay();
    }

    public void UpdateVisual(string facing, bool attacking, float attackNorm, bool walking, float walkPhase, float alphaFade = 1f)
    {
        if (!activeSkin || gearRoot == null) return;
        bool bodyVisible = bodyRenderer == null || (bodyRenderer.enabled && bodyRenderer.gameObject.activeInHierarchy);
        if (!bodyVisible || alphaFade <= 0.01f)
        {
            if (gearRoot.gameObject.activeSelf) gearRoot.gameObject.SetActive(false);
            if (alphaFade <= 0.01f) ClearShaderOverlay();
            return;
        }
        if (!gearRoot.gameObject.activeSelf) gearRoot.gameObject.SetActive(true);

        float time = Time.time;
        float tierScale = tier == 1 ? 0.82f : (tier == 2 ? 1.00f : 1.18f);
        float pulse = 0.5f + 0.5f * Mathf.Sin(time * (3.6f + tier * 1.2f) + walkPhase);
        float breathY = Mathf.Sin(time * 4.5f + walkPhase) * 0.008f;

        bool isDown  = facing == "Down" || string.IsNullOrEmpty(facing);
        bool isUp    = facing == "Up";
        bool isRight = facing == "Right";
        bool isLeft  = facing == "Left";

        // ── 1. Fierce Glowing War-Eyes ───────────────────────────────────────
        if (eyesSR != null)
        {
            bool showEyes = !isUp;
            eyesSR.enabled = showEyes;
            if (showEyes)
            {
                eyesSR.sprite = isDown ? sprEyesFront : sprEyeSide;
                eyesSR.flipX = isLeft;
                eyesSR.sortingOrder = 24;
                if (isDown)
                {
                    eyesSR.transform.localPosition = new Vector3(0f, 0.025f + breathY, 0f);
                    eyesSR.transform.localScale = new Vector3(0.24f, 0.14f, 1f);
                }
                else
                {
                    float sx = isRight ? 0.085f : -0.085f;
                    eyesSR.transform.localPosition = new Vector3(sx, 0.032f + breathY, 0f);
                    eyesSR.transform.localScale = new Vector3(0.14f, 0.13f, 1f);
                }
                Color ec = Color.Lerp(trimCol, Color.white, 0.25f + pulse * 0.35f + (attacking ? 0.25f : 0f));
                ec.a = alphaFade * (tier == 1 ? 0.88f : 1.0f);
                eyesSR.color = ec;
            }
        }

        // ── 2. Curved War-Horns / Spartan Crest / Elemental Crown ────────────
        if (hornLSR != null && hornRSR != null && hornLSR.gameObject.activeSelf)
        {
            float hs = 0.24f * tierScale;
            if (isDown || isUp)
            {
                int ord = isUp ? 22 : 23;
                hornLSR.sortingOrder = ord;
                hornRSR.sortingOrder = ord;
                hornLSR.flipX = true;
                hornRSR.flipX = false;
                hornLSR.transform.localPosition = new Vector3(-0.18f, 0.20f + breathY, 0f);
                hornRSR.transform.localPosition = new Vector3( 0.18f, 0.20f + breathY, 0f);
                hornLSR.transform.localRotation = Quaternion.Euler(0f, 0f,  10f);
                hornRSR.transform.localRotation = Quaternion.Euler(0f, 0f, -10f);
                hornLSR.transform.localScale = new Vector3(hs, hs, 1f);
                hornRSR.transform.localScale = new Vector3(hs, hs, 1f);
                hornLSR.enabled = true;
                hornRSR.enabled = true;
            }
            else
            {
                // Side view: back horn slightly behind helmet, front horn protruding fiercely forward/up
                float dir = isRight ? 1f : -1f;
                hornLSR.sortingOrder = 20;
                hornRSR.sortingOrder = 23;
                hornLSR.flipX = isLeft;
                hornRSR.flipX = isLeft;
                hornLSR.transform.localPosition = new Vector3(-0.02f * dir, 0.23f + breathY, 0f);
                hornRSR.transform.localPosition = new Vector3( 0.04f * dir, 0.21f + breathY, 0f);
                hornLSR.transform.localRotation = Quaternion.Euler(0f, 0f, -dir * 8f);
                hornRSR.transform.localRotation = Quaternion.Euler(0f, 0f, -dir * 22f);
                hornLSR.transform.localScale = new Vector3(hs * 0.85f, hs * 0.85f, 1f);
                hornRSR.transform.localScale = new Vector3(hs * 1.05f, hs * 1.05f, 1f);
                hornLSR.enabled = true;
                hornRSR.enabled = true;
            }
            ApplyAlpha(hornLSR, alphaFade);
            ApplyAlpha(hornRSR, alphaFade);
        }

        if (helmCenterSR != null && helmCenterSR.gameObject.activeSelf)
        {
            float cs = (isRangerCrown ? 0.34f : 0.28f) * tierScale;
            helmCenterSR.sortingOrder = 23;
            helmCenterSR.flipX = isLeft;
            if (isDown || isUp)
            {
                helmCenterSR.transform.localPosition = new Vector3(0f, (isRangerCrown ? 0.25f : 0.29f) + breathY, 0f);
                helmCenterSR.transform.localScale = new Vector3(cs, cs, 1f);
                helmCenterSR.transform.localRotation = Quaternion.identity;
            }
            else
            {
                float dir = isRight ? 1f : -1f;
                helmCenterSR.transform.localPosition = new Vector3(-0.03f * dir, 0.28f + breathY, 0f);
                helmCenterSR.transform.localScale = new Vector3(cs * 1.12f, cs * 0.96f, 1f);
                helmCenterSR.transform.localRotation = Quaternion.Euler(0f, 0f, -dir * 6f);
            }
            ApplyAlpha(helmCenterSR, alphaFade);
        }

        // ── 3. Spiked Armored Pauldrons (Stufe II+) ──────────────────────────
        if (pauldronLSR != null && pauldronRSR != null && pauldronLSR.gameObject.activeSelf)
        {
            float ps = (tier >= 3 ? 0.23f : 0.19f);
            if (isDown || isUp)
            {
                pauldronLSR.enabled = true;
                pauldronRSR.enabled = true;
                int ord = isUp ? 22 : 22;
                pauldronLSR.sortingOrder = ord;
                pauldronRSR.sortingOrder = ord;
                pauldronLSR.flipX = true;
                pauldronRSR.flipX = false;
                pauldronLSR.transform.localPosition = new Vector3(-0.20f, -0.04f + breathY, 0f);
                pauldronRSR.transform.localPosition = new Vector3( 0.20f, -0.04f + breathY, 0f);
                pauldronLSR.transform.localScale = new Vector3(ps, ps, 1f);
                pauldronRSR.transform.localScale = new Vector3(ps, ps, 1f);
            }
            else
            {
                float dir = isRight ? 1f : -1f;
                pauldronLSR.enabled = true;
                pauldronRSR.enabled = false;
                pauldronLSR.sortingOrder = 23;
                pauldronLSR.flipX = isRight;
                pauldronLSR.transform.localPosition = new Vector3(-0.05f * dir, -0.04f + breathY, 0f);
                pauldronLSR.transform.localScale = new Vector3(ps * 1.06f, ps * 1.06f, 1f);
            }
            ApplyAlpha(pauldronLSR, alphaFade);
            ApplyAlpha(pauldronRSR, alphaFade);
        }

        // ── 4. Flowing Jagged War-Cape (Stufe II+) ───────────────────────────
        if (capeSR != null && capeSR.gameObject.activeSelf)
        {
            float sway = Mathf.Sin(time * (walking ? 9.5f : 3.4f) + walkPhase) * (walking ? 7.5f : 2.5f);
            float cw = tier >= 3 ? 0.56f : 0.48f;
            float ch = tier >= 3 ? 0.48f : 0.42f;
            if (isDown)
            {
                capeSR.sortingOrder = 20;
                capeSR.flipX = false;
                capeSR.transform.localPosition = new Vector3(0f, -0.10f, 0f);
                capeSR.transform.localRotation = Quaternion.Euler(0f, 0f, sway * 0.55f);
                capeSR.transform.localScale = new Vector3(cw, ch, 1f);
            }
            else if (isUp)
            {
                capeSR.sortingOrder = 22;
                capeSR.flipX = false;
                capeSR.transform.localPosition = new Vector3(0f, -0.11f, 0f);
                capeSR.transform.localRotation = Quaternion.Euler(0f, 0f, sway * 0.65f);
                capeSR.transform.localScale = new Vector3(cw * 0.96f, ch * 0.96f, 1f);
            }
            else
            {
                float dir = isRight ? 1f : -1f;
                capeSR.sortingOrder = 20;
                capeSR.flipX = isLeft;
                capeSR.transform.localPosition = new Vector3(-0.15f * dir, -0.10f, 0f);
                capeSR.transform.localRotation = Quaternion.Euler(0f, 0f, -dir * (16f + sway));
                capeSR.transform.localScale = new Vector3(cw * 0.72f, ch * 0.95f, 1f);
            }
            ApplyAlpha(capeSR, alphaFade);
        }

        // ── 5. Elemental Weapon Enchantment Flare (Stufe I+, surges on attack!)
        if (weaponFlareSR != null && weaponFlareSR.gameObject.activeSelf)
        {
            Vector2 wPos = GetWeaponAnchor2D(soldierType, facing);
            float atkBoost = attacking ? (1f + Mathf.Sin(attackNorm * Mathf.PI) * 0.75f) : 1f;
            float fSize = (0.20f + tier * 0.06f) * (0.90f + pulse * 0.22f) * atkBoost;
            weaponFlareSR.sortingOrder = isUp && soldierType != SoldierType.Spear ? 20 : 24;
            weaponFlareSR.transform.localPosition = new Vector3(wPos.x, wPos.y + breathY, 0f);
            weaponFlareSR.transform.localScale = new Vector3(fSize, fSize * 1.15f, 1f);
            weaponFlareSR.transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(time * 7f + walkPhase) * 18f);
            Color fc = Color.Lerp(trimCol, secCol, pulse * 0.55f);
            fc.a = alphaFade * Mathf.Clamp01((tier == 1 ? 0.62f : (tier == 2 ? 0.78f : 0.92f)) * (attacking ? 1.25f : 1f));
            weaponFlareSR.color = fc;
        }

        // ── 6. Stufe-III Orbiting Elemental Champion Shards ──────────────────
        if (shardSRs != null && tier >= 3)
        {
            for (int i = 0; i < shardSRs.Length; i++)
            {
                SpriteRenderer s = shardSRs[i];
                if (s == null || !s.gameObject.activeSelf) continue;
                float a = time * 2.9f + walkPhase + i * (Mathf.PI * 2f / shardSRs.Length);
                float ox = Mathf.Cos(a) * 0.36f;
                float oy = Mathf.Sin(a) * 0.14f + 0.06f + Mathf.Sin(time * 5.2f + i * 2.1f) * 0.03f;
                s.transform.localPosition = new Vector3(ox, oy, 0f);
                s.transform.localRotation = Quaternion.Euler(0f, 0f, time * 140f + i * 120f);
                float sc = 0.11f + 0.025f * Mathf.Sin(time * 6f + i);
                s.transform.localScale = new Vector3(sc, sc * 1.25f, 1f);
                s.sortingOrder = Mathf.Sin(a) > 0f ? 20 : 25;
                ApplyAlpha(s, alphaFade * 0.92f);
            }
        }

        // ── 7. Per-Soldier Shader Armor Hardening + Elemental Silhouette Rim ─
        ApplyShaderOverlay(pulse, alphaFade);
    }

    private void ApplyShaderOverlay(float pulse, float alphaFade)
    {
        if (bodyRenderer == null || propBlock == null) return;
        bodyRenderer.GetPropertyBlock(propBlock);

        // Hardened dark war-steel armor tint + pulsing elemental rim glow scaled by Stufe I -> II -> III
        float armorStrength = (tier == 1 ? 0.24f : (tier == 2 ? 0.40f : 0.54f)) * alphaFade;
        float rimStrength   = ((tier == 1 ? 0.45f : (tier == 2 ? 0.74f : 1.00f)) * (0.78f + pulse * 0.22f)) * alphaFade;

        Color darkArmor = Color.Lerp(armorCol, trimCol, 0.22f);
        Color glowCol   = Color.Lerp(trimCol, secCol, 0.30f);

        propBlock.SetColor(ArmorTintId, new Color(darkArmor.r, darkArmor.g, darkArmor.b, armorStrength));
        propBlock.SetColor(RimGlowId,   new Color(glowCol.r, glowCol.g, glowCol.b, rimStrength));
        bodyRenderer.SetPropertyBlock(propBlock);
    }

    private void ClearShaderOverlay()
    {
        if (bodyRenderer == null || propBlock == null) return;
        bodyRenderer.GetPropertyBlock(propBlock);
        propBlock.SetColor(ArmorTintId, Color.clear);
        propBlock.SetColor(RimGlowId, Color.clear);
        bodyRenderer.SetPropertyBlock(propBlock);
    }

    private static void ApplyAlpha(SpriteRenderer sr, float a)
    {
        if (sr == null) return;
        Color c = sr.color;
        c.a = a;
        sr.color = c;
    }

    private static Vector2 GetWeaponAnchor2D(SoldierType type, string facing)
    {
        switch (type)
        {
            case SoldierType.Spear:
                if (facing == "Right") return new Vector2( 0.28f,  0.07f);
                if (facing == "Left")  return new Vector2(-0.28f,  0.07f);
                if (facing == "Up")    return new Vector2( 0.25f,  0.17f);
                return new Vector2(-0.27f, 0.14f);

            case SoldierType.Sword:
                if (facing == "Right") return new Vector2( 0.25f,  0.02f);
                if (facing == "Left")  return new Vector2(-0.25f,  0.02f);
                if (facing == "Up")    return new Vector2( 0.24f,  0.05f);
                return new Vector2(-0.26f, 0.02f);

            case SoldierType.Shield:
                if (facing == "Right") return new Vector2( 0.19f, -0.10f);
                if (facing == "Left")  return new Vector2(-0.19f, -0.10f);
                if (facing == "Up")    return new Vector2( 0.00f, -0.13f);
                return new Vector2(0.00f, -0.18f);

            case SoldierType.Bow:
                if (facing == "Right") return new Vector2( 0.22f, -0.05f);
                if (facing == "Left")  return new Vector2(-0.22f, -0.05f);
                if (facing == "Up")    return new Vector2( 0.00f,  0.06f);
                return new Vector2(0.00f, -0.19f);

            default:
                return new Vector2(-0.22f, 0.02f);
        }
    }

    private void EnsureHierarchy()
    {
        if (gearRoot != null) return;

        GameObject rootGO = new GameObject("SkinGear2D");
        rootGO.transform.SetParent(transform, false);
        gearRoot = rootGO.transform;

        capeSR        = CreateGearSR("Cape2D", sprCape, 20);
        pauldronLSR   = CreateGearSR("PauldronL2D", sprPauldron, 22);
        pauldronRSR   = CreateGearSR("PauldronR2D", sprPauldron, 22);
        hornLSR       = CreateGearSR("HornL2D", sprHorn, 23);
        hornRSR       = CreateGearSR("HornR2D", sprHorn, 23);
        helmCenterSR  = CreateGearSR("HelmCrest2D", sprCrest, 23);
        eyesSR        = CreateGearSR("Eyes2D", sprEyesFront, 24);
        weaponFlareSR = CreateGearSR("WeaponFlare2D", sprWeaponFlare, 24);

        shardSRs = new SpriteRenderer[3];
        for (int i = 0; i < shardSRs.Length; i++)
        {
            shardSRs[i] = CreateGearSR("Shard2D_" + i, sprShard, 25);
            shardSRs[i].gameObject.SetActive(false);
        }

        gearRoot.gameObject.SetActive(false);
    }

    private SpriteRenderer CreateGearSR(string goName, Sprite spr, int sortOrder)
    {
        GameObject go = new GameObject(goName);
        go.transform.SetParent(gearRoot, false);
        SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = spr;
        sr.sortingOrder = sortOrder;
        return sr;
    }

    // ── Procedural Cartoon-Inked 2D Gear Sprite Generators ───────────────────

    private static void EnsureSprites()
    {
        if (sprHorn != null) return;
        sprHorn        = BuildHornSprite();
        sprCrest       = BuildCrestSprite();
        sprCrown       = BuildCrownSprite();
        sprPauldron    = BuildPauldronSprite();
        sprCape        = BuildCapeSprite();
        sprEyesFront   = BuildEyesSprite(front: true);
        sprEyeSide     = BuildEyesSprite(front: false);
        sprWeaponFlare = BuildWeaponFlareSprite();
        sprRuneRing    = BuildRuneRingSprite();
        sprShard       = BuildShardSprite();
    }

    private static Sprite FinalizeInkedSprite(Color[] pixels, int size, string name, bool addOutline = true)
    {
        Color ink = new Color(0.10f, 0.08f, 0.10f, 1f);
        if (addOutline)
        {
            Color[] outPx = (Color[])pixels.Clone();
            int r = Mathf.Max(2, size / 24);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                if (pixels[y * size + x].a > 0.35f) continue;
                float bestA = 0f;
                for (int dy = -r; dy <= r; dy++)
                {
                    int ny = y + dy;
                    if (ny < 0 || ny >= size) continue;
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (dx * dx + dy * dy > r * r) continue;
                        int nx = x + dx;
                        if (nx < 0 || nx >= size) continue;
                        float a = pixels[ny * size + nx].a;
                        if (a > bestA) bestA = a;
                    }
                }
                if (bestA > 0.4f) outPx[y * size + x] = new Color(ink.r, ink.g, ink.b, bestA);
            }
            pixels = outPx;
        }

        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            name = name,
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Clamp
        };
        tex.SetPixels(pixels);
        tex.Apply(false, true);
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
    }

    private static Sprite BuildHornSprite()
    {
        const int sz = 96;
        Color[] px = new Color[sz * sz];
        // Sweeping curved Viking/Demon war horn curving right (+x) and sharply upward (+y)
        for (int y = 0; y < sz; y++)
        for (int x = 0; x < sz; x++)
        {
            float u = x / (float)(sz - 1);
            float v = y / (float)(sz - 1);
            float minDist = 99f;
            float bestT = 0f;
            for (int s = 0; s <= 24; s++)
            {
                float t = s / 24f;
                float cx = Mathf.Lerp(0.18f, 0.80f, Mathf.Pow(t, 0.82f));
                float cy = Mathf.Lerp(0.24f, 0.84f, t * t);
                float rad = Mathf.Lerp(0.16f, 0.022f, t);
                float d = Vector2.Distance(new Vector2(u, v), new Vector2(cx, cy)) - rad;
                if (d < minDist) { minDist = d; bestT = t; }
            }
            if (minDist < 0f)
            {
                float shade = Mathf.Lerp(0.62f, 1.0f, bestT);
                float ridge = Mathf.Clamp01((-minDist) * 14f);
                float col = Mathf.Clamp01(shade * (0.82f + ridge * 0.25f));
                px[y * sz + x] = new Color(col, col, col, 1f);
            }
        }
        return FinalizeInkedSprite(px, sz, "Gear2D_Horn", true);
    }

    private static Sprite BuildCrestSprite()
    {
        const int sz = 96;
        Color[] px = new Color[sz * sz];
        // Tall aggressive Spartan war-plume crest sweeping upward with serrated back edge
        for (int y = 0; y < sz; y++)
        for (int x = 0; x < sz; x++)
        {
            float u = (x / (float)(sz - 1)) * 2f - 1f;
            float v = (y / (float)(sz - 1));
            float archW = Mathf.Lerp(0.32f, 0.72f, Mathf.Sin(Mathf.Clamp01(v) * Mathf.PI)) * (1f - Mathf.Max(0f, v - 0.78f) * 3.5f);
            float skew = (v - 0.35f) * 0.30f;
            float du = Mathf.Abs(u + skew);
            if (v >= 0.14f && v <= 0.90f && du <= archW * 0.52f)
            {
                float highlight = Mathf.Lerp(0.72f, 1.0f, v) + (du < archW * 0.18f ? 0.12f : 0f);
                float c = Mathf.Clamp01(highlight);
                px[y * sz + x] = new Color(c, c, c, 1f);
            }
        }
        return FinalizeInkedSprite(px, sz, "Gear2D_Crest", true);
    }

    private static Sprite BuildCrownSprite()
    {
        const int sz = 96;
        Color[] px = new Color[sz * sz];
        // 3 sharp jagged elemental crown spikes (ice/venom/shadow ranger crown)
        for (int y = 0; y < sz; y++)
        for (int x = 0; x < sz; x++)
        {
            float u = (x / (float)(sz - 1)) * 2f - 1f;
            float v = y / (float)(sz - 1);
            bool inside = false;
            // Base band
            if (v >= 0.18f && v <= 0.36f && Mathf.Abs(u) <= 0.68f) inside = true;
            // Center tall spike
            if (v >= 0.24f && v <= 0.90f && Mathf.Abs(u) <= Mathf.Lerp(0.24f, 0.01f, (v - 0.24f) / 0.66f)) inside = true;
            // Left & Right angled spikes
            float sideU = Mathf.Abs(u) - 0.38f - (v - 0.24f) * 0.38f;
            if (v >= 0.24f && v <= 0.78f && Mathf.Abs(sideU) <= Mathf.Lerp(0.18f, 0.01f, (v - 0.24f) / 0.54f)) inside = true;

            if (inside)
            {
                float c = Mathf.Clamp01(Mathf.Lerp(0.70f, 1.0f, v));
                px[y * sz + x] = new Color(c, c, c, 1f);
            }
        }
        return FinalizeInkedSprite(px, sz, "Gear2D_Crown", true);
    }

    private static Sprite BuildPauldronSprite()
    {
        const int sz = 96;
        Color[] px = new Color[sz * sz];
        // Layered rounded war-pauldron with 2 fierce outward spikes
        for (int y = 0; y < sz; y++)
        for (int x = 0; x < sz; x++)
        {
            float u = (x / (float)(sz - 1)) * 2f - 1f;
            float v = (y / (float)(sz - 1)) * 2f - 1f;
            bool inside = false;
            // Armored shoulder dome
            float dome = (u * u) / 0.42f + ((v + 0.12f) * (v + 0.12f)) / 0.34f;
            if (dome <= 1f && v >= -0.52f) inside = true;
            // Upper outward spike
            float s1 = (u - 0.18f) * 0.78f + (v - 0.18f) * 0.62f;
            float p1 = -(u - 0.18f) * 0.62f + (v - 0.18f) * 0.78f;
            if (s1 >= 0f && s1 <= 0.72f && Mathf.Abs(p1) <= Mathf.Lerp(0.19f, 0.01f, s1 / 0.72f)) inside = true;
            // Lower outward spike
            float s2 = (u - 0.22f) * 0.96f - (v + 0.16f) * 0.26f;
            float p2 = (u - 0.22f) * 0.26f + (v + 0.16f) * 0.96f;
            if (s2 >= 0f && s2 <= 0.58f && Mathf.Abs(p2) <= Mathf.Lerp(0.15f, 0.01f, s2 / 0.58f)) inside = true;

            if (inside)
            {
                float sheen = Mathf.Clamp01(0.72f + v * 0.26f - Mathf.Abs(u) * 0.10f);
                px[y * sz + x] = new Color(sheen, sheen, sheen, 1f);
            }
        }
        return FinalizeInkedSprite(px, sz, "Gear2D_Pauldron", true);
    }

    private static Sprite BuildCapeSprite()
    {
        const int sz = 96;
        Color[] px = new Color[sz * sz];
        // Flowing jagged battle-mantle flaring wide at the bottom with 3 dramatic battle-notches
        for (int y = 0; y < sz; y++)
        for (int x = 0; x < sz; x++)
        {
            float u = (x / (float)(sz - 1)) * 2f - 1f;
            float v = y / (float)(sz - 1); // 0 bottom, 1 top
            float halfW = Mathf.Lerp(0.84f, 0.44f, v);
            float notch = 0.14f + 0.10f * Mathf.Abs(Mathf.Sin(u * Mathf.PI * 2.2f));
            if (v >= notch && v <= 0.90f && Mathf.Abs(u) <= halfW)
            {
                float fold = 0.80f + 0.18f * Mathf.Cos(u * Mathf.PI * 3f);
                float grad = Mathf.Lerp(0.68f, 1.0f, v);
                float c = Mathf.Clamp01(fold * grad);
                px[y * sz + x] = new Color(c, c, c, 1f);
            }
        }
        return FinalizeInkedSprite(px, sz, "Gear2D_Cape", true);
    }

    private static Sprite BuildEyesSprite(bool front)
    {
        const int sz = 64;
        Color[] px = new Color[sz * sz];
        Color darkMask = new Color(0.08f, 0.06f, 0.08f, 0.96f);

        for (int y = 0; y < sz; y++)
        for (int x = 0; x < sz; x++)
        {
            float u = (x / (float)(sz - 1)) * 2f - 1f;
            float v = (y / (float)(sz - 1)) * 2f - 1f;

            if (front)
            {
                // Dark fierce visor shadow band across eyes so glowing slits pop aggressively!
                if (Mathf.Abs(u) <= 0.84f && v >= -0.35f && v <= 0.48f)
                    px[y * sz + x] = darkMask;

                // Left & Right angry downward-angled glowing eyes (\ /)
                float au = Mathf.Abs(u);
                float eyeCenterU = 0.44f;
                float du = au - eyeCenterU;
                float slope = (au - eyeCenterU) * 0.48f; // angled aggressively inward!
                float dv = v - slope;
                float d = (du * du) / 0.095f + (dv * dv) / 0.048f;
                if (d <= 1f)
                {
                    float core = Mathf.Clamp01(1f - d * 0.5f);
                    px[y * sz + x] = new Color(core, core, core, 1f);
                }
            }
            else
            {
                // Side view single fierce angled glowing eye
                if (Mathf.Abs(u) <= 0.64f && v >= -0.35f && v <= 0.46f)
                    px[y * sz + x] = darkMask;
                float dv = v + u * 0.42f;
                float d = (u * u) / 0.14f + (dv * dv) / 0.055f;
                if (d <= 1f)
                {
                    float core = Mathf.Clamp01(1f - d * 0.5f);
                    px[y * sz + x] = new Color(core, core, core, 1f);
                }
            }
        }
        return FinalizeInkedSprite(px, sz, front ? "Gear2D_EyesFront" : "Gear2D_EyeSide", false);
    }

    private static Sprite BuildWeaponFlareSprite()
    {
        const int sz = 96;
        Color[] px = new Color[sz * sz];
        // Jagged 4-point elemental energy burst + soft fiery halo for enchanted weapons
        for (int y = 0; y < sz; y++)
        for (int x = 0; x < sz; x++)
        {
            float u = (x / (float)(sz - 1)) * 2f - 1f;
            float v = (y / (float)(sz - 1)) * 2f - 1f;
            float r = Mathf.Sqrt(u * u + v * v);
            float a = Mathf.Atan2(v, u);
            float star = 0.44f + 0.32f * Mathf.Pow(Mathf.Abs(Mathf.Cos(a * 2f)), 3f)
                       + 0.14f * Mathf.Pow(Mathf.Abs(Mathf.Sin(a * 3f)), 2f);
            float soft = Mathf.Clamp01(1f - r / 0.92f);
            float alpha = Mathf.Clamp01(soft * soft * 0.55f + (r < star ? (1f - r / star) * 0.95f : 0f));
            if (alpha > 0.02f)
            {
                float hot = Mathf.Clamp01(1f - r * 1.15f);
                px[y * sz + x] = new Color(Mathf.Lerp(0.85f, 1f, hot), Mathf.Lerp(0.85f, 1f, hot), Mathf.Lerp(0.85f, 1f, hot), alpha);
            }
        }
        return FinalizeInkedSprite(px, sz, "Gear2D_WeaponFlare", false);
    }

    private static Sprite BuildRuneRingSprite()
    {
        const int sz = 128;
        Color[] px = new Color[sz * sz];
        // Crisp elemental battle-rune aura ring with outer glowing rim + 8 directional rune notches
        for (int y = 0; y < sz; y++)
        for (int x = 0; x < sz; x++)
        {
            float u = (x / (float)(sz - 1)) * 2f - 1f;
            float v = (y / (float)(sz - 1)) * 2f - 1f;
            float r = Mathf.Sqrt(u * u + v * v);
            if (r > 1f) continue;

            float a = Mathf.Atan2(v, u);
            float outerRing = Mathf.Exp(-Mathf.Pow((r - 0.80f) / 0.085f, 2f));
            float innerRing = Mathf.Exp(-Mathf.Pow((r - 0.52f) / 0.06f, 2f)) * 0.55f;
            float spokes = Mathf.Pow(Mathf.Max(0f, Mathf.Cos(a * 8f)), 6f) * (r > 0.48f && r < 0.92f ? 0.65f : 0f);
            float fillGlow = Mathf.Clamp01(1f - r) * 0.22f;
            float alpha = Mathf.Clamp01(outerRing + innerRing + spokes + fillGlow);
            if (alpha > 0.02f)
                px[y * sz + x] = new Color(1f, 1f, 1f, alpha);
        }
        return FinalizeInkedSprite(px, sz, "Gear2D_RuneRing", false);
    }

    private static Sprite BuildShardSprite()
    {
        const int sz = 64;
        Color[] px = new Color[sz * sz];
        // Sharp diamond elemental shard for Stufe-III champion orbiters
        for (int y = 0; y < sz; y++)
        for (int x = 0; x < sz; x++)
        {
            float u = Mathf.Abs((x / (float)(sz - 1)) * 2f - 1f);
            float v = Mathf.Abs((y / (float)(sz - 1)) * 2f - 1f);
            float d = u * 1.45f + v * 0.92f;
            if (d <= 0.72f)
            {
                float c = Mathf.Clamp01(1.05f - d * 0.55f);
                px[y * sz + x] = new Color(c, c, c, 1f);
            }
        }
        return FinalizeInkedSprite(px, sz, "Gear2D_Shard", true);
    }
}
