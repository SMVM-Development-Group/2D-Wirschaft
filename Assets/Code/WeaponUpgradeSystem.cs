using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Strategic 3-Tier Weapon Forge Specializations (Stufe I -> II -> III for every weapon!).
/// Every upgrade has meaningful resource costs, strong advantages (+), and real trade-offs (-).
/// Higher tiers amplify the strengths AND reduce the drawbacks!
/// </summary>
public enum WeaponMod
{
    None = 0,

    // Bow (Bogenschütze)
    Bow_Fire = 1,
    Bow_Poison = 2,
    Bow_Frost = 3,

    // Sword (Schwertkämpfer)
    Sword_Bleed = 4,
    Sword_Flame = 5,
    Sword_Storm = 6,

    // Spear (Speerkämpfer)
    Spear_Halberd = 7,
    Spear_Venom = 8,
    Spear_Phalanx = 9,

    // Shield (Schildträger)
    Shield_Thorns = 10,
    Shield_Fortress = 11,
    Shield_Ember = 12
}

public sealed class WeaponModSpec
{
    public WeaponMod mod;
    public SoldierType weaponType;
    public string displayName;
    public string shortTag;
    public Color accentColor;

    // Base Tier-1 Forge unlock cost (Tier II & III scale cleanly upward!)
    public int woodCost;
    public int stoneCost;
    public int ironCost;
    public int goldCost;
    public int fruitCost;

    // Effective stat multipliers (1.0 = unchanged)
    public float hpMult = 1f;
    public float shieldMult = 1f;
    public float shieldRegenMult = 1f;
    public float damageMult = 1f;
    public float rangeMult = 1f;
    public float cooldownMult = 1f; // > 1 = slower attacks, < 1 = faster attacks
    public float moveSpeedMult = 1f;
    public float buildingDamageMult = 1f;
    public float shipDamageMult = 1f;
    public float shieldDamageMult = 1f;
    public float arrowResistOverride = -1f; // e.g., 0.35f => blocks 65% arrow damage
    public float meleeReflectFraction = 0f; // Thorns reflection

    // On-hit status effects
    public float burnDps;
    public float burnDuration;
    public float poisonDps;
    public float poisonDuration;
    public float bleedDps;
    public float bleedDuration;
    public float chillDuration;
    public float armorBreakDuration;
}

public static class WeaponUpgradeSystem
{
    public const int MaxTier = 3;

    private static readonly Dictionary<WeaponMod, WeaponModSpec> baseSpecs = new Dictionary<WeaponMod, WeaponModSpec>();
    private static readonly Dictionary<SoldierType, WeaponMod[]> modsByWeapon = new Dictionary<SoldierType, WeaponMod[]>();

    // Local player's empire forge levels (0 = locked, 1..3 = Stufe I..III)
    private static readonly Dictionary<WeaponMod, int> modLevels = new Dictionary<WeaponMod, int>();
    private static readonly Dictionary<SoldierType, WeaponMod> activeMod = new Dictionary<SoldierType, WeaponMod>
    {
        { SoldierType.Spear, WeaponMod.None },
        { SoldierType.Shield, WeaponMod.None },
        { SoldierType.Sword, WeaponMod.None },
        { SoldierType.Bow, WeaponMod.None }
    };

    public static event Action OnForgeChanged;

    static WeaponUpgradeSystem()
    {
        RegisterAll();
    }

    private static void Register(WeaponModSpec spec)
    {
        baseSpecs[spec.mod] = spec;
    }

