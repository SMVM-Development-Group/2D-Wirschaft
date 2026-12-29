using System.Collections.Generic;
using UnityEngine;
using Photon.Pun;

public enum Team { Player, Enemy }
public enum SoldierType { Spear, Shield, Sword, Bow }
public enum WeaponMaterial { Wood, Stone, Gold, Iron }
public enum SoldierStance { Defensive, Aggressive, HoldPosition }

/// <summary>
/// Completely rewritten tactical RTS Soldier with:
/// - True stats & sprites per SoldierType (fixes Awake-before-assignment bug!)
/// - Rock-Paper-Scissors unit counters (Spear > Shield, Sword > Spear & Buildings, Shield resists Bow, Bow > Sword)
/// - Shield barrier regeneration out of combat
/// - Stances (Defensive, Aggressive, Hold Position)
/// - Pure Move retreat obeyed immediately without combat lock
/// - Direct Focus-Fire on enemy soldiers, ships, or buildings (footprint-edge distance!)
/// - Soft friendly separation so units spread into clean battle lines instead of stacking
/// - Graphical HP & Shield bars, team color ring, selection glow, attack lunge, hit flash & combat text
/// - Collision-free player-scoped netId, smooth remote interpolation, and full Photon combat sync!
/// </summary>
public class Soldier : MonoBehaviour
{
    public static readonly List<Soldier> ActiveSoldiers = new List<Soldier>();
    private static readonly Dictionary<int, Soldier> soldierByNetId = new Dictionary<int, Soldier>();
    public static int nextNetIdValue = 1;

    public static Soldier FindByNetId(int id)
    {
        if (id <= 0) return null;
        return soldierByNetId.TryGetValue(id, out Soldier s) && s != null ? s : null;
    }

    [Header("Identity & Network (Preserved Fields)")]
    public int netId;
    public SoldierType soldierType = SoldierType.Spear;
    public WeaponMaterial weaponMaterial = WeaponMaterial.Stone;
    public WeaponMod weaponMod = WeaponMod.None;
    public int weaponModTier = 1;
    public Team team = Team.Player;
    public int ownerActorNumber = 0;
    /// <summary>True for locally-simulated AI opponent soldiers (e.g. Solo Island Warlord).</summary>
    public bool isLocalAI;

    [Header("Sprites (Preserved Prefab Fields)")]
    public Sprite spearSprite;
    public Sprite shieldSprite;
    public Sprite swordSprite;
    public Sprite bowSprite;

    [Header("Stats")]
    public float maxHealth = 110f;
    public float currentHealth = 110f;
    public float shield = 0f;
    public float currentShield = 0f;
    public float damage = 12f;
    public float attackRange = 1.85f;
    public float attackCooldown = 1.9f;
    public float moveSpeed = 3.2f;
    public SoldierStance stance = SoldierStance.Defensive;

    public bool IsOwnedByLocalPlayer => ownerActorNumber == NetEvents.LocalActorNumber;
    public bool IsSelected { get; private set; }
    public bool IsDead { get; private set; }
    public Vector2 Position2D => transform.position;
    internal Vector2 gridPosition;
    internal int gridOrder;
    private void MoveBody(Vector2 p)
    {
        transform.position = new Vector3(p.x, p.y, -0.24f);
        SoldierGrid.Moved(this, p);
    }
    public bool HasPatrolOrder => hasPatrolOrder;
    public Vector2 PatrolPointA => patrolPointA;
    public Vector2 PatrolPointB => patrolPointB;

    // Combat & Orders
    private Soldier attackTarget;
    private Villager villagerTarget;
    private BuildingInstance attackBuildingTarget;
    private Ship attackShipTarget;
    private bool isFocusTargetOrder;
    private bool isExplicitMoveOrder;
    private bool attackMoveEnabled;
    private bool hasPatrolOrder;
    private Vector2 patrolPointA;
    private Vector2 patrolPointB;
    private bool patrolGoingToB = true;

    private readonly List<Vector2> currentPath = new List<Vector2>();
    // Chase must retain the previous route if the replacement search fails.
    private static readonly List<Vector2> chaseScratch = new List<Vector2>();
    // Forged stats depend only on the mod and tier. Avoid rebuilding the same object
    // for every regenerating shield in the formation.
    private static readonly Dictionary<(WeaponMod mod, int tier), WeaponModSpec> combatStats = new();
    private static WeaponModSpec Stats(WeaponMod mod, int tier)
    {
        var key = (mod, Mathf.Clamp(tier, 1, WeaponUpgradeSystem.MaxTier));
        if (!combatStats.TryGetValue(key, out var value))
            combatStats[key] = value = WeaponUpgradeSystem.GetEffectiveSpec(mod, key.Item2);
        return value;
    }
    private int currentWaypointIndex;
    private bool hasMoveDestination;
    private Vector2 moveDestination;

    private float lastAttackTime = -10f;
    private float lastDamageTakenTime = -10f;
    private float nextRepathTime;
    private float nextPatrolRetryTime;
    private const float ScanInterval = 0.25f;
    private float nextTargetScanTime;
    private float hitFlashTimer;
    private float shieldFlashTimer;
    private float attackPunchTimer;
    private float walkAnimPhase;
    private Vector3 lungeOffset;
    private Vector2 lastHitFromDir = Vector2.zero;
    private bool lastAttackWasCounter;
    private bool isWindingUpAttack;
    internal bool IsWindingUpAttack => isWindingUpAttack;
    internal float HitFlashNormalized => Mathf.Clamp01(hitFlashTimer / 0.16f);
    internal float ShieldFlashNormalized => Mathf.Clamp01(shieldFlashTimer / 0.22f);
    internal Vector2 LastHitFromDir => lastHitFromDir;
    internal bool LastAttackWasCounter => lastAttackWasCounter;
    internal bool IsInCombat => Time.time - lastAttackTime < 3.5f || Time.time - lastDamageTakenTime < 3.5f;

    // Elemental / Weapon Mod Status Effects
    private float burnTimer, burnDps, burnTickAcc;
    private int burnAttacker = -1;
    private float poisonTimer, poisonDps, poisonTickAcc;
    private int poisonAttacker = -1;
    private float bleedTimer, bleedDps, bleedTickAcc;
    private int bleedAttacker = -1;
    private float chillTimer;
    private float armorBreakTimer;
    private float statusVfxTimer;
    internal bool IsBurning => burnTimer > 0f;
    internal bool IsPoisoned => poisonTimer > 0f;
    internal bool IsBleeding => bleedTimer > 0f;
    internal bool IsChilled => chillTimer > 0f;
    internal bool IsArmorBroken => armorBreakTimer > 0f;
    private float EffectiveMoveSpeed => chillTimer > 0f ? moveSpeed * 0.58f : moveSpeed;
    private float EffectiveAttackCooldown => chillTimer > 0f ? attackCooldown * 1.33f : attackCooldown;
    public bool isEmbarked { get; private set; }
    private bool hasAttackMoveDestination;
    private Vector2 attackMoveDestination;
    private bool wasChasing;
    private Vector2 defensiveAnchor;
    private bool hasDefensiveAnchor;
    private bool snapNextNetworkPos;
    private bool movedThisFrame;
    private Transform bodyVisualTransform;
    private SpriteRenderer teamRingRenderer;

    // HP Regeneration & Fruit Boost
    private const float RegenOutOfCombatDelay = 4.0f;
    private const float BaseRegenPerSec = 3.5f;
    private const float FruitBoostRegenPerSec = 10.0f;
    private const float HpPerFruitConsumed = 25f;
    private float fruitHealAccumulator;
    private float regenVfxTimer;
    private float regenDisplayedAmount;

    // Network Sync
    private Vector2 lastSyncedPos;
    private bool sentMovingPosition;
    private bool needsFinalStopSync;
    private Vector2 networkTargetPos;
    private bool hasNetworkTargetPos;

    // Visuals
    private SpriteRenderer spriteRenderer;
    internal UnitSpriteAnimation Visual => spriteAnimation;
    private UnitSpriteAnimation spriteAnimation;
    private Color baseSpriteColor = Color.white;
    private GameObject selectionRingObj;
    private GameObject teamRingObj;
    private GameObject weaponAuraObj;
    private SpriteRenderer weaponAuraRenderer;
    private SoldierSkin2D skin2D;
    private float aura2DMoteTimer;
    private LineRenderer rangeCircle;
    private Material rangeCircleMat;
    private GameObject hpBarRoot;
    private Transform hpBarFill;
    private Renderer hpBarFillRend;
    private Material hpBarBgMat;
    private Material hpBarFillMat;
    private Material shieldBarMat;
    private Transform shieldBarFill;
    private GameObject shieldBarObj;

    private bool initialized;

    private void Awake()
    {
        IslesView.Track(this);
        spriteRenderer = GetComponent<SpriteRenderer>();
        if (spriteRenderer == null) spriteRenderer = GetComponentInChildren<SpriteRenderer>();
        if (spriteRenderer != null) spriteRenderer.sortingOrder = 21;
    }

    private void OnEnable()
    {
        if (IsDead) return;
        if (!ActiveSoldiers.Contains(this))
        {
            ActiveSoldiers.Add(this);
            SoldierGrid.Added();
        }
        if (netId > 0) soldierByNetId[netId] = this;
    }

    private void OnDisable()
    {
        if (ActiveSoldiers.Remove(this)) SoldierGrid.Removed(this);
        if (netId > 0 && soldierByNetId.TryGetValue(netId, out Soldier cur) && cur == this)
            soldierByNetId.Remove(netId);
    }

    private void OnDestroy()
    {
        IslesView.Forget(this);
        if (rangeCircleMat != null) Destroy(rangeCircleMat);
        if (hpBarBgMat != null) Destroy(hpBarBgMat);
        if (hpBarFillMat != null) Destroy(hpBarFillMat);
        if (shieldBarMat != null) Destroy(shieldBarMat);
    }

    public void SetEmbarkedVisual(bool embarked)
    {
        isEmbarked = embarked;
        if (!embarked) snapNextNetworkPos = true;

        // Notify FogMemory so embarked enemy soldiers never leave ghosts or flash visible in fog!
        FogMemory fm = GetComponent<FogMemory>();
        if (spriteRenderer != null) spriteRenderer.enabled = !embarked;
        if (hpBarRoot != null) hpBarRoot.SetActive(!embarked);
        if (teamRingObj != null) teamRingObj.SetActive(!embarked);
        if (weaponAuraObj != null) weaponAuraObj.SetActive(!embarked && weaponMod != WeaponMod.None);
        if (skin2D != null) skin2D.SetVisible(!embarked && !IsDead);
        if (selectionRingObj != null) selectionRingObj.SetActive(false);
        Collider2D col = GetComponent<Collider2D>();
        if (col != null) col.enabled = !embarked;
        // Fog remains authoritative for remote units after re-enabling their body.
        if (fm != null) fm.SetLogicalVisible(!embarked && !IsDead);
    }

