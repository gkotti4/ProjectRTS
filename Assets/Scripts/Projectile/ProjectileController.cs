using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

/// -----------------------------------------------------------------------------
/// ProjectileController
/// -----------------------------------------------------------------------------
///
/// Fixed-trajectory or target-tracking ranged projectile. Physical mode sweeps
/// the flight path for living soldiers; accuracy affects aim, not contact damage.
/// Optional penetration and splash are independent prefab capabilities.
///
public class ProjectileController : MonoBehaviour
{
    [Header("Flight")]
    [Tooltip("Legacy tracking mode only: distance threshold for completing flight early.")]
    [SerializeField] private float hitDistance = 0.25f;

    [Tooltip("Safety lifetime in seconds. If the projectile somehow never reaches its impact point, it destroys itself after this time.")]
    [SerializeField] private float maxLifetime = 8f;

    [Tooltip("World-space offset added to the target soldier position. Use this to aim at chest/head height instead of the soldier's feet.")]
    [SerializeField] private Vector3 targetOffset = new Vector3(0f, 0.5f, 0f);


    [Header("Arc")]
    [SerializeField] private bool useArc = true;

    [Tooltip("Base arc height before distance scaling is added.")]
    [SerializeField] private float arcHeight = 1.0f;

    [Tooltip("Additional arc height added per meter of horizontal shot distance.")]
    [SerializeField] private float arcHeightPerMeter = 0.22f;

    [Tooltip("Minimum visual arc height for short shots.")]
    [SerializeField] private float minArcHeight = 1.0f;

    [Tooltip("Maximum visual arc height so long shots do not become cartoon lobs.")]
    [SerializeField] private float maxArcHeight = 15f;

    [Tooltip("Minimum flight duration so very short shots do not instantly snap to the impact point.")]
    [SerializeField] private float minimumTravelTime = 0.08f;
    

    [FormerlySerializedAs("useSnapshotImpactPoint")]
    [Tooltip("Keeps arrows on a fixed launch-to-impact path instead of bending/homing toward a moving target.")]
    [SerializeField] private bool useNonHomingArrows = true;


    [Min(0f)]
    [Tooltip("Maximum speed of the moving aim endpoint in physical tracking mode. Zero means unrestricted tracking.")]
    [SerializeField] private float homingCorrectionSpeed = 25f;

    [Header("Aim Correction")]
    [Tooltip("Predicts the target's position at arrival for fixed-path projectiles.")]
    [SerializeField] private bool useAimCorrection = true;

    [Min(0f)]
    [Tooltip("Maximum prediction horizon in seconds. Zero disables leading.")]
    [SerializeField] private float maximumLeadTime = 3f;

    [Header("Physical Impact")]
    [Tooltip("Sweep the flight path against soldier bodies instead of guaranteeing the original target is hit.")]
    [SerializeField] private bool usePhysicalHitDetection = true;

    [Min(0.005f)]
    [Tooltip("Radius of the swept projectile tip. Increase slightly for more forgiving contacts.")]
    [SerializeField] private float collisionRadius = 0.05f;

    [Tooltip("Use GameLayers.UnitLayer for soldier root body colliders. Disable to supply an explicit mask.")]
    [SerializeField] private bool useGameUnitLayer = true;
    [SerializeField] private LayerMask soldierCollisionLayers = ~0;

    [Tooltip("Optional terrain/obstacle layers that stop projectiles. Empty ignores world geometry.")]
    [SerializeField] private LayerMask worldCollisionLayers;

    [Tooltip("Allow direct and splash damage to allied soldiers (but never the shooter).")]
    [SerializeField] private bool allowFriendlyFire = false;

    [Header("Piercing")]
    [Min(1)]
    [Tooltip("Maximum distinct soldier contacts before the projectile stops. One is a normal arrow.")]
    [SerializeField] private int maximumSoldierHits = 1;

    [Min(0f)]
    [Tooltip("Extra straight-line flight beyond the planned endpoint when piercing is enabled.")]
    [SerializeField] private float pierceTravelDistance = 5f;

    [Range(0f, 1f)]
    [Tooltip("Fraction of damage retained after each soldier contact, including blocked contacts.")]
    [SerializeField] private float pierceDamageRetention = 0.75f;