    private static void RegisterAll()
    {
        baseSpecs.Clear();

        Register(new WeaponModSpec
        {
            mod = WeaponMod.None,
            weaponType = SoldierType.Spear,
            displayName = "Standard-Waffe",
            shortTag = "Standard",
            accentColor = new Color(0.80f, 0.84f, 0.90f)
        });

        // ── BOW (Bogenschütze) ───────────────────────────────────────────────
        Register(new WeaponModSpec
        {
            mod = WeaponMod.Bow_Fire,
            weaponType = SoldierType.Bow,
            displayName = "Feuerpfeile",
            shortTag = "Feuer",
            accentColor = new Color(1.00f, 0.48f, 0.12f),
            woodCost = 30, goldCost = 45,
            rangeMult = 0.80f,
            cooldownMult = 1.15f,
            buildingDamageMult = 1.55f,
            shipDamageMult = 1.55f,
            burnDps = 5.0f,
            burnDuration = 4.0f
        });

        Register(new WeaponModSpec
        {
            mod = WeaponMod.Bow_Poison,
            weaponType = SoldierType.Bow,
            displayName = "Giftpfeile",
            shortTag = "Gift",
            accentColor = new Color(0.28f, 0.92f, 0.36f),
            fruitCost = 18, goldCost = 55,
            damageMult = 0.75f,
            buildingDamageMult = 0.75f,
            shipDamageMult = 0.75f,
            poisonDps = 4.5f,
            poisonDuration = 6.0f
        });

        Register(new WeaponModSpec
        {
            mod = WeaponMod.Bow_Frost,
            weaponType = SoldierType.Bow,
            displayName = "Frostpfeile",
            shortTag = "Frost",
            accentColor = new Color(0.36f, 0.88f, 1.00f),
            stoneCost = 25, ironCost = 18, goldCost = 40,
            damageMult = 0.82f,
            rangeMult = 1.15f,
            moveSpeedMult = 0.88f,
            chillDuration = 3.5f
        });

        // ── SWORD (Schwertkämpfer) ───────────────────────────────────────────
        Register(new WeaponModSpec
        {
            mod = WeaponMod.Sword_Bleed,
            weaponType = SoldierType.Sword,
            displayName = "Gezahnte Blutklinge",
            shortTag = "Blutung",
            accentColor = new Color(0.95f, 0.18f, 0.28f),
            ironCost = 20, goldCost = 50,
            hpMult = 0.82f,
            cooldownMult = 0.84f,
            buildingDamageMult = 0.75f,
            bleedDps = 5.5f,
            bleedDuration = 4.5f
        });

        Register(new WeaponModSpec
        {
            mod = WeaponMod.Sword_Flame,
            weaponType = SoldierType.Sword,
            displayName = "Flammenschwert",
            shortTag = "Flamme",
            accentColor = new Color(1.00f, 0.56f, 0.14f),
            woodCost = 25, ironCost = 22, goldCost = 60,
            damageMult = 1.28f,
            cooldownMult = 1.22f,
            moveSpeedMult = 0.88f,
            buildingDamageMult = 1.35f,
            shipDamageMult = 1.25f,
            burnDps = 5.0f,
            burnDuration = 3.5f
        });

        Register(new WeaponModSpec
        {
            mod = WeaponMod.Sword_Storm,
            weaponType = SoldierType.Sword,
            displayName = "Sturmklinge",
            shortTag = "Sturm",
            accentColor = new Color(0.45f, 0.78f, 1.00f),
            ironCost = 18, goldCost = 65,
            hpMult = 0.85f,
            damageMult = 0.78f,
            cooldownMult = 0.75f,
            moveSpeedMult = 1.22f
        });

        // ── SPEAR (Speerkämpfer) ─────────────────────────────────────────────
        Register(new WeaponModSpec
        {
            mod = WeaponMod.Spear_Halberd,
            weaponType = SoldierType.Spear,
            displayName = "Panzerbrecher-Hellebarde",
            shortTag = "Brecher",
            accentColor = new Color(0.84f, 0.54f, 1.00f),
            stoneCost = 20, ironCost = 26, goldCost = 50,
            damageMult = 1.40f,
            shieldDamageMult = 1.80f,
            moveSpeedMult = 0.80f,
            cooldownMult = 1.28f,
            armorBreakDuration = 4.0f
        });

        Register(new WeaponModSpec
        {
            mod = WeaponMod.Spear_Venom,
            weaponType = SoldierType.Spear,
            displayName = "Giftspeer",
            shortTag = "Gift",
            accentColor = new Color(0.24f, 0.88f, 0.42f),
            fruitCost = 18, ironCost = 18, goldCost = 45,
            hpMult = 0.90f,
            damageMult = 0.78f,
            rangeMult = 1.15f,
            poisonDps = 4.5f,
            poisonDuration = 6.0f
        });

        Register(new WeaponModSpec
        {
            mod = WeaponMod.Spear_Phalanx,
            weaponType = SoldierType.Spear,
            displayName = "Phalanx-Langpike",
            shortTag = "Phalanx",
            accentColor = new Color(0.95f, 0.80f, 0.34f),
            woodCost = 30, ironCost = 20, goldCost = 40,
            hpMult = 1.15f,
            rangeMult = 1.55f,
            moveSpeedMult = 0.78f,
            cooldownMult = 1.18f
        });

        // ── SHIELD (Schildträger) ────────────────────────────────────────────
        Register(new WeaponModSpec
        {
            mod = WeaponMod.Shield_Thorns,
            weaponType = SoldierType.Shield,
            displayName = "Dornenschild",
            shortTag = "Dornen",
            accentColor = new Color(0.95f, 0.72f, 0.24f),
            woodCost = 20, ironCost = 22, goldCost = 45,
            hpMult = 0.90f,
            shieldMult = 0.75f,
            damageMult = 1.30f,
            meleeReflectFraction = 0.30f
        });

        Register(new WeaponModSpec
        {
            mod = WeaponMod.Shield_Fortress,
            weaponType = SoldierType.Shield,
            displayName = "Festungs-Turmschild",
            shortTag = "Festung",
            accentColor = new Color(0.54f, 0.82f, 1.00f),
            stoneCost = 35, ironCost = 24, goldCost = 55,
            hpMult = 1.45f,
            shieldMult = 1.55f,
            damageMult = 0.72f,
            moveSpeedMult = 0.72f,
            arrowResistOverride = 0.35f
        });

        Register(new WeaponModSpec
        {
            mod = WeaponMod.Shield_Ember,
            weaponType = SoldierType.Shield,
            displayName = "Glutschild",
            shortTag = "Glut",
            accentColor = new Color(1.00f, 0.44f, 0.16f),
            ironCost = 20, goldCost = 60,
            shieldMult = 0.85f,
            shieldRegenMult = 1.25f,
            cooldownMult = 1.18f,
            burnDps = 4.0f,
            burnDuration = 4.0f
        });

        modsByWeapon[SoldierType.Spear] = new[] { WeaponMod.None, WeaponMod.Spear_Halberd, WeaponMod.Spear_Venom, WeaponMod.Spear_Phalanx };
        modsByWeapon[SoldierType.Shield] = new[] { WeaponMod.None, WeaponMod.Shield_Thorns, WeaponMod.Shield_Fortress, WeaponMod.Shield_Ember };
        modsByWeapon[SoldierType.Sword] = new[] { WeaponMod.None, WeaponMod.Sword_Bleed, WeaponMod.Sword_Flame, WeaponMod.Sword_Storm };
        modsByWeapon[SoldierType.Bow] = new[] { WeaponMod.None, WeaponMod.Bow_Fire, WeaponMod.Bow_Poison, WeaponMod.Bow_Frost };
    }