    /// <summary>
    /// Proper explicit initialization — guarantees stats, sprite, owner & netId match SoldierType!
    /// </summary>
    public void Initialize(SoldierType type, WeaponMaterial mat, Team assignedTeam, int ownerActor, int assignedNetId, WeaponMod mod = WeaponMod.None, int modTier = 1)
    {
        soldierType = type;
        weaponMaterial = mat;
        weaponMod = mod;
        weaponModTier = Mathf.Clamp(modTier, 1, WeaponUpgradeSystem.MaxTier);
        team = assignedTeam;
        ownerActorNumber = ownerActor > 0 ? ownerActor : NetEvents.LocalActorNumber;
        netId = assignedNetId > 0 ? assignedNetId : NetEvents.AllocateNetId();
        soldierByNetId[netId] = this;

        ApplyStatsAndVisuals();
        initialized = true;
    }

    public void ApplyWeaponMod(WeaponMod newMod, int newTier, bool broadcast)
    {
        if (IsDead) return;
        float hpRatio = maxHealth > 0.1f ? Mathf.Clamp01(currentHealth / maxHealth) : 1f;
        float shRatio = shield > 0.1f ? Mathf.Clamp01(currentShield / shield) : 1f;
        weaponMod = newMod;
        weaponModTier = Mathf.Clamp(newTier, 1, WeaponUpgradeSystem.MaxTier);
        RecalculateCombatStats();
        currentHealth = Mathf.Clamp(Mathf.Round(maxHealth * hpRatio), 1f, maxHealth);
        currentShield = shield > 0f ? Mathf.Clamp(Mathf.Round(shield * shRatio), 0f, shield) : 0f;
        RefreshWeaponSkinAndAura2D();
        UpdateHealthBarVisual();
        if (IsSelected && rangeCircle != null && rangeCircle.enabled) UpdateRangeCircle();

        if (broadcast && PhotonNetwork.InRoom)
        {
            NetEvents.RaiseReliable(NetEvents.SoldierModSync, new object[] { netId, (int)weaponMod, weaponModTier });
        }
    }

    private void RecalculateCombatStats()
    {
        switch (soldierType)
        {
            case SoldierType.Spear:
                maxHealth = 115f;
                shield = 0f;
                damage = 13f;
                attackRange = 1.9f;
                attackCooldown = 1.85f;
                moveSpeed = 3.3f;
                break;

            case SoldierType.Shield:
                maxHealth = 175f;
                shield = 55f;
                damage = 9f;
                attackRange = 1.35f;
                attackCooldown = 2.0f;
                moveSpeed = 2.75f;
                break;

            case SoldierType.Sword:
                maxHealth = 110f;
                shield = 0f;
                damage = 15f;
                attackRange = 1.45f;
                attackCooldown = 1.4f;
                moveSpeed = 3.6f;
                break;

            case SoldierType.Bow:
                maxHealth = 80f;
                shield = 0f;
                damage = 16f;
                attackRange = 13.5f;
                attackCooldown = 2.15f;
                moveSpeed = 3.15f;
                break;
        }

        float matMult = GetWeaponMaterialMultiplier(weaponMaterial);
        var spec = Stats(weaponMod, weaponModTier);
        maxHealth = Mathf.Max(25f, Mathf.Round(maxHealth * matMult * spec.hpMult));
        damage = Mathf.Max(3f, Mathf.Round(damage * matMult * spec.damageMult));
        shield = shield > 0f ? Mathf.Max(0f, Mathf.Round(shield * matMult * spec.shieldMult)) : 0f;
        attackRange = Mathf.Max(1.1f, attackRange * spec.rangeMult);
        attackCooldown = Mathf.Clamp(attackCooldown * spec.cooldownMult, 0.55f, 4.0f);
        moveSpeed = Mathf.Clamp(moveSpeed * spec.moveSpeedMult, 1.4f, 6.0f);
    }

    private void Start()
    {
        if (!initialized)
        {
            if (ownerActorNumber <= 0)
            {
                ownerActorNumber = team == Team.Player ? NetEvents.LocalActorNumber : 99;
            }
            if (netId <= 0)
            {
                netId = NetEvents.AllocateNetId();
            }
            soldierByNetId[netId] = this;
            ApplyStatsAndVisuals();
            initialized = true;
        }

        lastSyncedPos = transform.position;
        networkTargetPos = transform.position;
    }

    private void ApplyStatsAndVisuals()
    {
        RecalculateCombatStats();
        currentHealth = maxHealth;
        currentShield = shield;

        // Normalize visual sprite on a dedicated UnitBody child so lunge, walk bob,
        // bow draw & death topple animate smoothly without moving colliders or HP bars!
        SpriteRenderer rootSr = GetComponent<SpriteRenderer>();
        if (bodyVisualTransform == null)
        {
            GameObject bodyGO = new GameObject("UnitBody");
            bodyGO.transform.SetParent(transform, false);
            bodyGO.transform.localPosition = Vector3.zero;
            bodyGO.transform.localScale = Vector3.one;
            bodyVisualTransform = bodyGO.transform;
            spriteRenderer = bodyGO.AddComponent<SpriteRenderer>();
            if (rootSr != null)
            {
                rootSr.sprite = null;
                rootSr.enabled = false;
                rootSr.forceRenderingOff = true;
            }
        }
        spriteRenderer.sortingOrder = 21;

        Sprite desired = GetSpriteForType(soldierType);
        if (desired != null) spriteRenderer.sprite = desired;
        string visualRole = soldierType switch
        {
            SoldierType.Spear => "Spearman",
            SoldierType.Shield => "Shieldbearer",
            SoldierType.Sword => "Swordsman",
            SoldierType.Bow => "Archer",
            _ => null
        };
        spriteAnimation = visualRole != null ? UnitSpriteAnimation.Create(spriteRenderer, visualRole) : null;

        if (spriteRenderer.sprite != null)
        {
            float maxDim = Mathf.Max(spriteRenderer.sprite.bounds.size.x, spriteRenderer.sprite.bounds.size.y);
            float desiredSize = soldierType == SoldierType.Shield ? 0.78f : 0.74f;
            float scale = maxDim > 0.01f ? (desiredSize / maxDim) : 0.74f;
            transform.localScale = new Vector3(scale, scale, 1f);
        }

        Color teamColor = PlayerColorUtility.GetColorForActor(ownerActorNumber, IsOwnedByLocalPlayer);
        ApplyTeamColor(teamColor);

        defensiveAnchor = transform.position;
        hasDefensiveAnchor = true;
        walkAnimPhase = Random.Range(0f, 6.28f);

        EnsureVisualAttachments(teamColor);
        RefreshWeaponSkinAndAura2D();
        UpdateHealthBarVisual();
    }

    private Sprite GetSpriteForType(SoldierType type)
    {
        switch (type)
        {
            case SoldierType.Spear:  return spearSprite  != null ? spearSprite  : UITheme.LoadCachedSprite("Textures/speersoldat");
            case SoldierType.Shield: return shieldSprite != null ? shieldSprite : UITheme.LoadCachedSprite("Textures/schildsoldat");
            case SoldierType.Sword:  return swordSprite  != null ? swordSprite  : UITheme.LoadCachedSprite("Textures/schwertkämpfer");
            case SoldierType.Bow:    return bowSprite    != null ? bowSprite    : UITheme.LoadCachedSprite("Textures/bogensoldat");
            default:                 return UITheme.LoadCachedSprite("Textures/speersoldat");
        }
    }

    public static float GetWeaponMaterialMultiplier(WeaponMaterial mat)
    {
        switch (mat)
        {
            case WeaponMaterial.Wood:  return 0.78f;
            case WeaponMaterial.Stone: return 1.00f;
            case WeaponMaterial.Gold:  return 1.25f;
            case WeaponMaterial.Iron:  return 1.50f;
            default:                   return 1.00f;
        }
    }

    public static string GetGermanTypeName(SoldierType t)
    {
        switch (t)
        {
            case SoldierType.Spear:  return "Speerkämpfer";
            case SoldierType.Shield: return "Schildträger";
            case SoldierType.Sword:  return "Schwertkämpfer";
            case SoldierType.Bow:    return "Bogenschütze";
            default:                 return "Soldat";
        }
    }

    // ── Main Update Loop ─────────────────────────────────────────────────────

    private void Update()
    {
        if (IsDead)
        {
            if (!IslesView.IsActive3D && skin2D != null && spriteAnimation != null)
            {
                skin2D.UpdateVisual(spriteAnimation.Facing, false, 0f, false, walkAnimPhase, 1f - spriteAnimation.DeathFade);
            }
            if (spriteAnimation == null || spriteAnimation.AdvanceDeath(Time.deltaTime)) Destroy(gameObject);
            return;
        }
        if (isEmbarked) return;

        movedThisFrame = false;

        // Remote soldiers: smooth network interpolation only (NEVER run local AI or re-broadcast!)
        if (!IsOwnedByLocalPlayer && !isLocalAI)
        {
            UpdateStatusEffects(simulateDamage: HasDeathAuthority);
            if (hasNetworkTargetPos)
            {
                Vector2 cur = transform.position;
                Vector2 next;
                if (snapNextNetworkPos || Vector2.Distance(cur, networkTargetPos) > 12f)
                {
                    snapNextNetworkPos = false;
                    next = networkTargetPos;
                }
                else
                {
                    next = Vector2.Lerp(cur, networkTargetPos, Mathf.Min(1f, Time.deltaTime * 12f));
                }
                if ((next - cur).sqrMagnitude > 0.0004f) movedThisFrame = true;
                if (movedThisFrame && spriteAnimation?.IsPlayingAction != true) FacePoint(networkTargetPos);
                MoveBody(next);
            }
            UpdateHitFlashAndLunge();
            return;
        }

        UpdateStatusEffects(simulateDamage: true);
        if (IsDead) return;

        // Shield regeneration out of combat (after 6s without damage)
        if (shield > 0f && currentShield < shield && Time.time - lastDamageTakenTime >= 6f)
        {
            float regenMult = Stats(weaponMod, weaponModTier).shieldRegenMult;
            currentShield = Mathf.Min(shield, currentShield + 4.5f * regenMult * Time.deltaTime);
            UpdateHealthBarVisual();
        }

        // HP regeneration out of combat (boosted 2.8x when player has Fruits "wüstenfrucht"!)
        UpdateHealthRegeneration();

        CleanupInvalidTargets();

        // Pure Move order obeys retreat immediately without getting locked in combat!
        if (isExplicitMoveOrder && hasMoveDestination)
        {
            FollowCurrentPath();
            ApplySoftSeparation();
            UpdateHitFlashAndLunge();
            return;
        }

        // Scan for threats periodically (4Hz instead of every frame)
        if (!isFocusTargetOrder && Time.time >= nextTargetScanTime)
        {
            // Give each soldier a stable phase so a slow frame cannot synchronize the army.
            float phase = ((netId * 7) & 15) * (ScanInterval / 16f);
            float now = Time.time;
            nextTargetScanTime = now + (ScanInterval - Mathf.Repeat(now - phase, ScanInterval));
            AcquireBestTarget();
        }

        // Execute combat against highest-priority target: Soldier -> Ship -> Building -> Villager
        if (attackTarget != null || villagerTarget != null)
        {
            HandleCombatVsUnit(attackTarget != null ? attackTarget.Position2D : (Vector2)villagerTarget.transform.position);
            ApplySoftSeparation();
            UpdateHitFlashAndLunge();
            return;
        }

        if (attackShipTarget != null)
        {
            HandleCombatVsShip();
            ApplySoftSeparation();
            UpdateHitFlashAndLunge();
            return;
        }

        if (attackBuildingTarget != null)
        {
            HandleCombatVsBuilding();
            ApplySoftSeparation();
            UpdateHitFlashAndLunge();
            return;
        }

        // No combat target -> resume Attack-Move, Patrol, or Defensive anchor if we finished chasing!
        if (wasChasing)
        {
            wasChasing = false;
            if (hasAttackMoveDestination) SetPath(attackMoveDestination);
            else if (hasPatrolOrder) SetPath(patrolGoingToB ? patrolPointB : patrolPointA);
            else if (stance == SoldierStance.Defensive && hasDefensiveAnchor && Vector2.Distance(Position2D, defensiveAnchor) > 2.5f)
                SetPath(defensiveAnchor);
        }
        FollowCurrentPath();
        ApplySoftSeparation();
        UpdateHitFlashAndLunge();
    }

