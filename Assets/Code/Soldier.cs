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
    public Team team = Team.Player;
    public int ownerActorNumber = 0;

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
    public bool HasPatrolOrder => hasPatrolOrder;
    public Vector2 PatrolPointA => patrolPointA;
    public Vector2 PatrolPointB => patrolPointB;

    // Combat & Orders
    private Soldier attackTarget;
    private BuildingInstance attackBuildingTarget;
    private BuildingInstance pathBreach;
    private Ship attackShipTarget;
    private bool isFocusTargetOrder;
    private bool isExplicitMoveOrder;
    private bool attackMoveEnabled;
    private bool hasPatrolOrder;
    private Vector2 patrolPointA;
    private Vector2 patrolPointB;
    private bool patrolGoingToB = true;

    private readonly List<Vector2> currentPath = new List<Vector2>();
    private int currentWaypointIndex;
    private bool hasMoveDestination;
    private Vector2 moveDestination;

    private float lastAttackTime = -10f;
    private float lastDamageTakenTime = -10f;
    private float nextRepathTime;
    private float nextPatrolRetryTime;
    private float nextTargetScanTime;
    private float hitFlashTimer;
    private float attackPunchTimer;
    private float walkAnimPhase;
    private Vector3 lungeOffset;
    public bool isEmbarked { get; private set; }
    private bool hasAttackMoveDestination;
    private Vector2 attackMoveDestination;
    private bool wasChasing;
    private Vector2 defensiveAnchor;
    private bool hasDefensiveAnchor;
    private bool snapNextNetworkPos;
    private bool movedThisFrame;
    private float deathAnimTimer = -1f;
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
    private UnitSpriteAnimation spriteAnimation;
    private Color baseSpriteColor = Color.white;
    private GameObject selectionRingObj;
    private GameObject teamRingObj;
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
        spriteRenderer = GetComponent<SpriteRenderer>();
        if (spriteRenderer == null) spriteRenderer = GetComponentInChildren<SpriteRenderer>();
        if (spriteRenderer != null) spriteRenderer.sortingOrder = 21;
    }

    private void OnEnable()
    {
        if (!ActiveSoldiers.Contains(this)) ActiveSoldiers.Add(this);
        if (netId > 0) soldierByNetId[netId] = this;
    }

    private void OnDisable()
    {
        ActiveSoldiers.Remove(this);
        if (netId > 0 && soldierByNetId.TryGetValue(netId, out Soldier cur) && cur == this)
            soldierByNetId.Remove(netId);
    }

    private void OnDestroy()
    {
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
        if (fm != null) fm.SetLogicalVisible(!embarked);

        if (spriteRenderer != null) spriteRenderer.enabled = !embarked;
        if (hpBarRoot != null) hpBarRoot.SetActive(!embarked);
        if (teamRingObj != null) teamRingObj.SetActive(!embarked);
        if (selectionRingObj != null) selectionRingObj.SetActive(false);
        Collider2D col = GetComponent<Collider2D>();
        if (col != null) col.enabled = !embarked;
    }

    /// <summary>
    /// Proper explicit initialization — guarantees stats, sprite, owner & netId match SoldierType!
    /// </summary>
    public void Initialize(SoldierType type, WeaponMaterial mat, Team assignedTeam, int ownerActor, int assignedNetId)
    {
        soldierType = type;
        weaponMaterial = mat;
        team = assignedTeam;
        ownerActorNumber = ownerActor > 0 ? ownerActor : NetEvents.LocalActorNumber;
        netId = assignedNetId > 0 ? assignedNetId : NetEvents.AllocateNetId();
        soldierByNetId[netId] = this;

        ApplyStatsAndVisuals();
        initialized = true;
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
        maxHealth = Mathf.Round(maxHealth * matMult);
        damage = Mathf.Round(damage * matMult);
        shield = Mathf.Round(shield * matMult);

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
            float scale = maxDim > 0.01f ? (1.15f / maxDim) : 1f;
            transform.localScale = new Vector3(scale, scale, 1f);
        }

        Color teamColor = PlayerColorUtility.GetColorForActor(ownerActorNumber, IsOwnedByLocalPlayer);
        ApplyTeamColor(teamColor);

        defensiveAnchor = transform.position;
        hasDefensiveAnchor = true;
        walkAnimPhase = Random.Range(0f, 6.28f);

        EnsureVisualAttachments(teamColor);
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
            UpdateDeathAnimation();
            return;
        }
        if (isEmbarked) return;

        movedThisFrame = false;

        // Remote soldiers: smooth network interpolation only (NEVER run local AI or re-broadcast!)
        if (!IsOwnedByLocalPlayer)
        {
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
                transform.position = new Vector3(next.x, next.y, -0.24f);
            }
            UpdateHitFlashAndLunge();
            return;
        }

        // Shield regeneration out of combat (after 6s without damage)
        if (shield > 0f && currentShield < shield && Time.time - lastDamageTakenTime >= 6f)
        {
            currentShield = Mathf.Min(shield, currentShield + 4.5f * Time.deltaTime);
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
            nextTargetScanTime = Time.time + 0.25f;
            AcquireBestTarget();
        }

        // Execute combat against highest-priority target: Soldier -> Ship -> Building
        if (attackTarget != null)
        {
            HandleCombatVsSoldier();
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

        // Leash Defensive stance back to guard post so defenders don't wander off the map
        if (stance == SoldierStance.Defensive && !isFocusTargetOrder && !attackMoveEnabled && !hasPatrolOrder &&
            hasDefensiveAnchor && Vector2.Distance(Position2D, defensiveAnchor) > attackRange + 9f)
        {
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
        float searchRadius = GetAggroSearchRadius();

        // 1. Hostile Soldiers (highest priority, respects Fog of War & embarked state!)
        Soldier bestSol = null;
        float bestSolDist = float.MaxValue;
        for (int i = 0; i < ActiveSoldiers.Count; i++)
        {
            Soldier s = ActiveSoldiers[i];
            if (s == null || s == this || s.IsDead || s.isEmbarked || !s.gameObject.activeInHierarchy) continue;
            if (!IsHostileTo(s)) continue;
            if (!FogProjector.IsVisible(s.Position2D)) continue;

            float d = Vector2.Distance(Position2D, s.Position2D);
            if (d <= searchRadius && d < bestSolDist)
            {
                bestSolDist = d;
                bestSol = s;
            }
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
        float bestShipDist = float.MaxValue;
        for (int i = 0; i < Ship.ActiveShips.Count; i++)
        {
            Ship sh = Ship.ActiveShips[i];
            if (sh == null || !sh.gameObject.activeInHierarchy || sh.currentHP <= 0) continue;
            if (!IsHostileTo(sh)) continue;
            if (!FogProjector.IsVisible(sh.transform.position)) continue;

            float d = Vector2.Distance(Position2D, sh.transform.position);
            if (d <= searchRadius && d < bestShipDist)
            {
                bestShipDist = d;
                bestShip = sh;
            }
        }
        if (bestShip != null)
        {
            attackShipTarget = bestShip;
            attackBuildingTarget = null;
            return;
        }

        // 3. Hostile Buildings (measured to footprint edge, respects Fog of War!)
        BuildingInstance bestBld = null;
        float bestBldDist = float.MaxValue;
        for (int i = 0; i < BuildingInstance.AllBuildings.Count; i++)
        {
            BuildingInstance b = BuildingInstance.AllBuildings[i];
            if (b == null || !b.gameObject.activeInHierarchy || b.currentHP <= 0) continue;
            if (!IsHostileTo(b)) continue;
            if (b.GetComponent<Ship>() != null) continue;
            if (hasAttackMoveDestination && b.data != null && b.data.fortificationType == FortificationType.Wall) continue;
            if (!FogProjector.IsVisible(b.transform.position)) continue;

            float d = b.DistanceToFootprint(Position2D);
            if (d <= searchRadius && d < bestBldDist)
            {
                bestBldDist = d;
                bestBld = b;
            }
        }
        attackBuildingTarget = bestBld;
    }

    private void HandleCombatVsSoldier()
    {
        float dist = Vector2.Distance(Position2D, attackTarget.Position2D);
        if (dist <= attackRange && !BuildingManager.IsBlockedByWall(Position2D, attackTarget.Position2D))
        {
            FacePoint(attackTarget.Position2D);
            if (Time.time >= lastAttackTime + attackCooldown)
            {
                lastAttackTime = Time.time;
                PerformAttackOnSoldier(attackTarget);
            }
        }
        else if (stance != SoldierStance.HoldPosition && (isFocusTargetOrder || dist <= GetAggroSearchRadius() + 3f))
        {
            ChasePoint(attackTarget.Position2D);
        }
        else
        {
            attackTarget = null;
        }
    }

    private void HandleCombatVsShip()
    {
        float dist = Vector2.Distance(Position2D, attackShipTarget.transform.position);
        float effectiveRange = attackRange + 1.0f;
        if (dist <= effectiveRange && !BuildingManager.IsBlockedByWall(Position2D, attackShipTarget.transform.position))
        {
            FacePoint(attackShipTarget.transform.position);
            if (Time.time >= lastAttackTime + attackCooldown)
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
        if (TryAttackBuilding(attackBuildingTarget)) return;

        float dist = attackBuildingTarget.DistanceToFootprint(Position2D);
        if (stance != SoldierStance.HoldPosition && (isFocusTargetOrder || dist <= GetAggroSearchRadius() + 3f))
        {
            bool isWall = attackBuildingTarget.data != null &&
                attackBuildingTarget.data.fortificationType == FortificationType.Wall && attackBuildingTarget.IsConstructed();
            ChasePoint(attackBuildingTarget.transform.position, isWall ? attackBuildingTarget : null);
        }
        else
        {
            attackBuildingTarget = null;
        }
    }

    private bool TryAttackBuilding(BuildingInstance target)
    {
        Vector2 edge = target.GetClosestPointOnFootprint(Position2D);
        if (Vector2.Distance(Position2D, edge) > attackRange + 0.35f ||
            BuildingManager.IsBlockedByWall(Position2D, edge, target)) return false;

        FacePoint(edge);
        if (Time.time >= lastAttackTime + attackCooldown)
        {
            lastAttackTime = Time.time;
            PerformAttackOnBuilding(target, edge);
        }
        return true;
    }

    private float ComputeCounterMultiplier(Soldier target, out bool isCounter)
    {
        isCounter = false;
        if (target == null) return 1f;

        // Spear counters Shield (Armor Pierce)
        if (soldierType == SoldierType.Spear && target.soldierType == SoldierType.Shield) { isCounter = true; return 1.35f; }
        // Sword counters Spear
        if (soldierType == SoldierType.Sword && target.soldierType == SoldierType.Spear) { isCounter = true; return 1.35f; }
        // Bow counters Sword
        if (soldierType == SoldierType.Bow && target.soldierType == SoldierType.Sword) { isCounter = true; return 1.25f; }
        // Shield resists Bow arrows
        if (soldierType == SoldierType.Bow && target.soldierType == SoldierType.Shield) return 0.60f;

        return 1f;
    }

    private void PerformAttackOnSoldier(Soldier target)
    {
        PlayAttackAnimation(target.Position2D);
        float mult = ComputeCounterMultiplier(target, out bool isCounter);
        float finalDmg = Mathf.Round(damage * mult);
        int attackerActor = ownerActorNumber;

        if (soldierType == SoldierType.Bow)
        {
            attackPunchTimer = 0.22f;
            Vector3 origin = transform.position;
            Vector3 from = origin + Vector3.up * 0.25f;
            Vector3 to = target.transform.position;
            ArrowProjectile.SpawnWithImpact(from, to, target.transform, () =>
            {
                if (target != null && !target.IsDead && !target.isEmbarked &&
                    !BuildingManager.IsBlockedByWall(origin, target.Position2D))
                {
                    target.TakeDamage(finalDmg, attackerActor, isCounter);
                }
            });
            AudioManager.Instance?.PlayBowSound(transform.position);
            if (PhotonNetwork.InRoom)
            {
                NetEvents.RaiseUnreliable(NetEvents.SoldierAttackVfx, new object[] { from.x, from.y, to.x, to.y, false, false, netId });
            }
        }
        else
        {
            TriggerLunge(target.Position2D);
            AudioManager.Instance?.PlayMeleeSound(transform.position);
            CombatVFX.SpawnMeleeSlash(transform.position, target.transform.position, soldierType, isCounter);
            if (PhotonNetwork.InRoom)
            {
                NetEvents.RaiseUnreliable(NetEvents.MeleeSlashVfx, new object[]
                {
                    transform.position.x, transform.position.y,
                    target.transform.position.x, target.transform.position.y,
                    (int)soldierType, isCounter, netId
                });
            }
            target.TakeDamage(finalDmg, attackerActor, isCounter);
        }
    }

    private void PerformAttackOnShip(Ship target)
    {
        PlayAttackAnimation(target.transform.position);
        float mult = soldierType == SoldierType.Spear ? 1.25f : 1.0f;
        int finalDmg = Mathf.Max(1, Mathf.RoundToInt(damage * mult));
        int attackerActor = ownerActorNumber;

        if (soldierType == SoldierType.Bow)
        {
            attackPunchTimer = 0.22f;
            Vector3 origin = transform.position;
            Vector3 from = origin + Vector3.up * 0.25f;
            Vector3 to = target.transform.position;
            ArrowProjectile.SpawnWithImpact(from, to, target.transform, () =>
            {
                if (target != null && target.currentHP > 0 &&
                    !BuildingManager.IsBlockedByWall(origin, target.transform.position)) target.TakeDamage(finalDmg, attackerActor);
            });
            AudioManager.Instance?.PlayBowSound(transform.position);
            if (PhotonNetwork.InRoom)
            {
                NetEvents.RaiseUnreliable(NetEvents.SoldierAttackVfx, new object[] { from.x, from.y, to.x, to.y, false, false, netId });
            }
        }
        else
        {
            TriggerLunge(target.transform.position);
            AudioManager.Instance?.PlayMeleeSound(transform.position);
            CombatVFX.SpawnMeleeSlash(transform.position, target.transform.position, soldierType, false);
            if (PhotonNetwork.InRoom)
            {
                NetEvents.RaiseUnreliable(NetEvents.MeleeSlashVfx, new object[]
                {
                    transform.position.x, transform.position.y,
                    target.transform.position.x, target.transform.position.y,
                    (int)soldierType, false, netId
                });
            }
            target.TakeDamage(finalDmg, attackerActor);
        }
    }

    private void PerformAttackOnBuilding(BuildingInstance target, Vector2 impactPoint)
    {
        PlayAttackAnimation(impactPoint);
        // Swords excel at raiding/sieging buildings (+35%)
        float mult = soldierType == SoldierType.Sword ? 1.35f : 1.0f;
        int finalDmg = Mathf.Max(1, Mathf.RoundToInt(damage * mult));
        int attackerActor = ownerActorNumber;

        if (soldierType == SoldierType.Bow)
        {
            attackPunchTimer = 0.22f;
            Vector3 origin = transform.position;
            Vector3 from = origin + Vector3.up * 0.25f;
            Vector3 to = new Vector3(impactPoint.x, impactPoint.y, -0.25f);
            ArrowProjectile.SpawnWithImpact(from, to, null, () =>
            {
                if (target != null && target.currentHP > 0 &&
                    !BuildingManager.IsBlockedByWall(origin, impactPoint, target)) target.TakeDamage(finalDmg, attackerActor);
            });
            AudioManager.Instance?.PlayBowSound(transform.position);
            if (PhotonNetwork.InRoom)
            {
                NetEvents.RaiseUnreliable(NetEvents.SoldierAttackVfx, new object[] { from.x, from.y, to.x, to.y, false, false, netId });
            }
        }
        else
        {
            TriggerLunge(impactPoint);
            AudioManager.Instance?.PlayMeleeSound(transform.position);
            Vector3 hitPos = new Vector3(impactPoint.x, impactPoint.y, -0.25f);
            CombatVFX.SpawnMeleeSlash(transform.position, hitPos, soldierType, soldierType == SoldierType.Sword);
            if (PhotonNetwork.InRoom)
            {
                NetEvents.RaiseUnreliable(NetEvents.MeleeSlashVfx, new object[]
                {
                    transform.position.x, transform.position.y,
                    hitPos.x, hitPos.y,
                    (int)soldierType, soldierType == SoldierType.Sword, netId
                });
            }
            target.TakeDamage(finalDmg, attackerActor);
        }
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

        bool hasFruit = ResourceManager.Instance != null && ResourceManager.Instance.HasResource("wüstenfrucht", 1);
        float rate = hasFruit ? FruitBoostRegenPerSec : BaseRegenPerSec;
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

    public void TakeDamage(float amount) => TakeDamage(amount, -1, false);

    public void TakeDamage(float amount, int attackerActor, bool isCounter = false)
    {
        if (IsDead || amount <= 0f) return;

        ApplyDamageLocal(amount, isCounter);

        if (PhotonNetwork.InRoom)
        {
            NetEvents.RaiseReliable(NetEvents.SoldierDamage, new object[] { netId, amount, attackerActor });
        }

        if (currentHealth <= 0f)
        {
            Die(broadcast: true);
        }
    }

    public void ApplyNetworkDamage(float amount, int attackerActor)
    {
        if (IsDead || amount <= 0f) return;
        ApplyDamageLocal(amount, false);
        if (currentHealth <= 0f)
        {
            Die(broadcast: false);
        }
    }

    public void SetHealthDirect(float hp)
    {
        currentHealth = Mathf.Clamp(hp, 1f, maxHealth);
        UpdateHealthBarVisual();
    }

    private void ApplyDamageLocal(float amount, bool isCounter)
    {
        lastDamageTakenTime = Time.time;
        hitFlashTimer = 0.14f;

        float remaining = amount;
        if (currentShield > 0f)
        {
            float absorbed = Mathf.Min(currentShield, remaining);
            currentShield -= absorbed;
            remaining -= absorbed;
            if (absorbed > 0f)
            {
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
        FloatingCombatText.Spawn(transform.position + Vector3.up * 0.55f, dmgText, col);
    }

    public void ApplyNetworkDeath()
    {
        Die(broadcast: false, forceIfEmbarked: true);
    }

    private void Die(bool broadcast, bool forceIfEmbarked = false)
    {
        if (IsDead || (isEmbarked && !forceIfEmbarked)) return;
        IsDead = true;

        ActiveSoldiers.Remove(this);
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

        SelectionManager.Instance?.NotifySoldierDestroyed(this);

        if (broadcast && PhotonNetwork.InRoom)
        {
            NetEvents.RaiseReliable(NetEvents.SoldierDeath, new object[] { netId });
        }

        if (isEmbarked || !gameObject.activeInHierarchy)
        {
            Destroy(gameObject);
            return;
        }

        // Play crisp 0.28s topple & fade death animation instead of instant pop-out!
        Collider2D col = GetComponent<Collider2D>();
        if (col != null) col.enabled = false;
        if (hpBarRoot != null) hpBarRoot.SetActive(false);
        if (teamRingObj != null) teamRingObj.SetActive(false);
        if (selectionRingObj != null) selectionRingObj.SetActive(false);
        if (rangeCircle != null) rangeCircle.enabled = false;
        FogRevealer fr = GetComponent<FogRevealer>();
        if (fr != null) fr.enabled = false;
        deathAnimTimer = 0.28f;
    }

    private void UpdateDeathAnimation()
    {
        if (deathAnimTimer < 0f) return;
        deathAnimTimer -= Time.deltaTime;
        float t = 1f - Mathf.Clamp01(deathAnimTimer / 0.28f);
        if (bodyVisualTransform != null)
        {
            float dir = (spriteRenderer != null && spriteRenderer.flipX) ? 1f : -1f;
            bodyVisualTransform.localRotation = (spriteAnimation?.Rotation ?? Quaternion.identity) *
                Quaternion.Euler(0f, 0f, dir * 82f * t);
            bodyVisualTransform.localPosition = new Vector3(0f, -0.22f * t, 0f);
        }
        if (spriteRenderer != null)
        {
            Color c = baseSpriteColor;
            c.a = 1f - t;
            spriteRenderer.color = c;
        }
        if (deathAnimTimer <= 0f)
        {
            Destroy(gameObject);
        }
    }

    // ── Movement, Pathing, Separation & Network Sync ─────────────────────────

    private void ChasePoint(Vector2 targetPos, BuildingInstance targetWall = null)
    {
        if (!wasChasing) nextRepathTime = 0f;
        wasChasing = true;
        if (Time.time >= nextRepathTime)
        {
            nextRepathTime = Time.time + 0.45f;
            List<Vector2> path = BuildingManager.FindSiegePath(Position2D, targetPos, ownerActorNumber,
                out pathBreach, 8000, targetWall);
            currentPath.Clear();
            currentPath.AddRange(path);
            currentWaypointIndex = 0;
        }

        if (CanAttackBreach() && TryAttackBuilding(pathBreach)) return;
        if (currentWaypointIndex < currentPath.Count) AdvanceWaypoint();
        else if (pathBreach == null) StepTowards(targetPos);
    }

    private bool CanAttackBreach() =>
        pathBreach != null && pathBreach.currentHP > 0 && pathBreach.isActiveAndEnabled && IsHostileTo(pathBreach);

    private void FollowCurrentPath()
    {
        if (!hasMoveDestination && !hasPatrolOrder) return;

        if (pathBreach != null)
        {
            if (!CanAttackBreach()) SetPath(moveDestination);
            else if (TryAttackBuilding(pathBreach)) return;
        }

        if (currentWaypointIndex < currentPath.Count)
        {
            if (BuildingManager.IsBlockedByWall(Position2D, currentPath[currentWaypointIndex]))
                SetPath(moveDestination);
            if (currentWaypointIndex < currentPath.Count) AdvanceWaypoint();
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

    private void AdvanceWaypoint()
    {
        Vector2 waypoint = currentPath[currentWaypointIndex];
        StepTowards(waypoint);
        if (Vector2.Distance(Position2D, waypoint) <= 0.12f) currentWaypointIndex++;
    }

    private void StepTowards(Vector2 target)
    {
        FacePoint(target);
        Vector2 prev = Position2D;
        Vector2 next = Vector2.MoveTowards(prev, target, moveSpeed * Time.deltaTime);
        bool leavingBlockedCell = BuildingManager.ToGrid(prev) == BuildingManager.ToGrid(next) &&
            BuildingManager.IsWalkable(target);
        if ((!BuildingManager.IsWalkable(next) && !leavingBlockedCell) ||
            BuildingManager.IsBlockedByWall(prev, next)) return;
        if ((next - prev).sqrMagnitude > 0.0001f) movedThisFrame = true;
        transform.position = new Vector3(next.x, next.y, -0.24f);
    }

    private void ApplySoftSeparation()
    {
        // Hold Position locks formation strictly in place
        if (stance == SoldierStance.HoldPosition) return;

        Vector2 push = Vector2.zero;
        int neighbors = 0;
        const float sepRadius = 0.72f;

        for (int i = 0; i < ActiveSoldiers.Count; i++)
        {
            Soldier other = ActiveSoldiers[i];
            if (other == null || other == this || other.IsDead || other.isEmbarked) continue;
            Vector2 diff = Position2D - other.Position2D;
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
            Vector2 candidate = Position2D + push * Mathf.Min(1f, Time.deltaTime * 2.5f);
            if (BuildingManager.IsWalkable(candidate) && !BuildingManager.IsBlockedByWall(Position2D, candidate))
            {
                transform.position = new Vector3(candidate.x, candidate.y, -0.24f);
            }
        }
    }

    internal void CollectMovement(MovementBatch moving, MovementBatch stopped)
    {
        if (!IsOwnedByLocalPlayer || IsDead || isEmbarked || netId <= 0) return;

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
        attackTarget = null;
        attackBuildingTarget = null;
        attackShipTarget = null;
        pathBreach = null;
        currentPath.Clear();
        needsFinalStopSync = true;
    }

    public void IssueMoveOrder(Vector2 destination)
    {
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
        attackTarget = null;
        attackBuildingTarget = null;
        attackShipTarget = null;
        isFocusTargetOrder = false;
        isExplicitMoveOrder = false;
        attackMoveEnabled = true;
        hasAttackMoveDestination = false;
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
        attackTarget = null;
        attackBuildingTarget = null;
        attackShipTarget = enemyShip;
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
        pathBreach = null;
        List<Vector2> path = hasAttackMoveDestination
            ? BuildingManager.FindSiegePath(Position2D, destination, ownerActorNumber, out pathBreach)
            : BuildingManager.FindPath(Position2D, destination, 8000);
        currentPath.Clear();
        currentWaypointIndex = 0;
        if (path.Count > 0 || pathBreach != null)
        {
            currentPath.AddRange(path);
        }
        else
        {
            hasMoveDestination = false;
            hasAttackMoveDestination = false;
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
        if (spriteRenderer != null) spriteRenderer.color = baseSpriteColor;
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
                float ft = hitFlashTimer / 0.14f;
                spriteRenderer.color = hitFlashTimer > 0f
                    ? Color.Lerp(baseSpriteColor, new Color(1.0f, 0.35f, 0.28f, 1f), ft)
                    : baseSpriteColor;
            }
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

        if (spriteAnimation != null)
        {
            spriteAnimation.Update(movedThisFrame ? "Walk" : "Idle");
            bodyVisualTransform.localPosition = Vector3.zero;
            bodyVisualTransform.localRotation = spriteAnimation.Rotation;
            bodyVisualTransform.localScale = Vector3.one;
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
    }

    private void EnsureVisualAttachments(Color teamColor)
    {
        Vector3 ps = transform.localScale;
        float invX = Mathf.Abs(ps.x) > 0.01f ? 1f / ps.x : 1f;
        float invY = Mathf.Abs(ps.y) > 0.01f ? 1f / ps.y : 1f;

        // Team Color Base Dot / Ring
        if (teamRingObj == null)
        {
            teamRingObj = new GameObject("TeamRing");
            teamRingObj.transform.SetParent(transform, false);
            teamRingObj.transform.localScale = new Vector3(0.85f * invX, 0.38f * invY, 1f);
            teamRingObj.transform.localPosition = new Vector3(0f, -0.42f * invY, 0.02f);
            teamRingRenderer = teamRingObj.AddComponent<SpriteRenderer>();
            teamRingRenderer.sprite = UITheme.CircleSprite;
            teamRingRenderer.color = new Color(teamColor.r, teamColor.g, teamColor.b, 0.65f);
            teamRingRenderer.sortingOrder = 19;
        }

        // Selection Highlight Ring
        if (selectionRingObj == null)
        {
            selectionRingObj = new GameObject("SelectionRing");
            selectionRingObj.transform.SetParent(transform, false);
            selectionRingObj.transform.localScale = new Vector3(1.15f * invX, 0.55f * invY, 1f);
            selectionRingObj.transform.localPosition = new Vector3(0f, -0.42f * invY, 0.03f);
            SpriteRenderer sr = selectionRingObj.AddComponent<SpriteRenderer>();
            sr.sprite = UITheme.CircleSprite;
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
            hpBarRoot.transform.localPosition = new Vector3(0f, 0.68f * invY, -0.1f);

            const float w = 0.92f;
            const float h = 0.11f;

            GameObject bg = GameObject.CreatePrimitive(PrimitiveType.Quad);
            bg.name = "HP_BG";
            bg.transform.SetParent(hpBarRoot.transform, false);
            bg.transform.localScale = new Vector3(w + 0.05f, h + 0.04f, 1f);
            Destroy(bg.GetComponent<MeshCollider>());
            Renderer bgR = bg.GetComponent<Renderer>();
            hpBarBgMat = new Material(safeShader);
            hpBarBgMat.color = new Color(0.05f, 0.06f, 0.08f, 0.85f);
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
        const float w = 0.92f;
        float pct = Mathf.Clamp01(currentHealth / Mathf.Max(1f, maxHealth));
        hpBarFill.localScale = new Vector3(w * pct, 0.11f, 1f);
        hpBarFill.localPosition = new Vector3(-w * (1f - pct) * 0.5f, 0f, -0.01f);

        if (hpBarFillMat != null)
        {
            hpBarFillMat.color = IsOwnedByLocalPlayer
                ? Color.Lerp(UITheme.TextNegative, UITheme.TextPositive, pct)
                : PlayerColorUtility.GetColorForActor(ownerActorNumber, false);
        }

        if (shieldBarObj != null && shieldBarFill != null && shield > 0f)
        {
            float sPct = Mathf.Clamp01(currentShield / shield);
            shieldBarObj.SetActive(sPct > 0.01f);
            shieldBarFill.localScale = new Vector3(w * sPct, 0.06f, 1f);
            shieldBarFill.localPosition = new Vector3(-w * (1f - sPct) * 0.5f, 0.10f, -0.02f);
        }
    }

    private void UpdateRangeCircle()
    {
        if (rangeCircle == null) return;
        Vector3 c = transform.position;
        int n = rangeCircle.positionCount;
        for (int i = 0; i < n; i++)
        {
            float a = i * Mathf.PI * 2f / n;
            rangeCircle.SetPosition(i, new Vector3(c.x + Mathf.Cos(a) * attackRange, c.y + Mathf.Sin(a) * attackRange, -0.15f));
        }
    }
}