    internal static List<LocalSave.Amount> CaptureLocalForge()
    {
        var result = new List<LocalSave.Amount>();
        foreach (var kv in modLevels) result.Add(new LocalSave.Amount { id = "level:" + (int)kv.Key, value = kv.Value });
        foreach (var kv in activeMod) result.Add(new LocalSave.Amount { id = "active:" + (int)kv.Key, value = (int)kv.Value });
        return result;
    }
    internal static void RestoreLocalForge(List<LocalSave.Amount> records)
    {
        foreach (var r in records)
        {
            if (r.id == null || !int.TryParse(r.id.Substring(r.id.IndexOf(':') + 1), out int key)) continue;
            if (r.id.StartsWith("level:")) modLevels[(WeaponMod)key] = Mathf.Clamp(r.value, 0, MaxTier);
            else if (r.id.StartsWith("active:")) activeMod[(SoldierType)key] = (WeaponMod)r.value;
        }
        OnForgeChanged?.Invoke();
    }
    public static void ResetForNewMatch()
    {
        modLevels.Clear();
        activeMod[SoldierType.Spear] = WeaponMod.None;
        activeMod[SoldierType.Shield] = WeaponMod.None;
        activeMod[SoldierType.Sword] = WeaponMod.None;
        activeMod[SoldierType.Bow] = WeaponMod.None;
        OnForgeChanged?.Invoke();
    }

    public static string TierToRoman(int tier) => tier switch
    {
        1 => "I",
        2 => "II",
        3 => "III",
        _ => ""
    };

    public static int GetLevel(WeaponMod mod)
    {
        if (mod == WeaponMod.None) return 1;
        return modLevels.TryGetValue(mod, out int lvl) ? Mathf.Clamp(lvl, 0, MaxTier) : 0;
    }

    /// <summary>
    /// Returns the single specialization path committed for this weapon type (or WeaponMod.None if none forged yet).
    /// </summary>
    public static WeaponMod GetCommittedMod(SoldierType type)
    {
        var mods = GetModsForWeapon(type);
        for (int i = 0; i < mods.Length; i++)
        {
            if (mods[i] != WeaponMod.None && GetLevel(mods[i]) >= 1)
                return mods[i];
        }
        return WeaponMod.None;
    }

    /// <summary>
    /// True if another specialization path has already been forged for this weapon type (mutually exclusive!).
    /// </summary>
    public static bool IsPathLockedOut(WeaponMod mod)
    {
        if (mod == WeaponMod.None) return false;
        if (!baseSpecs.TryGetValue(mod, out var spec)) return false;
        WeaponMod committed = GetCommittedMod(spec.weaponType);
        return committed != WeaponMod.None && committed != mod;
    }

    public static bool IsUnlocked(WeaponMod mod) => mod == WeaponMod.None || GetLevel(mod) >= 1;
    public static bool CanUpgradeFurther(WeaponMod mod) => mod != WeaponMod.None && !IsPathLockedOut(mod) && GetLevel(mod) < MaxTier;

    public static WeaponMod GetActiveMod(SoldierType type)
    {
        return activeMod.TryGetValue(type, out var m) ? m : WeaponMod.None;
    }