    // ── Target Acquisition & Tactical Counters ───────────────────────────────

    private void CleanupInvalidTargets()
    {
        if (attackTarget != null && (attackTarget.IsDead || attackTarget.isEmbarked || !attackTarget.gameObject.activeInHierarchy))
        {
            attackTarget = null;
            if (isFocusTargetOrder) isFocusTargetOrder = false;
        }
        if (attackBuildingTarget != null && (attackBuildingTarget.currentHP <= 0 || !attackBuildingTarget.gameObject.activeInHierarchy || !IsHostileTo(attackBuildingTarget)))
        {
            attackBuildingTarget = null;
            if (isFocusTargetOrder) isFocusTargetOrder = false;
        }
        if (attackShipTarget != null && (attackShipTarget.currentHP <= 0 || !attackShipTarget.gameObject.activeInHierarchy || !IsHostileTo(attackShipTarget)))
        {
            attackShipTarget = null;
            if (isFocusTargetOrder) isFocusTargetOrder = false;
        }

        if (villagerTarget != null && !villagerTarget.CanBeAttackedBy(ownerActorNumber))
            villagerTarget = null;

        // A destroyed Unity object may already compare equal to null.
        if (isFocusTargetOrder && attackTarget == null && attackShipTarget == null &&
            attackBuildingTarget == null && villagerTarget == null)
        {
            isFocusTargetOrder = false;
            nextTargetScanTime = 0f;
        }

        // Leash Defensive stance back to guard post so defenders don't wander off the map
        if (stance == SoldierStance.Defensive && !isFocusTargetOrder && !attackMoveEnabled && !hasPatrolOrder &&
            hasDefensiveAnchor && Vector2.Distance(Position2D, defensiveAnchor) > attackRange + 9f)
        {
            villagerTarget = null;
            attackTarget = null;
            attackShipTarget = null;
            attackBuildingTarget = null;
        }
    }

    private float GetAggroSearchRadius()
    {
        if (stance == SoldierStance.HoldPosition) return attackRange;
        if (stance == SoldierStance.Aggressive || attackMoveEnabled || hasPatrolOrder) return attackRange + 9f;
        return attackRange + 5f; // Defensive
    }

    private void AcquireBestTarget()
    {
        Vector2 origin = Position2D;
        float searchRadius = GetAggroSearchRadius();
        float radiusSq = searchRadius * searchRadius;
        // Only query fog for candidates that could improve the nearest visible target.
        attackTarget = null;
        attackShipTarget = null;
        attackBuildingTarget = null;
        villagerTarget = null;

        // 1. Hostile Soldiers (highest priority, respects Fog of War & embarked state!)
        Soldier bestSol = null;
        float bestSolDistSq = float.MaxValue;
        var candidates = SoldierGrid.Nearby(origin, searchRadius, true, ownerActorNumber);
        for (int i = 0; i < candidates.Count; i++)
        {
            Soldier s = candidates[i];
            if (s == null || s == this || s.IsDead || s.isEmbarked || !s.gameObject.activeInHierarchy) continue;
            if (!IsHostileTo(s)) continue;
            Vector2 targetPos = s.Position2D;
            float distanceSq = (targetPos - origin).sqrMagnitude;
            if (distanceSq > radiusSq || distanceSq >= bestSolDistSq) continue;
            if (!isLocalAI && !FogProjector.IsVisible(targetPos)) continue;

            bestSolDistSq = distanceSq;
            bestSol = s;
        }
        if (bestSol != null)
        {
            attackTarget = bestSol;
            attackShipTarget = null;
            attackBuildingTarget = null;
            return;
        }

        // 2. Hostile Ships within range (respects Fog of War!)
        Ship bestShip = null;
        float bestShipDistSq = float.MaxValue;
        for (int i = 0; i < Ship.ActiveShips.Count; i++)
        {
            Ship sh = Ship.ActiveShips[i];
            if (sh == null || !sh.gameObject.activeInHierarchy || sh.currentHP <= 0) continue;
            if (!IsHostileTo(sh)) continue;
            Vector2 targetPos = sh.transform.position;
            float distanceSq = (targetPos - origin).sqrMagnitude;
            if (distanceSq > radiusSq || distanceSq >= bestShipDistSq) continue;
            if (!isLocalAI && !FogProjector.IsVisible(targetPos)) continue;

            bestShipDistSq = distanceSq;
            bestShip = sh;
        }
        if (bestShip != null)
        {
            attackShipTarget = bestShip;
            attackBuildingTarget = null;
            return;
        }

        // 3. Hostile Buildings (measured to footprint edge, respects Fog of War!)
        BuildingInstance bestBld = null;
        float bestBldDistSq = float.MaxValue;
        for (int i = 0; i < BuildingInstance.AllBuildings.Count; i++)
        {
            BuildingInstance b = BuildingInstance.AllBuildings[i];
            if (b == null || !b.gameObject.activeInHierarchy || b.currentHP <= 0) continue;
            if (!IsHostileTo(b)) continue;
            float distanceSq = (b.GetClosestPointOnFootprint(origin) - origin).sqrMagnitude;
            if (distanceSq > radiusSq || distanceSq >= bestBldDistSq) continue;
            if (b.GetComponent<Ship>() != null) continue;
            Vector2 targetPos = b.transform.position;
            if (!isLocalAI && !FogProjector.IsVisible(targetPos)) continue;

            bestBldDistSq = distanceSq;
            bestBld = b;
        }
        attackBuildingTarget = bestBld;
        if (bestBld == null && VillagerManager.Instance != null)
            villagerTarget = VillagerManager.Instance.FindEnemyNear(origin, searchRadius, ownerActorNumber);
    }

    private void HandleCombatVsUnit(Vector2 targetPos)
    {
        float dist = Vector2.Distance(Position2D, targetPos);
        if (dist <= attackRange)
        {
            FacePoint(targetPos);
            if (Time.time >= lastAttackTime + EffectiveAttackCooldown)
            {
                lastAttackTime = Time.time;
                PerformUnitAttack(attackTarget, villagerTarget);
            }
        }
        else if (stance != SoldierStance.HoldPosition && (isFocusTargetOrder || dist <= GetAggroSearchRadius() + 3f))
        {
            ChasePoint(targetPos);
        }
        else
        {
            attackTarget = null;
            villagerTarget = null;
            isFocusTargetOrder = false;
        }
    }

    private void HandleCombatVsShip()
    {
        float dist = Vector2.Distance(Position2D, attackShipTarget.transform.position);
        float effectiveRange = attackRange + 1.0f;
        if (dist <= effectiveRange)
        {
            FacePoint(attackShipTarget.transform.position);
            if (Time.time >= lastAttackTime + EffectiveAttackCooldown)
            {
                lastAttackTime = Time.time;
                PerformAttackOnShip(attackShipTarget);
            }
        }
        else if (stance != SoldierStance.HoldPosition && (isFocusTargetOrder || dist <= GetAggroSearchRadius() + 3f))
        {
            BuildingInstance shipBi = attackShipTarget.GetComponent<BuildingInstance>();
            Vector2 shoreTarget = shipBi != null
                ? shipBi.GetNearestWalkableAccessPoint(Position2D)
                : (Vector2)attackShipTarget.transform.position;
            ChasePoint(shoreTarget);
        }
        else
        {
            attackShipTarget = null;
        }
    }

    private void HandleCombatVsBuilding()
    {
        Vector2 edgePoint = attackBuildingTarget.GetClosestPointOnFootprint(Position2D);
        float dist = Vector2.Distance(Position2D, edgePoint);
        if (dist <= attackRange + 0.35f)
        {
            FacePoint(edgePoint);
            if (Time.time >= lastAttackTime + EffectiveAttackCooldown)
            {
                lastAttackTime = Time.time;
                PerformAttackOnBuilding(attackBuildingTarget, edgePoint);
            }
        }
        else if (stance != SoldierStance.HoldPosition && (isFocusTargetOrder || dist <= GetAggroSearchRadius() + 3f))
        {
            ChasePoint(edgePoint);
        }
        else
        {
            attackBuildingTarget = null;
        }
    }

    private float ComputeCounterMultiplier(Soldier target, out bool isCounter)
    {
        isCounter = false;
        if (target == null) return 1f;

        // Spear counters Shield (Armor Pierce; Halberd shreds shields even harder!)
        if (soldierType == SoldierType.Spear && target.soldierType == SoldierType.Shield)
        {
            isCounter = true;
            float baseMult = 1.35f;
            if (target.currentShield > 0f) baseMult *= Stats(weaponMod, weaponModTier).shieldDamageMult;
            return baseMult;
        }
        // Sword counters Spear
        if (soldierType == SoldierType.Sword && target.soldierType == SoldierType.Spear) { isCounter = true; return 1.35f; }
        // Bow counters Sword
        if (soldierType == SoldierType.Bow && target.soldierType == SoldierType.Sword) { isCounter = true; return 1.25f; }
        // Shield resists Bow arrows (Fortress Tower-Shield blocks even more at higher tiers!)
        if (soldierType == SoldierType.Bow && target.soldierType == SoldierType.Shield)
        {
            float ov = Stats(target.weaponMod, target.weaponModTier).arrowResistOverride;
            return ov > 0f ? ov : 0.60f;
        }

        return 1f;
    }

