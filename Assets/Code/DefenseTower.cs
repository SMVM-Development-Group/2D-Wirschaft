using UnityEngine;
using Photon.Pun;

/// <summary>
/// 24/7 Defense Tower with real impact-timed arrow projectiles, fog-respecting target acquisition,
/// authoritative owner damage, and Photon visual projectile sync.
/// </summary>
public class DefenseTower : MonoBehaviour
{
    private const int RangeCircleSegments = 72;

    private BuildingInstance building;
    private LineRenderer rangeCircle;
    private Material rangeCircleMat;
    private float lastAttackTime;

    private void Awake()
    {
        building = GetComponent<BuildingInstance>();
        CreateRangeCircle();
        SetRangeVisible(false);
    }

    private void OnDestroy()
    {
        if (rangeCircleMat != null) Destroy(rangeCircleMat);
    }

    private void Update()
    {
        if (building == null || building.data == null || !building.data.isDefenseTower) return;
        if (!building.isLocal) return; // Authoritative on owner's client only!
        if (!building.IsConstructed()) return;
        if (building.IsProductionPaused) return;
        if (building.GetOperatingWorkerCount() < building.data.workersNeeded) return;
        // Defense towers guard 24/7 (day & night!) so players aren't defenseless at night!
        if (Time.time < lastAttackTime + building.data.towerAttackCooldown) return;

        Transform target = FindBestTarget();
        if (target == null) return;

        FireAtTarget(target);
        lastAttackTime = Time.time;
    }

    private Transform FindBestTarget()
    {
        float range = building.data.towerRange;
        Transform best = null;
        float bestDist = float.MaxValue;

        // 1. Hostile Soldiers (highest priority, respects Fog of War & embarked state!)
        for (int i = 0; i < Soldier.ActiveSoldiers.Count; i++)
        {
            Soldier s = Soldier.ActiveSoldiers[i];
            if (s == null || !s.gameObject.activeInHierarchy || s.IsDead || s.isEmbarked) continue;
            if (s.ownerActorNumber == building.ownerActorNumber) continue;
            if (!FogProjector.IsVisible(s.Position2D)) continue;

            float d = building.DistanceToFootprint(s.Position2D);
            if (d <= range && d < bestDist && !BuildingManager.IsBlockedByWall(transform.position, s.Position2D))
            {
                bestDist = d;
                best = s.transform;
            }
        }
        if (best != null) return best;

        // 2. Hostile Ships (respects Fog of War & living HP!)
        for (int i = 0; i < Ship.ActiveShips.Count; i++)
        {
            Ship ship = Ship.ActiveShips[i];
            if (ship == null || !ship.gameObject.activeInHierarchy || ship.currentHP <= 0) continue;
            if (ship.ownerActorNumber == building.ownerActorNumber) continue;
            if (!FogProjector.IsVisible(ship.transform.position)) continue;

            float d = building.DistanceToFootprint(ship.transform.position);
            if (d <= range && d < bestDist && !BuildingManager.IsBlockedByWall(transform.position, ship.transform.position))
            {
                bestDist = d;
                best = ship.transform;
            }
        }

        return best;
    }

    private void FireAtTarget(Transform target)
    {
        Vector3 origin = transform.position;
        Vector3 start = origin + new Vector3(0f, 0.65f, 0f);
        Vector3 end = target.position;
        int damage = building.data.towerDamage;
        int ownerActor = building.ownerActorNumber;

        Soldier targetSoldier = target.GetComponent<Soldier>();
        Ship targetShip = target.GetComponent<Ship>();

        ArrowProjectile.SpawnWithImpact(start, end, target, () =>
        {
            if (target == null || BuildingManager.IsBlockedByWall(origin, target.position)) return;
            if (targetSoldier != null && !targetSoldier.IsDead && !targetSoldier.isEmbarked)
            {
                targetSoldier.TakeDamage(damage, ownerActor);
            }
            else if (targetShip != null && targetShip.gameObject != null)
            {
                targetShip.TakeDamage(damage, ownerActor);
            }
        }, isCannon: false, isFireBolt: true);

        CombatVFX.SpawnTowerMuzzleFlash(start, end);
        building.PlayPlacementBounce();
        AudioManager.Instance?.PlayBowSound(transform.position);

        if (PhotonNetwork.InRoom)
        {
            NetEvents.RaiseUnreliable(NetEvents.TowerFireVfx, new object[] { start.x, start.y, end.x, end.y, false, true });
        }
    }

    public void SetRangeVisible(bool visible)
    {
        if (rangeCircle == null) CreateRangeCircle();
        if (rangeCircle != null)
        {
            rangeCircle.enabled = visible;
            if (visible) UpdateRangeCircle();
        }
    }

    private void CreateRangeCircle()
    {
        if (rangeCircle != null) return;

        GameObject circleObject = new GameObject("TowerAttackRange");
        circleObject.transform.SetParent(transform, false);
        circleObject.transform.localPosition = new Vector3(0f, 0f, -0.08f);

        rangeCircle = circleObject.AddComponent<LineRenderer>();
        rangeCircleMat = new Material(UITheme.FindSafeShader("Sprites/Default", "Unlit/Color"));
        rangeCircle.material = rangeCircleMat;
        rangeCircle.useWorldSpace = true;
        rangeCircle.loop = true;
        rangeCircle.positionCount = RangeCircleSegments;
        rangeCircle.startWidth = 0.09f;
        rangeCircle.endWidth = 0.09f;
        rangeCircle.sortingOrder = 30;
        rangeCircle.startColor = new Color(0.96f, 0.78f, 0.24f, 0.85f);
        rangeCircle.endColor = rangeCircle.startColor;
    }

    private void UpdateRangeCircle()
    {
        if (rangeCircle == null || building == null || building.data == null) return;
        float radius = Mathf.Max(0.5f, building.data.towerRange);
        Vector3 center = transform.position;
        for (int i = 0; i < RangeCircleSegments; i++)
        {
            float angle = i * Mathf.PI * 2f / RangeCircleSegments;
            rangeCircle.SetPosition(i, new Vector3(
                center.x + Mathf.Cos(angle) * radius,
                center.y + Mathf.Sin(angle) * radius,
                center.z - 0.08f));
        }
    }

    private void OnDisable()
    {
        if (rangeCircle != null) rangeCircle.enabled = false;
    }
}