    public static int GetActiveTier(SoldierType type)
    {
        WeaponMod m = GetActiveMod(type);
        return m == WeaponMod.None ? 1 : Mathf.Max(1, GetLevel(m));
    }

    public static WeaponMod[] GetModsForWeapon(SoldierType type)
    {
        return modsByWeapon.TryGetValue(type, out var arr) ? arr : new[] { WeaponMod.None };
    }

    public static WeaponModSpec GetSpec(WeaponMod mod) => GetEffectiveSpec(mod, Mathf.Max(1, GetLevel(mod)));

    /// <summary>
    /// Computes tier-scaled combat stats for Stufe I (1), Stufe II (2), and Stufe III (3).
    /// Higher tiers amplify positive bonuses (+35% at II, +75% at III) AND reduce drawbacks (-20% at II, -40% at III)!
    /// </summary>
    public static WeaponModSpec GetEffectiveSpec(WeaponMod mod, int tier)
    {
        WeaponModSpec b = baseSpecs.TryGetValue(mod, out var s) ? s : baseSpecs[WeaponMod.None];
        if (mod == WeaponMod.None) return b;

        int t = Mathf.Clamp(tier, 1, MaxTier);
        if (t == 1) return b;

        float bonusScale = t == 2 ? 1.35f : 1.75f;
        float penaltyScale = t == 2 ? 0.80f : 0.60f;

        float ScalePositiveHigh(float v) => v > 1f ? 1f + (v - 1f) * bonusScale : (v < 1f ? 1f - (1f - v) * penaltyScale : 1f);
        float ScaleCooldown(float v) => v < 1f ? Mathf.Max(0.55f, 1f - (1f - v) * bonusScale) : (v > 1f ? 1f + (v - 1f) * penaltyScale : 1f);

        return new WeaponModSpec
        {
            mod = b.mod,
            weaponType = b.weaponType,
            displayName = b.displayName,
            shortTag = b.shortTag,
            accentColor = b.accentColor,
            woodCost = b.woodCost,
            stoneCost = b.stoneCost,
            ironCost = b.ironCost,
            goldCost = b.goldCost,
            fruitCost = b.fruitCost,
            hpMult = ScalePositiveHigh(b.hpMult),
            shieldMult = ScalePositiveHigh(b.shieldMult),
            shieldRegenMult = ScalePositiveHigh(b.shieldRegenMult),
            damageMult = ScalePositiveHigh(b.damageMult),
            rangeMult = ScalePositiveHigh(b.rangeMult),
            cooldownMult = ScaleCooldown(b.cooldownMult),
            moveSpeedMult = ScalePositiveHigh(b.moveSpeedMult),
            buildingDamageMult = ScalePositiveHigh(b.buildingDamageMult),
            shipDamageMult = ScalePositiveHigh(b.shipDamageMult),
            shieldDamageMult = ScalePositiveHigh(b.shieldDamageMult),
            arrowResistOverride = b.arrowResistOverride > 0f ? Mathf.Clamp(b.arrowResistOverride - (t - 1) * 0.08f, 0.18f, 0.55f) : -1f,
            meleeReflectFraction = b.meleeReflectFraction > 0f ? Mathf.Min(0.55f, b.meleeReflectFraction * (t == 2 ? 1.33f : 1.67f)) : 0f,
            burnDps = b.burnDps > 0f ? Mathf.Round(b.burnDps * bonusScale * 10f) / 10f : 0f,
            burnDuration = b.burnDuration > 0f ? b.burnDuration + (t - 1) * 0.8f : 0f,
            poisonDps = b.poisonDps > 0f ? Mathf.Round(b.poisonDps * bonusScale * 10f) / 10f : 0f,
            poisonDuration = b.poisonDuration > 0f ? b.poisonDuration + (t - 1) * 1.0f : 0f,
            bleedDps = b.bleedDps > 0f ? Mathf.Round(b.bleedDps * bonusScale * 10f) / 10f : 0f,
            bleedDuration = b.bleedDuration > 0f ? b.bleedDuration + (t - 1) * 0.8f : 0f,
            chillDuration = b.chillDuration > 0f ? b.chillDuration + (t - 1) * 1.0f : 0f,
            armorBreakDuration = b.armorBreakDuration > 0f ? b.armorBreakDuration + (t - 1) * 1.2f : 0f
        };
    }