    private void PerformUnitAttack(Soldier soldier, Villager resident)
    {
        Transform target = soldier != null ? soldier.transform : resident.transform;
        PlayAttackAnimation(target.position);
        bool isCounter = false;
        float mult = soldier != null ? ComputeCounterMultiplier(soldier, out isCounter) : 1f;
        lastAttackWasCounter = isCounter;
        float finalDmg = Mathf.Round(damage * mult * WorldEventSystem.GetDamageMultiplier(IsOwnedByLocalPlayer));
        int attackerActor = ownerActorNumber;
        WeaponMod activeMod = weaponMod;
        int activeTier = weaponModTier;
        Vector3 initialTargetPos = target.position;
        bool isMelee = soldierType != SoldierType.Bow;

        void ApplyHit()
        {
            if (soldier != null && !soldier.IsDead && !soldier.isEmbarked)
            {
                soldier.TakeDamage(finalDmg, attackerActor, isCounter, Position2D);
                if (activeMod != WeaponMod.None && !soldier.IsDead)
                {
                    soldier.ApplyWeaponModStatus(activeMod, activeTier, attackerActor, broadcast: true);
                }
                // Thorns Shield reflects melee damage back to the attacker!
                if (isMelee && !IsDead)
                {
                    float reflect = Stats(soldier.weaponMod, soldier.weaponModTier).meleeReflectFraction;
                    if (reflect > 0.01f)
                    {
                        float reflDmg = Mathf.Max(2f, Mathf.Round(finalDmg * reflect));
                        TakeDamage(reflDmg, soldier.ownerActorNumber, false, soldier.Position2D);
                        CombatVFX.SpawnStatusEffectTick(transform.position, new Color(1f, 0.78f, 0.25f, 0.92f), isRing: true);
                    }
                }
            }
            else if (resident != null)
            {
                resident.TakeDamage(finalDmg, attackerActor);
            }
        }

        if (soldierType == SoldierType.Bow)
        {
            attackPunchTimer = 0.26f;
            StartCoroutine(DelayedRangedRelease(0.24f, target, initialTargetPos, ApplyHit));
        }
        else
        {
            StartCoroutine(DelayedMeleeStrike(0.16f, target, initialTargetPos, isCounter, ApplyHit));
        }
    }

    private void PerformAttackOnShip(Ship target)
    {
        PlayAttackAnimation(target.transform.position);
        var spec = Stats(weaponMod, weaponModTier);
        float mult = (soldierType == SoldierType.Spear ? 1.25f : 1.0f) * spec.shipDamageMult;
        lastAttackWasCounter = soldierType == SoldierType.Spear || spec.shipDamageMult > 1.2f;
        int finalDmg = Mathf.Max(1, Mathf.RoundToInt(damage * mult * WorldEventSystem.GetDamageMultiplier(IsOwnedByLocalPlayer)));
        int attackerActor = ownerActorNumber;
        Vector3 initialTargetPos = target.transform.position;

        if (soldierType == SoldierType.Bow)
        {
            attackPunchTimer = 0.26f;
            StartCoroutine(DelayedRangedRelease(0.24f, target.transform, initialTargetPos, () =>
            {
                if (target != null && target.currentHP > 0) target.TakeDamage(finalDmg, attackerActor);
            }));
        }
        else
        {
            StartCoroutine(DelayedMeleeStrike(0.16f, target.transform, initialTargetPos, lastAttackWasCounter, () =>
            {
                if (target != null && target.currentHP > 0) target.TakeDamage(finalDmg, attackerActor);
            }));
        }
    }

    private void PerformAttackOnBuilding(BuildingInstance target, Vector2 impactPoint)
    {
        PlayAttackAnimation(impactPoint);
        var spec = Stats(weaponMod, weaponModTier);
        // Swords excel at raiding/sieging buildings (+35%), Fire Arrows & Flame Swords burn structures!
        float mult = (soldierType == SoldierType.Sword ? 1.35f : 1.0f) * spec.buildingDamageMult;
        lastAttackWasCounter = soldierType == SoldierType.Sword || spec.buildingDamageMult > 1.2f;
        int finalDmg = Mathf.Max(1, Mathf.RoundToInt(damage * mult * WorldEventSystem.GetDamageMultiplier(IsOwnedByLocalPlayer)));
        int attackerActor = ownerActorNumber;
        Vector3 hitPos = new Vector3(impactPoint.x, impactPoint.y, -0.25f);

        if (soldierType == SoldierType.Bow)
        {
            attackPunchTimer = 0.26f;
            StartCoroutine(DelayedRangedRelease(0.24f, null, hitPos, () =>
            {
                if (target != null && target.currentHP > 0) target.TakeDamage(finalDmg, attackerActor);
            }));
        }
        else
        {
            StartCoroutine(DelayedMeleeStrike(0.16f, null, hitPos, lastAttackWasCounter, () =>
            {
                if (target != null && target.currentHP > 0) target.TakeDamage(finalDmg, attackerActor);
            }));
        }
    }

    private System.Collections.IEnumerator DelayedMeleeStrike(float windup, Transform liveTarget, Vector3 fallbackPos, bool isCounter, System.Action applyHit)
    {
        isWindingUpAttack = true;
        yield return new WaitForSeconds(windup);
        isWindingUpAttack = false;
        if (IsDead || isEmbarked || !gameObject.activeInHierarchy) yield break;

        Vector3 strikePos = (liveTarget != null && liveTarget.gameObject.activeInHierarchy) ? liveTarget.position : fallbackPos;
        FacePoint(strikePos);
        TriggerLunge(strikePos);
        AudioManager.Instance?.PlayMeleeSound(transform.position);
        CombatVFX.SpawnMeleeSlash(transform.position, strikePos, soldierType, isCounter, weaponMod);
        if (PhotonNetwork.InRoom)
        {
            NetEvents.RaiseUnreliable(NetEvents.MeleeSlashVfx, new object[]
            {
                transform.position.x, transform.position.y,
                strikePos.x, strikePos.y,
                (int)soldierType, isCounter, netId, (int)weaponMod
            });
        }
        applyHit?.Invoke();
    }

    private System.Collections.IEnumerator DelayedRangedRelease(float drawDelay, Transform liveTarget, Vector3 fallbackPos, System.Action applyHit)
    {
        isWindingUpAttack = true;
        yield return new WaitForSeconds(drawDelay);
        isWindingUpAttack = false;
        if (IsDead || isEmbarked || !gameObject.activeInHierarchy) yield break;

        Vector3 from = transform.position + Vector3.up * 0.22f;
        Vector3 to = (liveTarget != null && liveTarget.gameObject.activeInHierarchy) ? liveTarget.position : fallbackPos;
        FacePoint(to);
        bool fireBolt = WeaponUpgradeSystem.IsFireMod(weaponMod);
        IslesView.SpawnBowRelease3D(Position2D, to, weaponMod);
        ArrowProjectile.SpawnWithImpact(from, to, liveTarget, applyHit, isCannon: false, isFireBolt: fireBolt, mod: weaponMod);
        AudioManager.Instance?.PlayBowSound(transform.position);
        if (PhotonNetwork.InRoom)
        {
            NetEvents.RaiseUnreliable(NetEvents.SoldierAttackVfx, new object[] { from.x, from.y, to.x, to.y, false, fireBolt, netId, (int)weaponMod });
        }
    }

    public void ApplyWeaponModStatus(WeaponMod sourceMod, int sourceTier, int attackerActor, bool broadcast)
    {
        if (IsDead || sourceMod == WeaponMod.None) return;
        var s = Stats(sourceMod, sourceTier);
        bool applied = false;

        if (s.burnDuration > 0f && s.burnDps > 0f)
        {
            burnTimer = Mathf.Max(burnTimer, s.burnDuration);
            burnDps = Mathf.Max(burnDps, s.burnDps);
            burnAttacker = attackerActor;
            applied = true;
        }
        if (s.poisonDuration > 0f && s.poisonDps > 0f)
        {
            poisonTimer = Mathf.Max(poisonTimer, s.poisonDuration);
            poisonDps = Mathf.Max(poisonDps, s.poisonDps);
            poisonAttacker = attackerActor;
            applied = true;
        }
        if (s.bleedDuration > 0f && s.bleedDps > 0f)
        {
            bleedTimer = Mathf.Max(bleedTimer, s.bleedDuration);
            bleedDps = Mathf.Max(bleedDps, s.bleedDps);
            bleedAttacker = attackerActor;
            applied = true;
        }
        if (s.chillDuration > 0f)
        {
            chillTimer = Mathf.Max(chillTimer, s.chillDuration);
            CombatVFX.SpawnStatusEffectTick(transform.position, new Color(0.45f, 0.92f, 1f, 0.88f), isRing: true);
            applied = true;
        }
        if (s.armorBreakDuration > 0f)
        {
            armorBreakTimer = Mathf.Max(armorBreakTimer, s.armorBreakDuration);
            CombatVFX.SpawnStatusEffectTick(transform.position, new Color(0.84f, 0.54f, 1f, 0.90f), isRing: true);
            applied = true;
        }

        if (applied && broadcast && PhotonNetwork.InRoom)
        {
            NetEvents.RaiseUnreliable(NetEvents.SoldierStatusSync, new object[] { netId, (int)sourceMod, attackerActor, sourceTier });
        }
    }