    [Header("Explosion")]
    [Min(0f)]
    [Tooltip("Radius of splash at the terminal impact. Zero disables explosions.")]
    [SerializeField] private float explosionRadius = 0f;

    [Min(0f)]
    [Tooltip("Splash damage relative to the original committed weapon damage.")]
    [SerializeField] private float explosionDamageMultiplier = 0.5f;

    [Tooltip("Optional terminal explosion effect.")]
    [SerializeField] private GameObject explosionImpactPrefab;

    [Header("Miss Presentation")]
    [Tooltip("Physical mode: roll accuracy at launch and missile block at contact. Legacy mode: pre-resolve the original target hit. False bypasses these rolls.")]
    [SerializeField] private bool resolveHitAtLaunch = true;

    [Tooltip("If true, missed shots aim at a random point near the target instead of the target body.")]
    [SerializeField] private bool useVisualMissOffset = true;

    [Tooltip("Maximum distance from the target point where missed shots may land. Higher values make misses more visibly inaccurate.")]
    [SerializeField] private float visualMissRadius = 1.25f;


    [Header("Debug")]
    [Tooltip("Draw planned aim and swept flight segments in the Scene view.")]
    [SerializeField] private bool debugDrawFlight = false;

    [Header("Impact FX")]
    [Tooltip("Optional effect spawned when a projectile successfully hits the target.")]
    [SerializeField] private GameObject hitImpactPrefab;

    [Tooltip("Optional effect spawned when a projectile misses and lands near the target.")]
    [SerializeField] private GameObject missImpactPrefab;

    private SoldierController attacker;
    private SoldierController target;

    private RangedCombatStats rangedStats;
    private DamageResult plannedDamageResult;

    private Vector3 launchPoint;
    private Vector3 impactPoint;
    private Vector3 previousPosition;

    private float projectileSpeed = 18f;
    private float lifetimeTimer = 0f;
    private float travelTimer = 0f;
    private float travelDuration = 0.1f;
    private bool hasInitialized = false;
    private bool aimedAccurately;
    private FactionInstance sourceFaction;
    private int soldierMask;
    private float damageScale;
    private float remainingPierceDistance;
    private Vector3 pierceDirection;

    // Lazily allocated so legacy projectiles do not pay for collision queries.
    private RaycastHit[] sweepHits;
    private Collider[] overlapHits;
    private HashSet<SoldierController> contactedSoldiers;
    
    void OnValidate()
    {
        hitDistance = Mathf.Max(0.01f, hitDistance);
        maxLifetime = Mathf.Max(0.1f, maxLifetime);

        arcHeight = Mathf.Max(0f, arcHeight);
        arcHeightPerMeter = Mathf.Max(0f, arcHeightPerMeter);
        minArcHeight = Mathf.Max(0f, minArcHeight);
        maxArcHeight = Mathf.Max(minArcHeight, maxArcHeight);

        minimumTravelTime = Mathf.Max(0.01f, minimumTravelTime);
        visualMissRadius = Mathf.Max(0f, visualMissRadius);
        maximumLeadTime = Mathf.Max(0f, maximumLeadTime);
        collisionRadius = Mathf.Max(0.005f, collisionRadius);
        homingCorrectionSpeed = Mathf.Max(0f, homingCorrectionSpeed);
        maximumSoldierHits = Mathf.Max(1, maximumSoldierHits);
        pierceTravelDistance = Mathf.Max(0f, pierceTravelDistance);
        explosionRadius = Mathf.Max(0f, explosionRadius);
        explosionDamageMultiplier = Mathf.Max(0f, explosionDamageMultiplier);
    }

    public void Initialize(
        SoldierController source,
        SoldierController targetSoldier,
        WeaponProfile weaponProfile)
    {
        Initialize(source, targetSoldier, source != null && source.Stats != null
            ? source.Stats.ranged
            : weaponProfile != null ? weaponProfile.ranged : RangedCombatStats.Default);
    }

    public void Initialize(SoldierController source, SoldierController targetSoldier, RangedCombatStats committedStats)
    {
        attacker = source;
        sourceFaction = source != null ? source.Faction : null;
        target = targetSoldier;
        rangedStats = committedStats;
        projectileSpeed = Mathf.Max(0.1f, rangedStats.projectileSpeed);

        InitializeFlight();
    }
    