    public static void GetUpgradeCost(WeaponMod mod, int targetTier, out int wood, out int stone, out int iron, out int gold, out int fruit)
    {
        wood = stone = iron = gold = fruit = 0;
        if (mod == WeaponMod.None || targetTier < 1 || targetTier > MaxTier) return;
        WeaponModSpec b = baseSpecs.TryGetValue(mod, out var s) ? s : null;
        if (b == null) return;

        float mult = targetTier == 1 ? 1.0f : (targetTier == 2 ? 1.85f : 3.10f);
        wood = b.woodCost > 0 ? Mathf.RoundToInt(b.woodCost * mult) : 0;
        stone = b.stoneCost > 0 ? Mathf.RoundToInt(b.stoneCost * mult) : 0;
        iron = b.ironCost > 0 ? Mathf.RoundToInt(b.ironCost * mult) : (targetTier >= 2 ? (targetTier == 2 ? 12 : 28) : 0);
        gold = b.goldCost > 0 ? Mathf.RoundToInt(b.goldCost * mult) : (targetTier * 35);
        fruit = b.fruitCost > 0 ? Mathf.RoundToInt(b.fruitCost * mult) : 0;
    }

    public const int ReforgePenaltyGold = 120;
    public const int ReforgePenaltyIron = 35;

    public static void GetReforgeCost(WeaponMod targetMod, out int wood, out int stone, out int iron, out int gold, out int fruit)
    {
        GetUpgradeCost(targetMod, 1, out wood, out stone, out iron, out gold, out fruit);
        if (targetMod == WeaponMod.None) return;
        gold += ReforgePenaltyGold;
        iron += ReforgePenaltyIron;
    }

    public static bool CanAffordReforge(WeaponMod targetMod)
    {
        if (targetMod == WeaponMod.None || !IsPathLockedOut(targetMod)) return false;
        GetReforgeCost(targetMod, out int w, out int st, out int ir, out int g, out int fr);
        var rm = ResourceManager.Instance;
        if (rm == null) return false;
        return rm.HasResource("holz", w) &&
               rm.HasResource("stein", st) &&
               rm.HasResource("eisen", ir) &&
               rm.HasResource("gold", g) &&
               rm.HasResource("wüstenfrucht", fr);
    }

    public static string FormatReforgeCost(WeaponMod targetMod)
    {
        if (targetMod == WeaponMod.None) return "";
        GetReforgeCost(targetMod, out int w, out int st, out int ir, out int g, out int fr);
        var parts = new List<string>(5);
        if (w > 0) parts.Add($"{w} Holz");
        if (st > 0) parts.Add($"{st} Stein");
        if (ir > 0) parts.Add($"{ir} Eisen");
        if (g > 0) parts.Add($"{g} Gold");
        if (fr > 0) parts.Add($"{fr} Frucht");
        return string.Join(" · ", parts);
    }

    /// <summary>
    /// High-cost strategic Reforge ("Umschmieden"): resets the weapon's previous specialization
    /// (losing any Stufe II/III progress) and switches the empire to the new path at Stufe I.
    /// </summary>
    public static bool TryReforgeToMod(WeaponMod targetMod)
    {
        if (targetMod == WeaponMod.None || !IsPathLockedOut(targetMod)) return false;
        var b = baseSpecs[targetMod];
        WeaponMod previous = GetCommittedMod(b.weaponType);

        GetReforgeCost(targetMod, out int w, out int st, out int ir, out int g, out int fr);
        var rm = ResourceManager.Instance;
        if (rm == null ||
            !rm.HasResource("holz", w) ||
            !rm.HasResource("stein", st) ||
            !rm.HasResource("eisen", ir) ||
            !rm.HasResource("gold", g) ||
            !rm.HasResource("wüstenfrucht", fr))
        {
            NotificationManager.Instance?.Notify("forge_reforge_cost",
                $"Nicht genug Rohstoffe zum Umschmieden ({FormatReforgeCost(targetMod)})!",
                3f, NotificationType.Warning);
            AudioManager.Instance?.PlayErrorSound();
            return false;
        }

        if (w > 0) rm.SpendResource("holz", w);
        if (st > 0) rm.SpendResource("stein", st);
        if (ir > 0) rm.SpendResource("eisen", ir);
        if (g > 0) rm.SpendResource("gold", g);
        if (fr > 0) rm.SpendResource("wüstenfrucht", fr);

        if (previous != WeaponMod.None) modLevels[previous] = 0;
        modLevels[targetMod] = 1;
        EquipMod(b.weaponType, targetMod, refitExistingArmy: true);

        NotificationManager.Instance?.Notify("forge_reforge_ok",
            $"Umgeschmiedet: {Soldier.GetGermanTypeName(b.weaponType)} nutzt jetzt {b.displayName} (Stufe I)!",
            4f, NotificationType.Success);
        AudioManager.Instance?.PlayCompleteSound(Camera.main ? Camera.main.transform.position : Vector3.zero);
        return true;
    }