    private void UpdateStatusEffects(bool simulateDamage)
    {
        float dt = Time.deltaTime;
        bool anyVisual = false;

        if (chillTimer > 0f) { chillTimer = Mathf.Max(0f, chillTimer - dt); anyVisual = true; }
        if (armorBreakTimer > 0f) { armorBreakTimer = Mathf.Max(0f, armorBreakTimer - dt); anyVisual = true; }

        if (burnTimer > 0f)
        {
            burnTimer = Mathf.Max(0f, burnTimer - dt);
            anyVisual = true;
            if (simulateDamage)
            {
                burnTickAcc += dt;
                if (burnTickAcc >= 0.65f)
                {
                    burnTickAcc -= 0.65f;
                    TakeDamage(Mathf.Max(1f, Mathf.Round(burnDps * 0.65f)), burnAttacker, false);
                }
            }
        }
        if (poisonTimer > 0f && !IsDead)
        {
            poisonTimer = Mathf.Max(0f, poisonTimer - dt);
            anyVisual = true;
            if (simulateDamage)
            {
                poisonTickAcc += dt;
                if (poisonTickAcc >= 0.75f)
                {
                    poisonTickAcc -= 0.75f;
                    TakeDamageBypassShield(Mathf.Max(1f, Mathf.Round(poisonDps * 0.75f)), poisonAttacker);
                }
            }
        }
        if (bleedTimer > 0f && !IsDead)
        {
            bleedTimer = Mathf.Max(0f, bleedTimer - dt);
            anyVisual = true;
            if (simulateDamage)
            {
                bleedTickAcc += dt;
                if (bleedTickAcc >= 0.65f)
                {
                    bleedTickAcc -= 0.65f;
                    TakeDamage(Mathf.Max(1f, Mathf.Round(bleedDps * 0.65f)), bleedAttacker, false);
                }
            }
        }

        if (anyVisual && !IsDead)
        {
            statusVfxTimer -= dt;
            if (statusVfxTimer <= 0f)
            {
                statusVfxTimer = 0.38f;
                if (burnTimer > 0f) CombatVFX.SpawnStatusEffectTick(transform.position, new Color(1f, 0.52f, 0.12f, 0.90f));
                if (poisonTimer > 0f) CombatVFX.SpawnStatusEffectTick(transform.position, new Color(0.26f, 0.94f, 0.38f, 0.88f));
                if (bleedTimer > 0f) CombatVFX.SpawnStatusEffectTick(transform.position, new Color(0.95f, 0.16f, 0.24f, 0.90f));
                if (chillTimer > 0f) CombatVFX.SpawnStatusEffectTick(transform.position, new Color(0.45f, 0.92f, 1f, 0.85f));
            }
        }
    }

    private void TakeDamageBypassShield(float amount, int attackerActor)
    {
        if (IsDead || amount <= 0f) return;
        lastDamageTakenTime = Time.time;
        currentHealth = Mathf.Max(0f, currentHealth - amount);
        UpdateHealthBarVisual();
        FloatingCombatText.Spawn(transform.position + Vector3.up * 0.55f, $"-{Mathf.RoundToInt(amount)}", new Color(0.32f, 0.95f, 0.42f), 0.10f);
        if (PhotonNetwork.InRoom)
        {
            NetEvents.RaiseReliable(NetEvents.SoldierDamage, new object[] { netId, amount, attackerActor });
        }
        if (currentHealth <= 0f && HasDeathAuthority) Die(broadcast: true);
    }

    // ── Out-of-Combat Regeneration & Fruit Boost ─────────────────────────────

    private void UpdateHealthRegeneration()
    {
        if (currentHealth >= maxHealth || Time.time - lastDamageTakenTime < RegenOutOfCombatDelay)
        {
            regenVfxTimer = 0f;
            regenDisplayedAmount = 0f;
            return;
        }

        bool hasFruit = IsOwnedByLocalPlayer && ResourceManager.Instance != null && ResourceManager.Instance.HasResource("wüstenfrucht", 1);
        float rate = (hasFruit ? FruitBoostRegenPerSec : BaseRegenPerSec) * WorldEventSystem.GetHealMultiplier();
        if (poisonTimer > 0f) rate *= 0.25f; // Poison cuts healing by 75%!
        float healed = Mathf.Min(maxHealth - currentHealth, rate * Time.deltaTime);
        if (healed <= 0f) return;

        currentHealth += healed;
        regenDisplayedAmount += healed;
        UpdateHealthBarVisual();

        if (hasFruit)
        {
            fruitHealAccumulator += healed;
            while (fruitHealAccumulator >= HpPerFruitConsumed && ResourceManager.Instance.HasResource("wüstenfrucht", 1))
            {
                fruitHealAccumulator -= HpPerFruitConsumed;
                ResourceManager.Instance.SpendResource("wüstenfrucht", 1);
            }
        }

        regenVfxTimer += Time.deltaTime;
        if (regenVfxTimer >= 1.05f || currentHealth >= maxHealth)
        {
            regenVfxTimer = 0f;
            int shown = Mathf.Max(1, Mathf.RoundToInt(regenDisplayedAmount));
            regenDisplayedAmount = 0f;

            CombatVFX.SpawnHealSparkles(transform.position, hasFruit);
            Color healCol = hasFruit ? new Color(1f, 0.56f, 0.80f, 1f) : UITheme.TextPositive;
            string healLabel = hasFruit ? $"+{shown} [Frucht]" : $"+{shown}";
            FloatingCombatText.Spawn(transform.position + Vector3.up * 0.65f, healLabel, healCol);

            if (PhotonNetwork.InRoom)
            {
                NetEvents.RaiseUnreliable(NetEvents.SoldierHeal, new object[] { netId, currentHealth, hasFruit });
            }
        }
    }

    public void ApplyNetworkHeal(float newHp, bool fruitBoosted)
    {
        if (IsDead) return;
        currentHealth = Mathf.Clamp(newHp, 1f, maxHealth);
        UpdateHealthBarVisual();
        CombatVFX.SpawnHealSparkles(transform.position, fruitBoosted);
    }

    // ── Damage & Death (Authoritative + Synced) ──────────────────────────────

    public void TakeDamage(float amount) => TakeDamage(amount, -1, false, default);

    public void TakeDamage(float amount, int attackerActor, bool isCounter = false, Vector2 attackerPos = default)
    {
        if (IsDead || amount <= 0f) return;

        if (attackerPos != default)
        {
            Vector2 dir = Position2D - attackerPos;
            lastHitFromDir = dir.sqrMagnitude > 0.001f ? dir.normalized : Vector2.zero;
        }
        else
        {
            lastHitFromDir = spriteAnimation != null ? -spriteAnimation.Heading : Vector2.down;
        }

        ApplyDamageLocal(amount, isCounter);

        if (PhotonNetwork.InRoom)
        {
            NetEvents.RaiseReliable(NetEvents.SoldierDamage, new object[] { netId, amount, attackerActor });
        }

        if (currentHealth <= 0f && HasDeathAuthority) Die(broadcast: true);
    }

    public void ApplyNetworkDamage(float amount, int attackerActor)
    {
        if (IsDead || amount <= 0f) return;
        ApplyDamageLocal(amount, false);
        if (currentHealth <= 0f && HasDeathAuthority) Die(broadcast: true);
    }

    public void SetHealthDirect(float hp)
    {
        currentHealth = Mathf.Clamp(hp, 1f, maxHealth);
        UpdateHealthBarVisual();
    }

    private void ApplyDamageLocal(float amount, bool isCounter)
    {
        lastDamageTakenTime = Time.time;
        hitFlashTimer = 0.16f;
        if (armorBreakTimer > 0f) amount = Mathf.Round(amount * 1.25f);

        float remaining = amount;
        if (currentShield > 0f)
        {
            float absorbed = Mathf.Min(currentShield, remaining);
            currentShield -= absorbed;
            remaining -= absorbed;
            if (absorbed > 0f)
            {
                shieldFlashTimer = 0.22f;
                CombatVFX.SpawnShieldBlock(transform.position);
                if (soldierType == SoldierType.Shield && spriteAnimation?.IsPlayingAction == false)
                    spriteAnimation.Play("Guard");
            }
        }

        if (remaining > 0f)
        {
            currentHealth = Mathf.Max(0f, currentHealth - remaining);
        }

        UpdateHealthBarVisual();

        string dmgText = isCounter ? $"-{Mathf.RoundToInt(amount)}!" : $"-{Mathf.RoundToInt(amount)}";
        Color col = isCounter ? UITheme.AccentGold : (remaining <= 0f ? new Color(0.45f, 0.85f, 1f) : UITheme.TextNegative);
        FloatingCombatText.Spawn(transform.position + Vector3.up * 0.55f, dmgText, col, isCounter ? 0.135f : 0.11f);

        // Subtle tactile punch on heavy counter-blows in view!
        if (isCounter && Camera.main != null && Vector2.Distance(Camera.main.transform.position, transform.position) < 26f)
        {
            CameraController.Instance?.AddShake(0.08f, 0.10f);
        }
    }

    // Only the owner simulates regeneration and knows the final facing.
    private bool HasDeathAuthority => !PhotonNetwork.InRoom || IsOwnedByLocalPlayer ||
        (PhotonNetwork.IsMasterClient && PhotonNetwork.CurrentRoom.GetPlayer(ownerActorNumber) == null);

    public void ApplyNetworkDeath(object[] data)
    {
        if (IsDead) return;
        float elapsed = data.Length >= 5 ? NetEvents.ApplyDeathPose(data, transform) : 0f;
        Die(false, data.Length >= 5 ? data[1] as string : null, elapsed);
    }

    private void Die(bool broadcast, string facing = null, float elapsed = 0f)
    {
        if (IsDead || (isEmbarked && broadcast)) return;
        IsDead = true;
        currentHealth = 0f;
        StopOrders();
        SetSelected(false);

        if (ActiveSoldiers.Remove(this)) SoldierGrid.Removed(this);
        if (netId > 0 && soldierByNetId.TryGetValue(netId, out Soldier cur) && cur == this)
            soldierByNetId.Remove(netId);

        if (!isEmbarked)
        {
            CombatVFX.SpawnUnitDeathBurst(transform.position, PlayerColorUtility.GetColorForActor(ownerActorNumber, IsOwnedByLocalPlayer));
        }

        if (IsOwnedByLocalPlayer && Player_UI.Instance != null)
        {
            Player_UI.Instance.AddResource("soldaten", -1);
        }
        else if (isLocalAI)
        {
            IslandWarlordAI.NotifyAISoldierDied(this);
        }

        SelectionManager.Instance?.NotifySoldierDestroyed(this);

        if (broadcast && PhotonNetwork.InRoom)
        {
            NetEvents.RaiseUnitDeath(NetEvents.SoldierDeath, netId, spriteAnimation?.Facing, transform.position);
        }

        if (isEmbarked || !gameObject.activeInHierarchy)
        {
            Destroy(gameObject);
            return;
        }

        UnitSpriteAnimation.DisableInteraction(gameObject);
        if (hpBarRoot != null) hpBarRoot.SetActive(false);
        if (teamRingObj != null) teamRingObj.SetActive(false);
        if (weaponAuraObj != null) weaponAuraObj.SetActive(false);
        if (spriteRenderer != null) spriteRenderer.color = baseSpriteColor;
        if (spriteAnimation == null || !spriteAnimation.BeginDeath(facing, elapsed)) Destroy(gameObject);
    }

    // ── Movement, Pathing, Separation & Network Sync ─────────────────────────