    void InitializeFlight()
    {
        launchPoint = transform.position;
        previousPosition = launchPoint;
        travelTimer = 0f;
        lifetimeTimer = Mathf.Max(0.1f, maxLifetime);

        damageScale = 1f;
        remainingPierceDistance = maximumSoldierHits > 1 ? pierceTravelDistance : 0f;
        soldierMask = useGameUnitLayer && GameLayers.Instance != null
            ? GameLayers.Instance.UnitLayer.value : soldierCollisionLayers.value;

        if (usePhysicalHitDetection)
        {
            if (sweepHits == null) sweepHits = new RaycastHit[16];
            if (overlapHits == null) overlapHits = new Collider[16];
            if (contactedSoldiers == null) contactedSoldiers = new HashSet<SoldierController>();
            contactedSoldiers.Clear();

            aimedAccurately = !resolveHitAtLaunch ||
                CombatResolver.RollRangedAccuracy(rangedStats, GetTargetDefenseStats(target));
        }
        else
        {
            plannedDamageResult = ResolvePlannedDamageResult();
            aimedAccurately = plannedDamageResult.didHit;
        }
        impactPoint = ResolveInitialImpactPoint();

        float distance = Vector3.Distance(launchPoint, impactPoint);
        travelDuration = Mathf.Max(
            minimumTravelTime,
            distance / Mathf.Max(0.1f, projectileSpeed));

        hasInitialized = true;
        if (debugDrawFlight)
            Debug.DrawLine(launchPoint, impactPoint, Color.yellow, travelDuration);
    }

    void LateUpdate()
    {
        if (!hasInitialized || Time.deltaTime <= 0f)
            return;

        float stepTime = Mathf.Min(Time.deltaTime, lifetimeTimer);
        lifetimeTimer -= stepTime;

        // A released physical projectile survives its target and its shooter.
        if (!usePhysicalHitDetection && (target == null || !target.IsAlive))
        {
            Finish();
            return;
        }

        if (!useNonHomingArrows && aimedAccurately && target != null && target.IsAlive &&
            travelTimer < travelDuration)
        {
            Vector3 targetPoint = GetTargetPoint(target);
            impactPoint = usePhysicalHitDetection && homingCorrectionSpeed > 0f
                ? Vector3.MoveTowards(impactPoint, targetPoint, homingCorrectionSpeed * stepTime)
                : targetPoint;
        }

        TickFlight(stepTime);
        if (hasInitialized && lifetimeTimer <= 0f)
            Finish();
    }

    /// <summary>Advance the existing arc, sweeping short segments to avoid tunneling.</summary>
    void TickFlight(float deltaTime)
    {
        float previousProgress = Mathf.Clamp01(travelTimer / travelDuration);
        float flightStepTime = Mathf.Min(deltaTime, Mathf.Max(0f, travelDuration - travelTimer));
        travelTimer += flightStepTime;
        float progress = Mathf.Clamp01(travelTimer / travelDuration);

        if (previousProgress < 1f)
        {
            // Subdivide unusually long frame steps so the sweep follows the visual arc.
            int segments = usePhysicalHitDetection && useArc
                ? Mathf.Max(1, Mathf.CeilToInt((progress - previousProgress) * 24f)) : 1;

            for (int i = 1; i <= segments; i++)
            {
                float segmentProgress = Mathf.Lerp(previousProgress, progress, (float)i / segments);
                if (!AdvanceTo(EvaluateArcPosition(segmentProgress))) return;
            }
        }

        if (!usePhysicalHitDetection)
        {
            if (progress >= 1f || (!useNonHomingArrows &&
                Vector3.Distance(transform.position, impactPoint) <= hitDistance))
                ApplyLegacyImpact();
            return;
        }

        if (progress < 1f) return;

        if (remainingPierceDistance > 0f)
        {
            // Continue along the terminal tangent without moving the aimed endpoint.
            if (previousProgress < 1f)
            {
                pierceDirection = impactPoint - launchPoint;
                if (useArc) pierceDirection -= Vector3.up * (Mathf.PI * GetResolvedArcHeight());
                pierceDirection = pierceDirection.sqrMagnitude > 0.000001f
                    ? pierceDirection.normalized : transform.forward;
            }

            float extraDistance = Mathf.Min(remainingPierceDistance,
                projectileSpeed * Mathf.Max(0f, deltaTime - flightStepTime));
            if (extraDistance > 0f)
            {
                if (!AdvanceTo(previousPosition + pierceDirection * extraDistance)) return;
                remainingPierceDistance -= extraDistance;
            }
            if (remainingPierceDistance > 0.0001f) return;
        }

        FinishPhysicalImpact(previousPosition, false, true);
    }