    public static bool CanAffordNextTier(WeaponMod mod)
    {
        if (mod == WeaponMod.None || IsPathLockedOut(mod)) return false;
        int nextTier = GetLevel(mod) + 1;
        if (nextTier > MaxTier) return false;
        GetUpgradeCost(mod, nextTier, out int w, out int st, out int ir, out int g, out int fr);
        var rm = ResourceManager.Instance;
        if (rm == null) return false;
        return rm.HasResource("holz", w) &&
               rm.HasResource("stein", st) &&
               rm.HasResource("eisen", ir) &&
               rm.HasResource("gold", g) &&
               rm.HasResource("wüstenfrucht", fr);
    }

    public static string FormatTierCost(WeaponMod mod, int targetTier)
    {
        if (mod == WeaponMod.None || targetTier < 1 || targetTier > MaxTier) return "Kostenlos";
        GetUpgradeCost(mod, targetTier, out int w, out int st, out int ir, out int g, out int fr);
        var parts = new List<string>(5);
        if (w > 0) parts.Add($"{w} Holz");
        if (st > 0) parts.Add($"{st} Stein");
        if (ir > 0) parts.Add($"{ir} Eisen");
        if (g > 0) parts.Add($"{g} Gold");
        if (fr > 0) parts.Add($"{fr} Frucht");
        return parts.Count > 0 ? string.Join(" · ", parts) : "Kostenlos";
    }

    public static string FormatPros(WeaponMod mod, int tier)
    {
        if (mod == WeaponMod.None) return "Ausgewogene Kampfwerte ohne Spezial-Mali";
        var s = GetEffectiveSpec(mod, tier);
        var p = new List<string>(4);
        if (s.damageMult > 1.01f) p.Add($"+{Mathf.RoundToInt((s.damageMult - 1f) * 100f)}% Schaden");
        if (s.hpMult > 1.01f) p.Add($"+{Mathf.RoundToInt((s.hpMult - 1f) * 100f)}% Max-HP");
        if (s.shieldMult > 1.01f) p.Add($"+{Mathf.RoundToInt((s.shieldMult - 1f) * 100f)}% Schild");
        if (s.shieldRegenMult > 1.01f) p.Add($"+{Mathf.RoundToInt((s.shieldRegenMult - 1f) * 100f)}% Schild-Regen");
        if (s.rangeMult > 1.01f) p.Add($"+{Mathf.RoundToInt((s.rangeMult - 1f) * 100f)}% Reichweite");
        if (s.cooldownMult < 0.99f) p.Add($"+{Mathf.RoundToInt((1f / s.cooldownMult - 1f) * 100f)}% Angriffstempo");
        if (s.moveSpeedMult > 1.01f) p.Add($"+{Mathf.RoundToInt((s.moveSpeedMult - 1f) * 100f)}% Lauftempo");
        if (s.buildingDamageMult > 1.01f) p.Add($"+{Mathf.RoundToInt((s.buildingDamageMult - 1f) * 100f)}% gg. Gebäude/Schiffe");
        if (s.shieldDamageMult > 1.01f) p.Add($"+{Mathf.RoundToInt((s.shieldDamageMult - 1f) * 100f)}% Schildschaden");
        if (s.arrowResistOverride > 0f) p.Add($"Blockt {Mathf.RoundToInt((1f - s.arrowResistOverride) * 100f)}% Pfeilschaden");
        if (s.meleeReflectFraction > 0f) p.Add($"Reflektiert {Mathf.RoundToInt(s.meleeReflectFraction * 100f)}% Nahkampf");
        if (s.burnDps > 0f) p.Add($"Brand {s.burnDps:0.#} DPS ({s.burnDuration:0.#}s)");
        if (s.poisonDps > 0f) p.Add($"Gift {s.poisonDps:0.#} DPS ({s.poisonDuration:0.#}s, -75% Heilung)");
        if (s.bleedDps > 0f) p.Add($"Blutung {s.bleedDps:0.#} DPS ({s.bleedDuration:0.#}s)");
        if (s.chillDuration > 0f) p.Add($"Frost -42% Tempo ({s.chillDuration:0.#}s)");
        if (s.armorBreakDuration > 0f) p.Add($"Rüstungsbruch +25% Dmg ({s.armorBreakDuration:0.#}s)");
        return string.Join(" · ", p);
    }

    public static string FormatCons(WeaponMod mod, int tier)
    {
        if (mod == WeaponMod.None) return "Keine Spezialeffekte";
        var s = GetEffectiveSpec(mod, tier);
        var c = new List<string>(4);
        if (s.damageMult < 0.99f) c.Add($"-{Mathf.RoundToInt((1f - s.damageMult) * 100f)}% Direktschaden");
        if (s.hpMult < 0.99f) c.Add($"-{Mathf.RoundToInt((1f - s.hpMult) * 100f)}% Max-HP");
        if (s.shieldMult < 0.99f) c.Add($"-{Mathf.RoundToInt((1f - s.shieldMult) * 100f)}% Schildkapazität");
        if (s.rangeMult < 0.99f) c.Add($"-{Mathf.RoundToInt((1f - s.rangeMult) * 100f)}% Reichweite");
        if (s.cooldownMult > 1.01f) c.Add($"+{Mathf.RoundToInt((s.cooldownMult - 1f) * 100f)}% langsamere Angriffe");
        if (s.moveSpeedMult < 0.99f) c.Add($"-{Mathf.RoundToInt((1f - s.moveSpeedMult) * 100f)}% Lauftempo");
        if (s.buildingDamageMult < 0.99f) c.Add($"-{Mathf.RoundToInt((1f - s.buildingDamageMult) * 100f)}% gg. Gebäude");
        return c.Count > 0 ? string.Join(" · ", c) : "Keine Nachteile";
    }