    private void ChasePoint(Vector2 targetPos)
    {
        wasChasing = true;
        if (Time.time >= nextRepathTime)
        {
            nextRepathTime = Time.time + 0.45f;
            List<Vector2> path = BuildingManager.FindPathInto(Position2D, targetPos, 2500, chaseScratch);
            if (path != null && path.Count > 0)
            {
                currentPath.Clear();
                currentPath.AddRange(path);
                currentWaypointIndex = 0;
            }
        }

        if (currentPath.Count > 0 && currentWaypointIndex < currentPath.Count)
        {
            StepTowards(currentPath[currentWaypointIndex]);
            if (Vector2.Distance(Position2D, currentPath[currentWaypointIndex]) <= 0.12f)
                currentWaypointIndex++;
        }
        else
        {
            // Direct short-range step ONLY if target tile is walkable (never walks onto deep ocean!)
            Vector2 next = Vector2.MoveTowards(Position2D, targetPos, EffectiveMoveSpeed * Time.deltaTime);
            if (BuildingManager.IsWalkable(next))
            {
                FacePoint(targetPos);
                MoveBody(next);
            }
        }
    }

    private void FollowCurrentPath()
    {
        if (!hasMoveDestination && !hasPatrolOrder) return;

        if (currentPath.Count > 0 && currentWaypointIndex < currentPath.Count)
        {
            Vector2 wp = currentPath[currentWaypointIndex];
            StepTowards(wp);
            if (Vector2.Distance(Position2D, wp) <= 0.12f)
            {
                currentWaypointIndex++;
            }
            return;
        }

        // Arrived at destination
        if (hasPatrolOrder)
        {
            if (Time.time < nextPatrolRetryTime) return;
            patrolGoingToB = !patrolGoingToB;
            Vector2 nextPatrol = patrolGoingToB ? patrolPointB : patrolPointA;
            SetPath(nextPatrol);
            if (currentPath.Count == 0)
            {
                nextPatrolRetryTime = Time.time + 1.5f;
            }
        }
        else
        {
            hasMoveDestination = false;
            hasAttackMoveDestination = false;
            isExplicitMoveOrder = false;
            needsFinalStopSync = true;
        }
    }

    private void StepTowards(Vector2 target)
    {
        FacePoint(target);
        Vector2 prev = Position2D;
        Vector2 next = Vector2.MoveTowards(prev, target, EffectiveMoveSpeed * Time.deltaTime);
        if ((next - prev).sqrMagnitude > 0.0001f) movedThisFrame = true;
        MoveBody(next);
    }

    private void ApplySoftSeparation()
    {
        // Hold Position locks formation strictly in place
        if (stance == SoldierStance.HoldPosition) return;

        Vector2 push = Vector2.zero;
        int neighbors = 0;
        const float sepRadius = 0.72f;
        Vector2 origin = Position2D;

        var nearby = SoldierGrid.Nearby(origin, sepRadius);
        for (int i = 0; i < nearby.Count; i++)
        {
            Soldier other = nearby[i];
            if (other == null || other == this || other.IsDead || other.isEmbarked) continue;
            Vector2 diff = origin - other.Position2D;
            float sqr = diff.sqrMagnitude;
            if (sqr < sepRadius * sepRadius && sqr > 0.0001f)
            {
                float d = Mathf.Sqrt(sqr);
                push += (diff / d) * (sepRadius - d);
                neighbors++;
            }
            else if (sqr <= 0.0001f)
            {
                push += new Vector2(Random.Range(-0.25f, 0.25f), Random.Range(-0.25f, 0.25f));
                neighbors++;
            }
        }

        if (neighbors > 0)
        {
            // Clamp push magnitude so dense ship disembarks never teleport-launch units!
            push = Vector2.ClampMagnitude(push, 0.35f);
            Vector2 candidate = origin + push * Mathf.Min(1f, Time.deltaTime * 2.5f);
            if (BuildingManager.IsWalkable(candidate))
            {
                MoveBody(candidate);
            }
        }
    }

    internal void CollectMovement(MovementBatch moving, MovementBatch stopped)
    {
        if ((!IsOwnedByLocalPlayer && !isLocalAI) || IsDead || isEmbarked || netId <= 0) return;

        Vector2 position = Position2D;
        // Ignore tiny separation corrections while units settle into formation.
        bool moved = (position - lastSyncedPos).sqrMagnitude >= 0.1f * 0.1f;
        // A chase can end in attack range without completing a path.
        if (needsFinalStopSync || !moved)
        {
            bool sendStop = sentMovingPosition || (needsFinalStopSync && position != lastSyncedPos);
            needsFinalStopSync = false;
            if (!sendStop) return;
            stopped.Add(netId, position);
            sentMovingPosition = false;
        }
        else
        {
            moving.Add(netId, position);
            sentMovingPosition = true;
        }
        lastSyncedPos = position;
    }

    public void ApplyNetworkPosition(Vector2 pos)
    {
        networkTargetPos = pos;
        hasNetworkTargetPos = true;
    }

    // ── Public Orders & RTS API ──────────────────────────────────────────────

    public bool IsHostileTo(Soldier other) => other != null && other.ownerActorNumber != ownerActorNumber;
    public bool IsHostileTo(BuildingInstance b) => b != null && b.ownerActorNumber != ownerActorNumber;
    public bool IsHostileTo(Ship sh) => sh != null && sh.ownerActorNumber != ownerActorNumber;

    public void SetTeam(Team newTeam, int newOwnerActor = 0)
    {
        team = newTeam;
        if (newOwnerActor > 0) ownerActorNumber = newOwnerActor;
        Color c = PlayerColorUtility.GetColorForActor(ownerActorNumber, IsOwnedByLocalPlayer);
        ApplyTeamColor(c);
        if (teamRingRenderer != null) teamRingRenderer.color = new Color(c.r, c.g, c.b, 0.65f);
        if (rangeCircle != null)
        {
            Color rc = new Color(c.r, c.g, c.b, 0.45f);
            rangeCircle.startColor = rc;
            rangeCircle.endColor = rc;
        }
        UpdateHealthBarVisual();
    }

    public void SetSelected(bool selected)
    {
        if (selected && IsDead) return;
        IsSelected = selected;
        if (selectionRingObj != null) selectionRingObj.SetActive(selected);
        if (rangeCircle != null)
        {
            rangeCircle.enabled = selected;
            if (selected) UpdateRangeCircle();
        }
    }

    public void SetStance(SoldierStance newStance)
    {
        stance = newStance;
        if (stance == SoldierStance.HoldPosition)
        {
            StopOrders();
        }
    }

    public void StopOrders()
    {
        hasMoveDestination = false;
        hasAttackMoveDestination = false;
        wasChasing = false;
        isExplicitMoveOrder = false;
        attackMoveEnabled = false;
        hasPatrolOrder = false;
        isFocusTargetOrder = false;
        villagerTarget = null;
        attackTarget = null;
        attackBuildingTarget = null;
        attackShipTarget = null;
        currentPath.Clear();
        needsFinalStopSync = true;
    }

    public void IssueMoveOrder(Vector2 destination)
    {
        villagerTarget = null;
        attackTarget = null;
        attackBuildingTarget = null;
        attackShipTarget = null;
        isFocusTargetOrder = false;
        hasPatrolOrder = false;
        attackMoveEnabled = false;
        hasAttackMoveDestination = false;
        wasChasing = false;
        isExplicitMoveOrder = true; // Pure move obeys retreat cleanly!
        defensiveAnchor = destination;
        hasDefensiveAnchor = true;
        SetPath(destination);
    }

    public void IssueAttackMoveOrder(Vector2 destination)
    {
        villagerTarget = null;
        attackTarget = null;
        attackBuildingTarget = null;
        attackShipTarget = null;
        isFocusTargetOrder = false;
        hasPatrolOrder = false;
        attackMoveEnabled = true;
        hasAttackMoveDestination = true;
        attackMoveDestination = destination;
        wasChasing = false;
        isExplicitMoveOrder = false;
        SetPath(destination);
    }

    public void IssueObserveOrder(Vector2 pointA, Vector2 pointB)
    {
        villagerTarget = null;
        attackTarget = null;
        attackBuildingTarget = null;
        attackShipTarget = null;
        isFocusTargetOrder = false;
        isExplicitMoveOrder = false;
        attackMoveEnabled = true;
        hasPatrolOrder = true;
        patrolPointA = pointA;
        patrolPointB = pointB;
        patrolGoingToB = true;
        SetPath(pointA);
    }

    public void IssueFocusAttackSoldier(Soldier enemy)
    {
        if (enemy == null || !IsHostileTo(enemy)) return;
        hasPatrolOrder = false;
        isExplicitMoveOrder = false;
        isFocusTargetOrder = true;
        nextRepathTime = 0f;
        villagerTarget = null;
        attackTarget = enemy;
        attackBuildingTarget = null;
        attackShipTarget = null;
    }

    public void IssueFocusAttackBuilding(BuildingInstance enemyBuilding)
    {
        if (enemyBuilding == null || !IsHostileTo(enemyBuilding)) return;
        hasPatrolOrder = false;
        isExplicitMoveOrder = false;
        isFocusTargetOrder = true;
        nextRepathTime = 0f;
        villagerTarget = null;
        attackTarget = null;
        attackShipTarget = null;
        attackBuildingTarget = enemyBuilding;
    }

    public void IssueFocusAttackShip(Ship enemyShip)
    {
        if (enemyShip == null || !IsHostileTo(enemyShip)) return;
        hasPatrolOrder = false;
        isExplicitMoveOrder = false;
        isFocusTargetOrder = true;
        nextRepathTime = 0f;
        villagerTarget = null;
        attackTarget = null;
        attackBuildingTarget = null;
        attackShipTarget = enemyShip;
    }

    public void IssueFocusAttackVillager(Villager enemy)
    {
        if (enemy == null || !enemy.CanBeAttackedBy(ownerActorNumber)) return;
        StopOrders();
        isFocusTargetOrder = true;
        nextRepathTime = 0f;
        villagerTarget = enemy;
    }

    private void SetPath(Vector2 destination)
    {
        if (!BuildingManager.IsWalkable(destination))
        {
            Vector2Int safe = BuildingManager.FindNearestWalkableCell(BuildingManager.ToGrid(destination), 4);
            if (BuildingManager.IsWalkable(safe)) destination = new Vector2(safe.x, safe.y);
        }
        moveDestination = destination;
        hasMoveDestination = true;
        BuildingManager.FindPathInto(Position2D, destination, 5000, currentPath);
        if (currentPath.Count > 0)
        {
            currentWaypointIndex = 0;
        }
        else
        {
            hasMoveDestination = false;
            isExplicitMoveOrder = false;
        }
    }

    // ── Visuals (HP/Shield Bar, Rings, Walk Bob, Attack Lunge, Hit Flash) ────

    private void FacePoint(Vector2 target)
    {
        if (spriteAnimation != null)
        {
            spriteAnimation.Face(target - Position2D);
        }
        else if (spriteRenderer != null && Mathf.Abs(target.x - transform.position.x) > 0.02f)
        {
            spriteRenderer.flipX = target.x < transform.position.x;
        }
    }