    /// <summary>Move to a flight sample, stopping at the first terminal contact.</summary>
    bool AdvanceTo(Vector3 destination)
    {
        Vector3 movement = destination - previousPosition;
        if (movement.sqrMagnitude > 0.000001f)
        {
            Vector3 direction = movement.normalized;
            Vector3 up = Mathf.Abs(Vector3.Dot(direction, Vector3.up)) > 0.999f
                ? Vector3.forward : Vector3.up;
            transform.rotation = Quaternion.LookRotation(direction, up);
        }

        if (debugDrawFlight)
            Debug.DrawLine(previousPosition, destination, Color.cyan, 1f);

        if (usePhysicalHitDetection && SweepContacts(previousPosition, destination))
            return false;

        transform.position = destination;
        previousPosition = destination;
        return true;
    }

    /// <summary>Handle initial overlaps and swept contacts in travel order.</summary>
    bool SweepContacts(Vector3 start, Vector3 end)
    {
        int queryMask = soldierMask | worldCollisionLayers.value;
        int count = QueryOverlap(start, collisionRadius, queryMask);

        // Sphere casts omit colliders already overlapping the sphere at its origin.
        // World geometry takes priority over soldiers for zero-distance ties.
        for (int i = 0; i < count; i++)
        {
            Collider col = overlapHits[i];
            if (IsWorldContact(col))
            {
                FinishPhysicalImpact(start, false, true);
                return true;
            }
        }
        for (int i = 0; i < count; i++)
        {
            SoldierController victim = GetValidVictim(overlapHits[i]);
            if (victim != null && ApplySoldierContact(victim, start)) return true;
        }

        Vector3 delta = end - start;
        float distance = delta.magnitude;
        if (distance <= 0.000001f) return false;
        Vector3 direction = delta / distance;

        do
        {
            count = Physics.SphereCastNonAlloc(start, collisionRadius, direction,
                sweepHits, distance, queryMask, QueryTriggerInteraction.Collide);
            if (count < sweepHits.Length) break;
            // NonAlloc results are not guaranteed to be sorted or complete when full.
            System.Array.Resize(ref sweepHits, sweepHits.Length * 2);
        } while (true);

        // Typically there are only one or two eligible bodies on each segment.
        // Select the nearest remaining hit; a contacted soldier cannot be hit twice.
        while (true)
        {
            int nearest = -1;
            float nearestDistance = float.PositiveInfinity;
            SoldierController nearestVictim = null;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = sweepHits[i];
                bool world = IsWorldContact(hit.collider);
                SoldierController victim = world ? null : GetValidVictim(hit.collider);
                if (!world && victim == null) continue;
                if (hit.distance < nearestDistance ||
                    (hit.distance == nearestDistance && world && nearestVictim != null))
                {
                    nearest = i;
                    nearestDistance = hit.distance;
                    nearestVictim = victim;
                }
            }
            if (nearest < 0) return false;

            Vector3 tip = start + direction * nearestDistance;
            Vector3 contact = sweepHits[nearest].point;
            if (nearestVictim == null)
            {
                transform.position = tip;
                FinishPhysicalImpact(contact, false, true);
                return true;
            }
            if (ApplySoldierContact(nearestVictim, contact))
            {
                transform.position = tip;
                return true;
            }
        }
    }

    int QueryOverlap(Vector3 center, float radius, int mask)
    {
        while (true)
        {
            int count = Physics.OverlapSphereNonAlloc(center, radius, overlapHits,
                mask, QueryTriggerInteraction.Collide);
            if (count < overlapHits.Length) return count;
            System.Array.Resize(ref overlapHits, overlapHits.Length * 2);
        }
    }

    SoldierController GetValidVictim(Collider col)
    {
        if (col == null || !col.enabled) return null;
        if ((soldierMask & (1 << col.gameObject.layer)) == 0) return null;

        SoldierController victim = col.GetComponentInParent<SoldierController>();
        if (victim == null || victim == attacker || !victim.IsAlive ||
            victim.Health == null || victim.Faction == null || sourceFaction == null ||
            (victim.Squad != null && !victim.Squad.IsInitialized) ||
            (!allowFriendlyFire && victim.Faction.teamId == sourceFaction.teamId) ||
            contactedSoldiers.Contains(victim))
            return null;

        // SoldierController requires a root body collider. Ignore child selection
        // proxies and weapon colliders, which may be larger than the actual body.
        return col.gameObject == victim.gameObject ? victim : null;
    }

    bool IsWorldContact(Collider col)
    {
        return col != null && col.enabled && !col.isTrigger &&
            (worldCollisionLayers.value & (1 << col.gameObject.layer)) != 0 &&
            col.GetComponentInParent<SoldierController>() == null &&
            col.GetComponentInParent<ProjectileController>() == null;
    }

    bool ApplySoldierContact(SoldierController victim, Vector3 point)
    {
        contactedSoldiers.Add(victim);
        DamageResult result = CombatResolver.ResolveRangedContact(
            rangedStats, GetTargetDefenseStats(victim), resolveHitAtLaunch);
        if (result.didHit)
        {
            CombatResolver.ApplyDamage(attacker, victim,
                Mathf.RoundToInt(result.normalDamage * damageScale),
                Mathf.RoundToInt(result.armorPiercingDamage * damageScale));
        }
        SpawnImpactEffect(result.didHit ? hitImpactPrefab : missImpactPrefab, point);

        if (contactedSoldiers.Count >= Mathf.Max(1, maximumSoldierHits))
        {
            FinishPhysicalImpact(point, result.didHit, false);
            return true;
        }

        damageScale *= Mathf.Clamp01(pierceDamageRetention);
        return false;
    }

    /// <summary>Explosion occurs once, at the terminal impact or planned flight endpoint.</summary>
    void FinishPhysicalImpact(Vector3 point, bool hit, bool spawnContactEffect)
    {
        if (!hasInitialized) return;
        hasInitialized = false;
        if (spawnContactEffect)
            SpawnImpactEffect(hit ? hitImpactPrefab : missImpactPrefab, point);

        if (explosionRadius > 0f)
        {
            SpawnImpactEffect(explosionImpactPrefab, point);
            int count = QueryOverlap(point, explosionRadius, soldierMask);
            for (int i = 0; i < count; i++)
            {
                SoldierController victim = GetValidVictim(overlapHits[i]);
                if (victim == null) continue;

                // One damage event per soldier per projectile, even with multiple colliders.
                contactedSoldiers.Add(victim);
                CombatResolver.ApplyDamage(attacker, victim,
                    Mathf.RoundToInt(rangedStats.missileDamage * explosionDamageMultiplier),
                    Mathf.RoundToInt(rangedStats.armorPiercingDamage * explosionDamageMultiplier));
            }
        }
        Destroy(gameObject);
    }

    void Finish()
    {
        hasInitialized = false;
        Destroy(gameObject);
    }

    Vector3 EvaluateArcPosition(float progress)
    {
        Vector3 linearPosition = Vector3.Lerp(
            launchPoint,
            impactPoint,
            progress);

        if (!useArc)
            return linearPosition;

        float resolvedArcHeight = GetResolvedArcHeight();
        float arcOffset = Mathf.Sin(progress * Mathf.PI) * resolvedArcHeight;

        return linearPosition + Vector3.up * arcOffset;
    }

    float GetResolvedArcHeight()
    {
        Vector3 flatLaunchPoint = launchPoint;
        Vector3 flatImpactPoint = impactPoint;

        flatLaunchPoint.y = 0f;
        flatImpactPoint.y = 0f;

        float horizontalDistance = Vector3.Distance(
            flatLaunchPoint,
            flatImpactPoint);
        
        float distanceBasedArcHeight =
            arcHeight +
            horizontalDistance * arcHeightPerMeter;

        return Mathf.Clamp(
            distanceBasedArcHeight,
            minArcHeight,
            maxArcHeight);
    }

    DamageResult ResolvePlannedDamageResult()
    {
        if (!resolveHitAtLaunch)
        {
            return new DamageResult
            {
                didHit = true,
                normalDamage = Mathf.Max(0, rangedStats.missileDamage),
                armorPiercingDamage = Mathf.Max(0, rangedStats.armorPiercingDamage),
                totalDamage = Mathf.Max(0, rangedStats.missileDamage) + Mathf.Max(0, rangedStats.armorPiercingDamage)
            };
        }

        return CombatResolver.ResolveRangedHit(
            rangedStats,
            GetTargetDefenseStats(target));
    }

    Vector3 ResolveInitialImpactPoint()
    {
        Vector3 targetPoint = GetTargetPoint(target);

        if (aimedAccurately || !useVisualMissOffset)
            return CorrectAim(targetPoint);

        Vector2 randomCircle = Random.insideUnitCircle;

        if (randomCircle.sqrMagnitude <= 0.0001f)
            randomCircle = Vector2.right;

        randomCircle.Normalize();

        float radius = usePhysicalHitDetection && rangedStats.spreadRadius > 0f
            ? rangedStats.spreadRadius : visualMissRadius;
        float missDistance = Random.Range(
            Mathf.Max(0f, radius * 0.35f), Mathf.Max(0f, radius));

        Vector3 missOffset = new Vector3(
            randomCircle.x,
            0f,
            randomCircle.y) * missDistance;

        return CorrectAim(targetPoint + missOffset);
    }

    // Match the existing flight model: duration is straight-line distance / speed,
    // with a minimum duration. The visual arc does not change travel time.
    Vector3 CorrectAim(Vector3 aimPoint)
    {
        if (!useAimCorrection || !useNonHomingArrows || target == null ||
            target.Motor == null || maximumLeadTime <= 0f)
            return aimPoint;

        Vector3 velocity = target.Motor.Velocity;
        velocity.y = 0f;
        if (velocity.sqrMagnitude <= 0.0001f)
            return aimPoint;

        Vector3 displacement = aimPoint - launchPoint;
        double speed = projectileSpeed;
        double a = Vector3.Dot(velocity, velocity) - speed * speed;
        double b = 2.0 * Vector3.Dot(displacement, velocity);
        double c = Vector3.Dot(displacement, displacement);
        double interceptTime = double.PositiveInfinity;

        // Solve |displacement + velocity * t| = projectileSpeed * t.
        if (System.Math.Abs(a) < 0.000001)
        {
            if (System.Math.Abs(b) > 0.000001)
            {
                double root = -c / b;
                if (root >= 0.0) interceptTime = root;
            }
        }
        else
        {
            double discriminant = b * b - 4.0 * a * c;
            if (discriminant >= 0.0)
            {
                double sqrt = System.Math.Sqrt(discriminant);
                double first = (-b - sqrt) / (2.0 * a);
                double second = (-b + sqrt) / (2.0 * a);
                if (first >= 0.0) interceptTime = first;
                if (second >= 0.0) interceptTime = System.Math.Min(interceptTime, second);
            }
        }

        // If interception is impossible, keep the original snapshot aim.
        if (double.IsInfinity(interceptTime) || double.IsNaN(interceptTime))
            return aimPoint;

        float horizon = Mathf.Min(maximumLeadTime, maxLifetime);
        float leadTime = Mathf.Min(horizon, Mathf.Max(minimumTravelTime, (float)interceptTime));
        return aimPoint + velocity * leadTime;
    }

    Vector3 GetTargetPoint(SoldierController targetSoldier)
    {
        if (targetSoldier == null)
            return transform.position + transform.forward;

        return targetSoldier.transform.position + targetOffset;
    }

    /// <summary>Compatibility path for prefabs using pre-resolved target damage.</summary>
    void ApplyLegacyImpact()
    {
        SpawnImpactEffect(plannedDamageResult.didHit ? hitImpactPrefab : missImpactPrefab, impactPoint);
        if (plannedDamageResult.didHit && target != null && target.IsAlive && target.Health != null)
            CombatResolver.ApplyDamage(attacker, target,
                plannedDamageResult.normalDamage, plannedDamageResult.armorPiercingDamage);

        Finish();
    }

    void SpawnImpactEffect(GameObject prefab, Vector3 point)
    {
        if (prefab != null) Instantiate(prefab, point, Quaternion.identity);
    }

    CombatDefenseStats GetTargetDefenseStats(SoldierController targetSoldier)
    {
        if (targetSoldier != null)
        {
            if (targetSoldier.Stats != null) return targetSoldier.Stats.defense;
            if (targetSoldier.Data != null) return targetSoldier.Data.defense;
        }
        return CombatDefenseStats.Default;
    }
}