    /// <summary>
    /// Forges (Stufe I) or upgrades (Stufe II / Stufe III) a weapon specialization, strictly deducting real resources!
    /// Automatically equips the upgraded specialization and upgrades all existing matching soldiers.
    /// </summary>
    public static bool TryUpgradeMod(WeaponMod mod)
    {
        if (mod == WeaponMod.None) return false;
        var b = baseSpecs[mod];
        if (IsPathLockedOut(mod))
        {
            WeaponMod committed = GetCommittedMod(b.weaponType);
            NotificationManager.Instance?.Notify("forge_locked",
                $"{Soldier.GetGermanTypeName(b.weaponType)} ist bereits auf {baseSpecs[committed].displayName} spezialisiert!",
                3f, NotificationType.Warning);
            AudioManager.Instance?.PlayErrorSound();
            return false;
        }
        int current = GetLevel(mod);
        if (current >= MaxTier) return false;

        int nextTier = current + 1;
        GetUpgradeCost(mod, nextTier, out int w, out int st, out int ir, out int g, out int fr);
        var rm = ResourceManager.Instance;

        if (rm == null ||
            !rm.HasResource("holz", w) ||
            !rm.HasResource("stein", st) ||
            !rm.HasResource("eisen", ir) ||
            !rm.HasResource("gold", g) ||
            !rm.HasResource("wüstenfrucht", fr))
        {
            NotificationManager.Instance?.Notify("forge_cost",
                $"Nicht genug Rohstoffe für {b.displayName} Stufe {TierToRoman(nextTier)} ({FormatTierCost(mod, nextTier)})!",
                3f, NotificationType.Warning);
            AudioManager.Instance?.PlayErrorSound();
            return false;
        }

        if (w > 0) rm.SpendResource("holz", w);
        if (st > 0) rm.SpendResource("stein", st);
        if (ir > 0) rm.SpendResource("eisen", ir);
        if (g > 0) rm.SpendResource("gold", g);
        if (fr > 0) rm.SpendResource("wüstenfrucht", fr);

        modLevels[mod] = nextTier;
        EquipMod(b.weaponType, mod, refitExistingArmy: true);

        string verb = nextTier == 1 ? "geschmiedet" : $"auf Stufe {TierToRoman(nextTier)} verbessert";
        NotificationManager.Instance?.Notify("forge_unlock",
            $"Waffenschmiede: {b.displayName} {verb}!",
            3.5f, NotificationType.Success);
        AudioManager.Instance?.PlayCompleteSound(Camera.main ? Camera.main.transform.position : Vector3.zero);
        return true;
    }

    /// <summary>
    /// Switches the active specialization for a weapon type and refits existing local soldiers to the unlocked tier.
    /// </summary>
    public static void EquipMod(SoldierType type, WeaponMod mod, bool refitExistingArmy = true)
    {
        if (!IsUnlocked(mod) || IsPathLockedOut(mod)) return;
        if (mod == WeaponMod.None && GetCommittedMod(type) != WeaponMod.None) return;
        if (mod != WeaponMod.None && baseSpecs[mod].weaponType != type) return;

        int tier = mod == WeaponMod.None ? 1 : Mathf.Max(1, GetLevel(mod));
        activeMod[type] = mod;
        var spec = GetEffectiveSpec(mod, tier);

        if (refitExistingArmy)
        {
            int upgraded = 0;
            for (int i = 0; i < Soldier.ActiveSoldiers.Count; i++)
            {
                Soldier sol = Soldier.ActiveSoldiers[i];
                if (sol == null || sol.IsDead || !sol.IsOwnedByLocalPlayer || sol.soldierType != type) continue;
                if (sol.weaponMod == mod && sol.weaponModTier == tier) continue;

                sol.ApplyWeaponMod(mod, tier, broadcast: true);
                if (!sol.isEmbarked)
                {
                    CombatVFX.SpawnHealSparkles(sol.transform.position, true);
                    string pop = mod == WeaponMod.None ? "STANDARD" : $"{spec.shortTag.ToUpperInvariant()} {TierToRoman(tier)}!";
                    FloatingCombatText.Spawn(sol.transform.position + Vector3.up * 0.65f, pop, spec.accentColor, 0.12f);
                }
                upgraded++;
            }

            if (upgraded > 0)
            {
                AudioManager.Instance?.PlaySelectSound();
            }
        }

        OnForgeChanged?.Invoke();
    }