    private void ApplyTeamColor(Color color)
    {
        spriteAnimation?.SetTeamColor(color);
        baseSpriteColor = spriteAnimation?.UsesTeamMask == true ? Color.white : Color.Lerp(Color.white, color, 0.25f);
        RefreshWeaponSkinAndAura2D();
    }

    private void RefreshWeaponSkinAndAura2D()
    {
        Color teamColor = PlayerColorUtility.GetColorForActor(ownerActorNumber, IsOwnedByLocalPlayer);
        Color neutral = spriteAnimation?.UsesTeamMask == true ? Color.white : Color.Lerp(Color.white, teamColor, 0.25f);

        if (bodyVisualTransform != null && skin2D == null)
        {
            skin2D = bodyVisualTransform.gameObject.AddComponent<SoldierSkin2D>();
            skin2D.Initialize(spriteRenderer);
        }

        if (weaponMod == WeaponMod.None)
        {
            baseSpriteColor = neutral;
            if (spriteRenderer != null && spriteRenderer.sprite != null)
            {
                float maxDim = Mathf.Max(spriteRenderer.sprite.bounds.size.x, spriteRenderer.sprite.bounds.size.y);
                float baseSize = soldierType == SoldierType.Shield ? 0.78f : 0.74f;
                float scale = maxDim > 0.01f ? (baseSize / maxDim) : baseSize;
                transform.localScale = new Vector3(scale, scale, 1f);
            }
            if (spriteRenderer != null && hitFlashTimer <= 0f) spriteRenderer.color = baseSpriteColor;
            if (weaponAuraObj != null) weaponAuraObj.SetActive(false);
            skin2D?.Configure(soldierType, WeaponMod.None, 1);
            return;
        }

        WeaponUpgradeSystem.GetSkinAndAuraPalette(weaponMod, out _, out Color trimCol, out Color secCol);
        int t = Mathf.Clamp(weaponModTier, 1, WeaponUpgradeSystem.MaxTier);
        // Progressive heroic 2D scale + shader war-armor & ink-outlined 2D war-gear across Stufe I -> II -> III!
        if (spriteRenderer != null && spriteRenderer.sprite != null)
        {
            float maxDim = Mathf.Max(spriteRenderer.sprite.bounds.size.x, spriteRenderer.sprite.bounds.size.y);
            float baseSize = soldierType == SoldierType.Shield ? 0.78f : 0.74f;
            float tierSize = baseSize * (t == 1 ? 1.05f : (t == 2 ? 1.11f : 1.18f));
            float scale = maxDim > 0.01f ? (tierSize / maxDim) : tierSize;
            transform.localScale = new Vector3(scale, scale, 1f);
        }
        // Keep base sprite crisp so Team Color is NEVER washed out by elemental weapon tints!
        float tintAmt = t == 1 ? 0.05f : (t == 2 ? 0.09f : 0.13f);
        baseSpriteColor = Color.Lerp(neutral, Color.Lerp(trimCol, secCol, 0.25f), tintAmt);
        if (spriteRenderer != null && hitFlashTimer <= 0f) spriteRenderer.color = baseSpriteColor;

        skin2D?.Configure(soldierType, weaponMod, t);

        if (weaponAuraObj != null && weaponAuraRenderer != null)
        {
            weaponAuraObj.SetActive(!isEmbarked && !IsDead);
            weaponAuraRenderer.sprite = SoldierSkin2D.GetRuneRingSprite();
            float alpha = t == 1 ? 0.24f : (t == 2 ? 0.36f : 0.48f);
            weaponAuraRenderer.color = new Color(trimCol.r, trimCol.g, trimCol.b, alpha);
        }
    }

    internal void PlayAttackAnimation(Vector2 target)
    {
        if (spriteAnimation == null || IsDead || isEmbarked) return;
        FacePoint(target);
        string clip = soldierType switch
        {
            SoldierType.Spear => "Thrust",
            SoldierType.Shield => "Bash",
            SoldierType.Sword => "Slash",
            SoldierType.Bow => "Shoot",
            _ => "Idle"
        };
        spriteAnimation.Play(clip, restart: true);
    }

    private void TriggerLunge(Vector2 targetPos)
    {
        Vector2 dir = (targetPos - Position2D).normalized;
        float invScale = Mathf.Abs(transform.localScale.x) > 0.01f ? (1f / transform.localScale.x) : 1f;
        lungeOffset = new Vector3(dir.x * 0.26f * invScale, dir.y * 0.26f * invScale, 0f);
        attackPunchTimer = 0.20f;
    }

    private void UpdateHitFlashAndLunge()
    {
        if (hitFlashTimer > 0f)
        {
            hitFlashTimer = Mathf.Max(0f, hitFlashTimer - Time.deltaTime);
            if (spriteRenderer != null)
            {
                float ft = hitFlashTimer / 0.16f;
                Color flashCol = shieldFlashTimer > 0f ? new Color(0.42f, 0.90f, 1.0f, 1f) : new Color(1.0f, 0.35f, 0.28f, 1f);
                spriteRenderer.color = hitFlashTimer > 0f
                    ? Color.Lerp(baseSpriteColor, flashCol, ft)
                    : baseSpriteColor;
            }
        }
        else if (spriteRenderer != null)
        {
            if (chillTimer > 0f) spriteRenderer.color = Color.Lerp(baseSpriteColor, new Color(0.48f, 0.88f, 1f, 1f), 0.45f);
            else if (poisonTimer > 0f) spriteRenderer.color = Color.Lerp(baseSpriteColor, new Color(0.42f, 0.96f, 0.48f, 1f), 0.35f);
            else if (burnTimer > 0f) spriteRenderer.color = Color.Lerp(baseSpriteColor, new Color(1f, 0.62f, 0.25f, 1f), 0.35f);
            else if (spriteRenderer.color != baseSpriteColor) spriteRenderer.color = baseSpriteColor;
        }
        if (shieldFlashTimer > 0f)
        {
            shieldFlashTimer = Mathf.Max(0f, shieldFlashTimer - Time.deltaTime);
        }

        if (lungeOffset.sqrMagnitude > 0.0001f)
        {
            lungeOffset = Vector3.Lerp(lungeOffset, Vector3.zero, Time.deltaTime * 14f);
        }
        else
        {
            lungeOffset = Vector3.zero;
        }

        if (attackPunchTimer > 0f)
        {
            attackPunchTimer = Mathf.Max(0f, attackPunchTimer - Time.deltaTime);
        }

        spriteAnimation?.Update(movedThisFrame ? "Walk" : "Idle");
        // The 3D view uses the same clip clock and status timers, but draws its own
        // recoil, gear, range circles and aura. Leave the hidden 2D hierarchy still.
        if (IslesView.IsActive3D) return;
        if (spriteAnimation != null)
        {
            // Apply weapon-mod-aware physical lunge, overhead slam, spin-dash & hit-recoil in 2D too!
            Vector3 recoil2D = hitFlashTimer > 0f ? (Vector3)(lastHitFromDir * (HitFlashNormalized * (weaponMod == WeaponMod.Shield_Fortress ? 0.04f : 0.09f))) : Vector3.zero;
            float invScale = Mathf.Abs(transform.localScale.x) > 0.01f ? (1f / transform.localScale.x) : 1f;
            float lungeMult = weaponMod == WeaponMod.Spear_Phalanx ? 0.85f : (weaponMod == WeaponMod.Sword_Storm ? 0.78f : 0.55f);
            float punchNorm = attackPunchTimer > 0f ? Mathf.Clamp01(attackPunchTimer / 0.26f) : 0f;
            float punch = Mathf.Sin(punchNorm * Mathf.PI) * 0.09f;
            float slamLift = (weaponMod == WeaponMod.Sword_Flame || weaponMod == WeaponMod.Spear_Halberd) ? Mathf.Sin(punchNorm * Mathf.PI) * 0.08f * invScale : 0f;
            float spinZ = weaponMod == WeaponMod.Sword_Storm && punchNorm > 0f ? (1f - punchNorm) * 360f : 0f;
            bodyVisualTransform.localPosition = lungeOffset * lungeMult + recoil2D * invScale + new Vector3(0f, slamLift, 0f);
            bodyVisualTransform.localRotation = Quaternion.Euler(0f, 0f, spinZ);
            bodyVisualTransform.localScale = new Vector3(1f + punch, 1f - punch * 0.45f, 1f);
        }
        else if (bodyVisualTransform != null)
        {
            float bobY = 0f;
            float leanDeg = 0f;
            Vector3 bodyScale = Vector3.one;

            if (movedThisFrame)
            {
                walkAnimPhase += Time.deltaTime * 11.5f;
                float invY = Mathf.Abs(transform.localScale.y) > 0.01f ? (1f / transform.localScale.y) : 1f;
                bobY = Mathf.Abs(Mathf.Sin(walkAnimPhase)) * 0.09f * invY;
                leanDeg = Mathf.Sin(walkAnimPhase) * 6.5f;
            }
            if (attackPunchTimer > 0f)
            {
                float pt = Mathf.Sin((attackPunchTimer / 0.20f) * Mathf.PI);
                bodyScale = new Vector3(1f + pt * 0.14f, 1f - pt * 0.07f, 1f);
            }
            else if (hitFlashTimer > 0f)
            {
                float ht = hitFlashTimer / 0.14f;
                bodyScale = new Vector3(1f - ht * 0.10f, 1f + ht * 0.10f, 1f);
            }

            bodyVisualTransform.localPosition = lungeOffset + new Vector3(0f, bobY, 0f);
            bodyVisualTransform.localRotation = Quaternion.Euler(0f, 0f, leanDeg);
            bodyVisualTransform.localScale = bodyScale;
        }

        if (IsSelected && rangeCircle != null && rangeCircle.enabled)
        {
            UpdateRangeCircle();
        }

        // Animate 2D procedural war-gear (horns, crest, spiked pauldrons, war-cape, glowing eyes, weapon flare, Stufe-III shards!)
        if (skin2D != null && weaponMod != WeaponMod.None)
        {
            string facing = spriteAnimation != null ? spriteAnimation.Facing : (spriteRenderer != null && spriteRenderer.flipX ? "Left" : "Right");
            float atkNorm = attackPunchTimer > 0f ? Mathf.Clamp01(1f - attackPunchTimer / 0.26f) : 0f;
            bool isAtk = attackPunchTimer > 0f || (spriteAnimation != null && spriteAnimation.IsPlayingAction);
            skin2D.UpdateVisual(facing, isAtk, atkNorm, movedThisFrame, walkAnimPhase, 1f);
        }

        // Animate restrained 2D weapon aura rune ring + subtle Stufe-III sparks
        if (weaponMod != WeaponMod.None && weaponAuraObj != null && weaponAuraObj.activeSelf)
        {
            int t = Mathf.Clamp(weaponModTier, 1, WeaponUpgradeSystem.MaxTier);
            Vector3 ps = transform.localScale;
            float invX = Mathf.Abs(ps.x) > 0.01f ? 1f / ps.x : 1f;
            float invY = Mathf.Abs(ps.y) > 0.01f ? 1f / ps.y : 1f;
            float baseW = t == 1 ? 0.62f : (t == 2 ? 0.72f : 0.82f);
            float pulse = 1f + 0.04f * Mathf.Sin(Time.time * 2.8f + walkAnimPhase);
            weaponAuraObj.transform.localScale = new Vector3(baseW * pulse * invX, baseW * 0.44f * pulse * invY, 1f);

            if (!IslesView.IsActive3D && t >= 3)
            {
                aura2DMoteTimer -= Time.deltaTime;
                if (aura2DMoteTimer <= 0f)
                {
                    aura2DMoteTimer = 1.45f;
                    WeaponUpgradeSystem.GetSkinAndAuraPalette(weaponMod, out _, out Color trimCol, out Color secCol);
                    Color mc = Color.Lerp(trimCol, secCol, Random.value);
                    mc.a = 0.65f;
                    CombatVFX.SpawnStatusEffectTick(transform.position, mc, isRing: false);
                }
            }
        }
    }