    public static bool IsFireMod(WeaponMod mod) =>
        mod == WeaponMod.Bow_Fire || mod == WeaponMod.Sword_Flame || mod == WeaponMod.Shield_Ember;

    public static bool IsPoisonMod(WeaponMod mod) =>
        mod == WeaponMod.Bow_Poison || mod == WeaponMod.Spear_Venom;

    public static bool IsFrostMod(WeaponMod mod) => mod == WeaponMod.Bow_Frost;
    public static bool IsBleedMod(WeaponMod mod) => mod == WeaponMod.Sword_Bleed;

    /// <summary>
    /// Artist-curated 3-color skin & aura palette for every single weapon specialization!
    /// Drives 3D armor/tunic/trim/weapon evolution AND 2D/3D aura rendering across Stufe I -> II -> III.
    /// </summary>
    public static void GetSkinAndAuraPalette(WeaponMod mod, out Color armorColor, out Color trimColor, out Color secondaryAura)
    {
        switch (mod)
        {
            case WeaponMod.Bow_Fire:
                armorColor    = new Color(0.36f, 0.14f, 0.09f);
                trimColor     = new Color(1.00f, 0.52f, 0.12f);
                secondaryAura = new Color(1.00f, 0.84f, 0.28f);
                break;
            case WeaponMod.Bow_Poison:
                armorColor    = new Color(0.09f, 0.27f, 0.15f);
                trimColor     = new Color(0.26f, 0.96f, 0.40f);
                secondaryAura = new Color(0.68f, 1.00f, 0.24f);
                break;
            case WeaponMod.Bow_Frost:
                armorColor    = new Color(0.11f, 0.27f, 0.42f);
                trimColor     = new Color(0.38f, 0.90f, 1.00f);
                secondaryAura = new Color(0.84f, 0.98f, 1.00f);
                break;
            case WeaponMod.Sword_Bleed:
                armorColor    = new Color(0.27f, 0.06f, 0.11f);
                trimColor     = new Color(0.96f, 0.16f, 0.26f);
                secondaryAura = new Color(1.00f, 0.44f, 0.52f);
                break;
            case WeaponMod.Sword_Flame:
                armorColor    = new Color(0.34f, 0.13f, 0.06f);
                trimColor     = new Color(1.00f, 0.58f, 0.14f);
                secondaryAura = new Color(1.00f, 0.90f, 0.40f);
                break;
            case WeaponMod.Sword_Storm:
                armorColor    = new Color(0.09f, 0.21f, 0.40f);
                trimColor     = new Color(0.34f, 0.80f, 1.00f);
                secondaryAura = new Color(0.84f, 0.96f, 1.00f);
                break;
            case WeaponMod.Spear_Halberd:
                armorColor    = new Color(0.21f, 0.10f, 0.32f);
                trimColor     = new Color(0.84f, 0.50f, 1.00f);
                secondaryAura = new Color(1.00f, 0.84f, 0.34f);
                break;
            case WeaponMod.Spear_Venom:
                armorColor    = new Color(0.08f, 0.25f, 0.18f);
                trimColor     = new Color(0.20f, 0.92f, 0.44f);
                secondaryAura = new Color(0.72f, 1.00f, 0.30f);
                break;
            case WeaponMod.Spear_Phalanx:
                armorColor    = new Color(0.35f, 0.25f, 0.09f);
                trimColor     = new Color(1.00f, 0.82f, 0.28f);
                secondaryAura = new Color(1.00f, 0.94f, 0.68f);
                break;
            case WeaponMod.Shield_Thorns:
                armorColor    = new Color(0.28f, 0.18f, 0.09f);
                trimColor     = new Color(1.00f, 0.68f, 0.18f);
                secondaryAura = new Color(1.00f, 0.88f, 0.50f);
                break;
            case WeaponMod.Shield_Fortress:
                armorColor    = new Color(0.18f, 0.28f, 0.39f);
                trimColor     = new Color(0.50f, 0.82f, 1.00f);
                secondaryAura = new Color(0.90f, 0.97f, 1.00f);
                break;
            case WeaponMod.Shield_Ember:
                armorColor    = new Color(0.32f, 0.11f, 0.07f);
                trimColor     = new Color(1.00f, 0.40f, 0.14f);
                secondaryAura = new Color(1.00f, 0.80f, 0.30f);
                break;
            default:
                armorColor    = Color.white;
                trimColor     = Color.white;
                secondaryAura = Color.white;
                break;
        }
    }
}