    private float walkPhaseOffset() => walkAnimPhase;

    private void EnsureVisualAttachments(Color teamColor)
    {
        Vector3 ps = transform.localScale;
        float invX = Mathf.Abs(ps.x) > 0.01f ? 1f / ps.x : 1f;
        float invY = Mathf.Abs(ps.y) > 0.01f ? 1f / ps.y : 1f;

        // High-Contrast Friend-vs-Foe Base Ring (Own = Crisp Emerald/Team, Enemy = Unmistakable Crimson Red!)
        if (teamRingObj == null)
        {
            teamRingObj = new GameObject("TeamRing");
            teamRingObj.transform.SetParent(transform, false);
            float ringW = IsOwnedByLocalPlayer ? 0.62f : 0.70f;
            float ringH = IsOwnedByLocalPlayer ? 0.28f : 0.32f;
            teamRingObj.transform.localScale = new Vector3(ringW * invX, ringH * invY, 1f);
            teamRingObj.transform.localPosition = new Vector3(0f, -0.28f * invY, 0.02f);
            teamRingRenderer = teamRingObj.AddComponent<SpriteRenderer>();
            UnitSpriteAnimation.SetGroundMarker(teamRingRenderer);
            teamRingRenderer.color = IsOwnedByLocalPlayer
                ? new Color(0.20f, 0.88f, 0.56f, 0.78f)
                : new Color(1.00f, 0.14f, 0.14f, 0.90f);
            teamRingRenderer.sortingOrder = 19;
        }

        // Weapon Specialization Elemental Aura Ring (2D, scaled by Stufe I -> II -> III!)
        if (weaponAuraObj == null)
        {
            weaponAuraObj = new GameObject("WeaponAuraRing");
            weaponAuraObj.transform.SetParent(transform, false);
            weaponAuraObj.transform.localScale = new Vector3(0.76f * invX, 0.36f * invY, 1f);
            weaponAuraObj.transform.localPosition = new Vector3(0f, -0.28f * invY, 0.04f);
            weaponAuraRenderer = weaponAuraObj.AddComponent<SpriteRenderer>();
            weaponAuraRenderer.sprite = SoldierSkin2D.GetRuneRingSprite();
            weaponAuraRenderer.sortingOrder = 17;
            weaponAuraObj.SetActive(false);
        }

        // Selection Highlight Ring
        if (selectionRingObj == null)
        {
            selectionRingObj = new GameObject("SelectionRing");
            selectionRingObj.transform.SetParent(transform, false);
            selectionRingObj.transform.localScale = new Vector3(0.82f * invX, 0.38f * invY, 1f);
            selectionRingObj.transform.localPosition = new Vector3(0f, -0.28f * invY, 0.03f);
            SpriteRenderer sr = selectionRingObj.AddComponent<SpriteRenderer>();
            UnitSpriteAnimation.SetGroundMarker(sr);
            sr.color = new Color(0.98f, 0.85f, 0.25f, 0.85f);
            sr.sortingOrder = 18;
            selectionRingObj.SetActive(false);
        }

        // Graphical HP & Shield Bar
        Shader safeShader = UITheme.FindSafeShader("Sprites/Default", "Unlit/Color");
        if (hpBarRoot == null)
        {
            hpBarRoot = new GameObject("SoldierHPBar");
            hpBarRoot.transform.SetParent(transform, false);
            hpBarRoot.transform.localScale = new Vector3(invX, invY, 1f);
            hpBarRoot.transform.localPosition = new Vector3(0f, 0.48f * invY, -0.1f);

            const float w = 0.68f;
            const float h = 0.09f;

            GameObject bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            bg.name = "HP_BG";
            bg.transform.SetParent(hpBarRoot.transform, false);
            bg.transform.localScale = new Vector3(w + 0.05f, h + 0.04f, 1f);
            Destroy(bg.GetComponent<MeshCollider>());
            Renderer bgR = bg.GetComponent<Renderer>();
            hpBarBgMat = new Material(safeShader);
            hpBarBgMat.color = IsOwnedByLocalPlayer
                ? new Color(0.05f, 0.08f, 0.07f, 0.88f)
                : new Color(0.32f, 0.04f, 0.04f, 0.95f);
            bgR.sharedMaterial = hpBarBgMat;
            bgR.sortingOrder = 35;

            GameObject fill = GameObject.CreatePrimitive(PrimitiveType.Quad);
            fill.name = "HP_Fill";
            fill.transform.SetParent(hpBarRoot.transform, false);
            fill.transform.localPosition = new Vector3(0f, 0f, -0.01f);
            fill.transform.localScale = new Vector3(w, h, 1f);
            Destroy(fill.GetComponent<MeshCollider>());
            hpBarFillRend = fill.GetComponent<Renderer>();
            hpBarFillMat = new Material(safeShader);
            hpBarFillRend.sharedMaterial = hpBarFillMat;
            hpBarFillRend.sortingOrder = 36;
            hpBarFill = fill.transform;

            // Small crisp crimson hostile diamond above enemy HP bars (reuses hpBarFillMat -> zero leak!)
            if (!IsOwnedByLocalPlayer)
            {
                GameObject foePip = GameObject.CreatePrimitive(PrimitiveType.Quad);
                foePip.name = "HostilePip";
                foePip.transform.SetParent(hpBarRoot.transform, false);
                foePip.transform.localPosition = new Vector3(0f, 0.12f, -0.02f);
                foePip.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
                foePip.transform.localScale = new Vector3(0.11f, 0.11f, 1f);
                Destroy(foePip.GetComponent<MeshCollider>());
                Renderer pr = foePip.GetComponent<Renderer>();
                pr.sharedMaterial = hpBarFillMat;
                pr.sortingOrder = 38;
            }

            if (shield > 0f)
            {
                shieldBarObj = GameObject.CreatePrimitive(PrimitiveType.Quad);
                shieldBarObj.name = "ShieldBar";
                shieldBarObj.transform.SetParent(hpBarRoot.transform, false);
                shieldBarObj.transform.localPosition = new Vector3(0f, 0.10f, -0.02f);
                shieldBarObj.transform.localScale = new Vector3(w, 0.06f, 1f);
                Destroy(shieldBarObj.GetComponent<MeshCollider>());
                Renderer shR = shieldBarObj.GetComponent<Renderer>();
                shieldBarMat = new Material(safeShader);
                shieldBarMat.color = new Color(0.32f, 0.82f, 1f, 0.95f);
                shR.sharedMaterial = shieldBarMat;
                shR.sortingOrder = 37;
                shieldBarFill = shieldBarObj.transform;
            }
        }

        // Subtle Range Ring when selected
        if (rangeCircle == null)
        {
            GameObject rcObj = new GameObject("RangeCircle");
            rcObj.transform.SetParent(transform, false);
            rangeCircle = rcObj.AddComponent<LineRenderer>();
            rangeCircleMat = new Material(safeShader);
            rangeCircle.material = rangeCircleMat;
            rangeCircle.useWorldSpace = true;
            rangeCircle.loop = true;
            rangeCircle.positionCount = 48;
            rangeCircle.startWidth = 0.05f;
            rangeCircle.endWidth = 0.05f;
            rangeCircle.sortingOrder = 17;
            Color rc = new Color(teamColor.r, teamColor.g, teamColor.b, 0.45f);
            rangeCircle.startColor = rc;
            rangeCircle.endColor = rc;
            rangeCircle.enabled = false;
        }
    }

    private void UpdateHealthBarVisual()
    {
        if (hpBarRoot == null || hpBarFill == null) return;
        const float w = 0.68f;
        float pct = Mathf.Clamp01(currentHealth / Mathf.Max(1f, maxHealth));
        hpBarFill.localScale = new Vector3(w * pct, 0.09f, 1f);
        hpBarFill.localPosition = new Vector3(-w * (1f - pct) * 0.5f, 0f, -0.01f);

        if (hpBarFillMat != null)
        {
            hpBarFillMat.color = IsOwnedByLocalPlayer
                ? Color.Lerp(UITheme.TextNegative, new Color(0.24f, 0.92f, 0.48f, 1f), pct)
                : new Color(0.98f, 0.18f, 0.18f, 1f);
        }

        if (shieldBarObj != null && shieldBarFill != null && shield > 0f)
        {
            float sPct = Mathf.Clamp01(currentShield / shield);
            shieldBarObj.SetActive(sPct > 0.01f);
            shieldBarFill.localScale = new Vector3(w * sPct, 0.055f, 1f);
            shieldBarFill.localPosition = new Vector3(-w * (1f - sPct) * 0.5f, 0.085f, -0.02f);
        }
    }

    private Vector3 lastRangeOrigin = Vector3.positiveInfinity;
    private float lastRenderedRange;
    private Vector3[] rangeVertices;
    private void UpdateRangeCircle()
    {
        if (rangeCircle == null) return;
        Vector3 c = transform.position;
        int n = rangeCircle.positionCount;
        if (rangeVertices == null || rangeVertices.Length != n) rangeVertices = new Vector3[n];
        else if (c == lastRangeOrigin && attackRange == lastRenderedRange) return;
        lastRangeOrigin = c;
        lastRenderedRange = attackRange;
        for (int i = 0; i < n; i++)
        {
            float a = i * Mathf.PI * 2f / n;
            rangeVertices[i] = new Vector3(c.x + Mathf.Cos(a) * attackRange, c.y + Mathf.Sin(a) * attackRange, -0.15f);
        }
        rangeCircle.SetPositions(rangeVertices);
    }
}
