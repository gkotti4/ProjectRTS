using UnityEngine;
using UnityEngine.AI;

/// -----------------------------------------------------------------------------
/// SoldierController
/// -----------------------------------------------------------------------------
///
/// Root gameplay component for an individual soldier inside a squad.
/// Owns soldier identity, owning squad/roster/faction references, slot assignment,
/// current combat target, component references, and committed SoldierActionState.
///
/// This class acts as the soldier-level coordinator and action gate. SoldierCombat
/// requests actions, SoldierController decides whether the action can start,
/// SoldierAnimator plays it, and animation events return here before notifying
/// combat.
///
/// Design role:
/// Soldier identity, action locking, death handling, selection redirection, and
/// coordination between combat, movement, animation, and health.
///
/// SoldierController is the 'OWNER' of a soldier.
/// It is the main 'COORDINATOR' for related scripts

[RequireComponent(typeof(NavMeshAgent))]
[RequireComponent(typeof(Collider))]
[RequireComponent(typeof(SoldierHealth))]
[RequireComponent(typeof(SoldierMotor))]
[RequireComponent(typeof(SoldierCombat))]
[RequireComponent(typeof(SoldierContactSensor))] // SESSION: FORMATION COMBAT

public class SoldierController : MonoBehaviour
{
    public SoldierData Data { get; private set; }
    public SquadController Squad { get; private set; }
    public SquadRoster Roster { get; private set; }
    public FactionInstance Faction { get; private set; }
    public SoldierRuntimeStats Stats { get; private set; }
    
    public SoldierRole Role { get; private set; } = SoldierRole.None;
    public SoldierController CombatTarget { get; private set; }
    public SoldierCombat Combat { get; private set; }
    public SoldierContactSensor ContactSensor { get; private set; }

    public SoldierHealth Health { get; private set; }
    public SoldierMotor Motor { get; private set; }
    public SoldierAnimator SoldierAnimator { get; private set; }
    public SoldierSelectionVisualUI SelectionVisual { get; private set; }
    public SoldierEquipmentController Equipment { get; private set; }
    public SoldierImpactPresentation ImpactPresentation { get; private set; }

    public WeaponProfile MeleeWeaponProfile =>
        Stats != null
            ? Stats.meleeWeaponProfile
            : Data != null
                ? Data.meleeWeaponProfile
                : null;

    public WeaponProfile RangedWeaponProfile =>
        Stats != null
            ? Stats.rangedWeaponProfile
            : Data != null
                ? Data.rangedWeaponProfile
                : null;

    public WeaponProfile ActiveWeaponProfile { get; private set; }
    public bool IsUsingMeleeWeapon =>
        ActiveWeaponProfile != null && ActiveWeaponProfile == MeleeWeaponProfile;
    public bool IsUsingRangedWeapon =>
        ActiveWeaponProfile != null && ActiveWeaponProfile == RangedWeaponProfile;
    public bool HasMeleeWeapon => MeleeWeaponProfile != null;
    public bool HasRangedWeapon => RangedWeaponProfile != null;

    public int CurrentRangedAmmunition { get; private set; } = 0;
    public int MaximumRangedAmmunition =>
        Stats != null ? Stats.ranged.ammunition : 0;

    public bool HasUnlimitedRangedAmmunition =>
        MaximumRangedAmmunition < 0;

    public bool HasRangedAmmunition =>
        HasRangedWeapon &&
        (HasUnlimitedRangedAmmunition || CurrentRangedAmmunition > 0);
    
    // -----------------------------------------------------------------------------
    // Prefab / Socket References
    // -----------------------------------------------------------------------------
    [Header("Combat Sockets")]
    [SerializeField] private Transform attackOrigin;

    // -----------------------------------------------------------------------------
    // Runtime Action Debug Constants
    // -----------------------------------------------------------------------------
    // These are intentionally not serialized.
    // They are watchdog values for catching missing animation events.
    private const bool actionDebugWarningsEnabled = true;
    private const float attackActionWarningSeconds = 3f;
    private const float attackActionFailsafeSeconds = 4f;
    private const float rangedAttackFailsafeGraceSeconds = 2f;

    // -----------------------------------------------------------------------------
    // Runtime Action Debug State
    // -----------------------------------------------------------------------------
    private float currentActionStartedAt = 0f;
    private float hitReactLockTimer = 0f;
    private float impactMovementLockTimer = 0f;
    private bool hasLoggedActionStuckWarning = false;

    public Transform AttackOrigin => attackOrigin != null ? attackOrigin : transform; // CHECK IF IMPLEMENTED

    public int SlotIndex { get; private set; } = -1;
    public Vector3 LastSlotPosition { get; private set; }

    public bool IsAlive => Health != null && Health.IsAlive; // performance issues when used in tick calls

    public SoldierActionState ActionState { get; private set; } = SoldierActionState.None;

    public bool IsActionLocked =>
        ActionState != SoldierActionState.None;

    private bool currentAttackAllowsMovement = false;

    public bool IsMovementLocked =>
        impactMovementLockTimer > 0f ||
        (ActionState == SoldierActionState.Attack && !currentAttackAllowsMovement) ||
        ActionState == SoldierActionState.HitReact ||
        ActionState == SoldierActionState.Death;

    public bool IsCombatMoveLocked =>
        Squad != null &&
        Squad.Combat != null &&
        Squad.Combat.IsSoldierCombatLocked(this);

    #region Unity Lifecycle

    void Awake()
    {
        Health = GetComponent<SoldierHealth>();
        Motor = GetComponent<SoldierMotor>();
        SoldierAnimator = GetComponentInChildren<SoldierAnimator>();
        Combat = GetComponent<SoldierCombat>();
        ContactSensor = GetComponent<SoldierContactSensor>();
        SelectionVisual = GetComponentInChildren<SoldierSelectionVisualUI>();
        Equipment = GetComponent<SoldierEquipmentController>();
        ImpactPresentation = GetComponent<SoldierImpactPresentation>();

        SetSelectionVisual(false);
        SetHoverVisual(false);

        // -------------------------------------------------------------------------
        // Validation
        // -------------------------------------------------------------------------
        if (Health == null)
            Debug.LogError($"{name}: SoldierController missing SoldierHealth.", this);

        if (Motor == null)
            Debug.LogError($"{name}: SoldierController missing SoldierMotor.", this);

        if (SoldierAnimator == null)
            Debug.LogWarning($"{name}: SoldierController has no SoldierAnimator in children. Animations/events will not fire.", this);

        if (Combat == null)
            Debug.LogError($"{name}: SoldierController missing SoldierCombat.", this);

        if (SelectionVisual == null)
            Debug.LogWarning($"{name}: SoldierController has no SoldierSelectionVisualUI in children. Selection/hover visuals will not show.", this);
    }

    void Update()
    {
        TickHitReactLock();
        TickImpactMovementLock();
        TickActionDebugWatchdog();
    }

    void OnDestroy()
    {
        if (Health != null)
        {
            Health.OnDamaged -= HandleDamaged;
            Health.OnDied -= HandleDeath;
        }
    }

    #endregion

    #region Initialization

    public void Initialize(
        SoldierData data,
        SquadController squad,
        SquadRoster roster,
        FactionInstance faction)
    {
        Data = data;
        Squad = squad;
        Roster = roster;
        Faction = faction;

        RefreshRuntimeStats(
            preserveHealthPercent: false,
            preserveRangedAmmunition: false);

        if (Stats != null)
        {
            Health.Initialize(Stats.health, Stats.defense.armor);
            Motor.ApplyStats(Stats.movement, Stats.body);
        }
        
        Combat.Initialize(this);

        Health.OnDamaged -= HandleDamaged;
        Health.OnDamaged += HandleDamaged;

        Health.OnDied -= HandleDeath;
        Health.OnDied += HandleDeath;

        EnsureSelectableTarget();

        // -------------------------------------------------------------------------
        // Validation
        // -------------------------------------------------------------------------
        if (Data == null)
            Debug.LogError($"{name}: Soldier Initialize validation failed. Data is null.", this);

        if (Squad == null)
            Debug.LogError($"{name}: Soldier Initialize validation failed. Squad is null.", this);

        if (Roster == null)
            Debug.LogError($"{name}: Soldier Initialize validation failed. Roster is null.", this);

        if (Faction == null)
            Debug.LogError($"{name}: Soldier Initialize validation failed. Faction is null.", this);

        if (Health == null)
            Debug.LogError($"{name}: Soldier Initialize validation failed. Health is null.", this);

        if (Motor == null)
            Debug.LogError($"{name}: Soldier Initialize validation failed. Motor is null.", this);

        if (Combat == null)
            Debug.LogError($"{name}: Soldier Initialize validation failed. Combat is null.", this);

        if (SoldierAnimator == null)
            Debug.LogWarning($"{name}: Soldier Initialize validation warning. SoldierAnimator is null.", this);

        if (SelectionVisual == null)
            Debug.LogWarning($"{name}: Soldier Initialize validation warning. SelectionVisual is null.", this);

        if (Data != null &&
            Data.meleeWeaponProfile == null &&
            Data.rangedWeaponProfile == null)
        {
            Debug.LogWarning(
                $"{name}: SoldierData has no melee or ranged weapon assigned. This soldier cannot attack.",
                this);
        }

        if (Data != null && Data.prefab == null)
            Debug.LogWarning($"{name}: SoldierData has no prefab assigned. This is okay only if this SoldierData is not used for spawning.", this);

        if (Data != null &&
            Data.rangedWeaponProfile != null &&
            attackOrigin == null)
        {
            Debug.LogWarning(
                $"{name}: Ranged soldier has no attackOrigin assigned. Projectile will spawn from soldier transform fallback.",
                this);
        }
    }


    public void RefreshRuntimeStats(
        bool preserveHealthPercent = true,
        bool preserveRangedAmmunition = true)
    {
        int previousMaximumRangedAmmunition = MaximumRangedAmmunition;
        int previousCurrentRangedAmmunition = CurrentRangedAmmunition;

        Stats = RuntimeStatResolver.ResolveSoldier(
            Data,
            Squad != null ? Squad.Data : null,
            Faction,
            Squad != null ? Squad.AppliedUpgradeStacks : null,
            Squad != null ? Squad.EquipmentLoadout : null,
            Squad != null ? Squad.VeterancyData : null,
            Squad != null ? Squad.VeterancyRank : 0);

        if (Stats == null)
            return;

        if (Health != null && Health.MaxHealth > 0)
            Health.ApplyStats(Stats.health, Stats.defense.armor, preserveHealthPercent);

        Motor?.ApplyStats(Stats.movement, Stats.body);

        RefreshRangedAmmunition(
            previousMaximumRangedAmmunition,
            previousCurrentRangedAmmunition,
            preserveRangedAmmunition);

        WeaponProfile previousActiveWeapon = ActiveWeaponProfile;
        ActiveWeaponProfile = ResolveRefreshedActiveWeapon(previousActiveWeapon);
        ApplyActiveWeaponPresentation();
    }


    void RefreshRangedAmmunition(
        int previousMaximumAmmunition,
        int previousCurrentAmmunition,
        bool preserveRangedAmmunition)
    {
        int resolvedMaximumAmmunition = MaximumRangedAmmunition;

        if (!HasRangedWeapon)
        {
            CurrentRangedAmmunition = 0;
            return;
        }

        if (resolvedMaximumAmmunition < 0)
        {
            CurrentRangedAmmunition = -1;
            return;
        }

        if (!preserveRangedAmmunition || previousMaximumAmmunition < 0)
        {
            CurrentRangedAmmunition = Mathf.Max(0, resolvedMaximumAmmunition);
            return;
        }

        CurrentRangedAmmunition = Mathf.Clamp(
            previousCurrentAmmunition,
            0,
            Mathf.Max(0, resolvedMaximumAmmunition));
    }

    public bool TryConsumeRangedAmmunition(int amount = 1)
    {
        amount = Mathf.Max(0, amount);

        if (!HasRangedAmmunition)
            return false;

        if (HasUnlimitedRangedAmmunition || amount == 0)
            return true;

        if (CurrentRangedAmmunition < amount)
            return false;

        CurrentRangedAmmunition -= amount;
        return true;
    }

    public bool SetActiveWeaponProfile(WeaponProfile weaponProfile)
    {
        if (weaponProfile != null &&
            weaponProfile != MeleeWeaponProfile &&
            weaponProfile != RangedWeaponProfile)
        {
            return false;
        }

        if (ActiveWeaponProfile == weaponProfile)
        {
            SoldierAnimator?.RefreshActiveWeaponParameter();
            return false;
        }

        // A committed attack belongs to the weapon that started it. Never carry a
        // ranged hold/release or melee swing across a weapon-mode transition.
        bool interruptedAttackForWeaponSwitch =
            ActionState == SoldierActionState.Attack;

        if (interruptedAttackForWeaponSwitch)
            CancelCurrentAction();

        ActiveWeaponProfile = weaponProfile;
        ApplyActiveWeaponPresentation(
            reassertAttackCancellation: interruptedAttackForWeaponSwitch);

        return true;
    }

    public bool UseMeleeWeapon() // Rename for clarity? 
    {
        if (MeleeWeaponProfile == null)
            return false;

        return SetActiveWeaponProfile(MeleeWeaponProfile);
    }

    public bool UseRangedWeapon() // Rename for clarity? SwitchSoldierWeapon? SwitchToRangedWeapon?
    {
        if (RangedWeaponProfile == null)
            return false;

        return SetActiveWeaponProfile(RangedWeaponProfile);
    }

    public bool UseDefaultWeapon()
    {
        return SetActiveWeaponProfile(ResolveDefaultWeapon());
    }

    WeaponProfile ResolveRefreshedActiveWeapon(WeaponProfile previousActiveWeapon)
    {
        if (previousActiveWeapon != null)
        {
            if (previousActiveWeapon == MeleeWeaponProfile)
                return MeleeWeaponProfile;

            if (previousActiveWeapon == RangedWeaponProfile)
                return RangedWeaponProfile;
        }

        return ResolveDefaultWeapon();
    }

    WeaponProfile ResolveDefaultWeapon()
    {
        return RangedWeaponProfile != null
            ? RangedWeaponProfile
            : MeleeWeaponProfile;
    }

    void ApplyActiveWeaponPresentation(
        bool reassertAttackCancellation = false)
    {
        WeaponProfile activeWeapon = ActiveWeaponProfile != null
            ? ActiveWeaponProfile
            : ResolveDefaultWeapon();

        if (SoldierAnimator != null)
        {
            SoldierAnimator.ApplyWeaponAnimationSettings(activeWeapon);
            SoldierAnimator.SwitchAnimatorController(
                activeWeapon != null
                    ? activeWeapon.animatorOverrideController
                    : null);

            SoldierAnimator.RefreshActiveWeaponParameter();

            if (reassertAttackCancellation)
                SoldierAnimator.ReassertAttackCancellationAfterWeaponSwitch();
        }

        if (Equipment != null)
        {
            WeaponSlot activeWeaponSlot = IsUsingRangedWeapon
                ? WeaponSlot.Ranged
                : WeaponSlot.Melee;

            Equipment.SetActiveWeapon(
                activeWeapon,
                activeWeaponSlot);

            Equipment.SetArmorProfile(
                Stats != null
                    ? Stats.armorProfile
                    : Data != null
                        ? Data.armorProfile
                        : null);
        }
    }

    public void SetSquad(
        SquadController squad,
        SquadRoster roster)
    {
        Squad = squad;
        Roster = roster;

        EnsureSelectableTarget();
        // Combat?.ApplyProfileFromSquad(); // not currently needed for  Combat, we don't use profile for soldier

        // -------------------------------------------------------------------------
        // Validation
        // -------------------------------------------------------------------------
        if (Squad == null)
            Debug.LogError($"{name}: SetSquad validation failed. Squad is null.", this);

        if (Roster == null)
            Debug.LogError($"{name}: SetSquad validation failed. Roster is null.", this);

        if (Combat == null)
            Debug.LogError($"{name}: SetSquad validation failed. Combat is null.", this);
    }
    
    /// Ensures this soldier redirects selection input to its owning squad.
    void EnsureSelectableTarget()
    {
        SelectionTarget target = GetComponentInChildren<SelectionTarget>();

        if (target == null)
            target = gameObject.AddComponent<SelectionTarget>();

        target.SetTarget(Squad);
    }

    #endregion

    #region Slot / Formation

    public void SetSlotIndex(int slotIndex)
    {
        SlotIndex = slotIndex;
    }

    public void SetLastSlotPosition(Vector3 position)
    {
        LastSlotPosition = position;
    }

    public void MoveToSlot(
        Vector3 slotPosition,
        float updateThreshold,
        float stoppingDistance = 0.1f,
        float speedMultiplier = 1f)
    {
        if (!IsAlive || IsMovementLocked || IsCombatMoveLocked)
            return;

        if (!Calc.OutOfRange(LastSlotPosition, slotPosition, updateThreshold))
            return;

        Motor.MoveTo(
            slotPosition,
            stoppingDistance,
            speedMultiplier);

        LastSlotPosition = slotPosition;
    }

    public void MoveToPoint(
        Vector3 position,
        float stoppingDistance = 0.1f,
        float speedMultiplier = 1f)
    {
        if (!IsAlive || IsMovementLocked || IsCombatMoveLocked)
            return;

        Motor.MoveTo(
            position,
            stoppingDistance,
            speedMultiplier);
    }

    public void Stop()
    {
        if (Motor == null)
            return;

        Motor.Stop();
    }

    #endregion

    #region Health / Death

    void HandleDamaged(
        SoldierHealth health,
        int appliedDamage)
    {
        if (appliedDamage <= 0)
            return;

        ImpactPresentation?.PlayDamagePulse(appliedDamage);
    }

    void HandleDeath(SoldierHealth health)
    {
        Stop();

        Role = SoldierRole.None;
        CombatTarget = null;

        Combat?.ClearCombat();

        TryBeginAction(SoldierActionState.Death);

        Roster?.NotifySoldierDied(this);

        Collider[] colliders = GetComponentsInChildren<Collider>();

        foreach (Collider col in colliders)
            col.enabled = false;

        Destroy(gameObject, 2f);
    }

    #endregion

    #region Selection Visuals

    public void SetSelectionVisual(bool visible)
    {
        // if (selectionVisual != null)
        //     selectionVisual.SetActive(visible);
        if (!SelectionVisual) return;
        SelectionVisual.SetSelected(visible);
        
    }

    public void SetHoverVisual(bool visible)
    {
        // if (hoverVisual != null)
        //     hoverVisual.SetActive(visible);
        if (!SelectionVisual) return;
        SelectionVisual.SetHovered(visible);
    }

    #endregion
    
    #region Team Colors
    public void ApplyTeamColors(
        Color selectionColor,
        Color hoverColor)
    {
        // SESSION: Team Visuals
        if (SelectionVisual == null)
            return;
        
        SelectionVisual.ApplyColors(selectionColor, hoverColor);
    }
    
    #endregion
    
    #region Action State

    public bool TryBeginAction(
        SoldierActionState newAction,
        bool allowMovementDuringAttack = false)
    {
        if (!CanBeginAction(newAction))
            return false;

        currentAttackAllowsMovement =
            newAction == SoldierActionState.Attack &&
            allowMovementDuringAttack;

        SoldierActionState previousAction = ActionState;

        if (previousAction != SoldierActionState.None &&
            previousAction != newAction)
        {
            SoldierAnimator?.HandleActionCancelled(previousAction);
            Combat?.HandleActionInterrupted(previousAction, newAction);
        }

        ActionState = newAction;
        currentActionStartedAt = Time.time;
        hasLoggedActionStuckWarning = false;

        if (newAction == SoldierActionState.HitReact)
        {
            hitReactLockTimer = Data != null
                ? Mathf.Max(0f, Data.hitReactLockDuration)
                : 1.0f;
        }
        else
        {
            hitReactLockTimer = 0f;
        }

        if (!currentAttackAllowsMovement)
            Stop();

        SoldierAnimator?.PlayAction(
            newAction,
            currentAttackAllowsMovement);

        return true;
    }

    public void CompleteAction(SoldierActionState completedAction)
    {
        if (ActionState != completedAction)
            return;

        ActionState = SoldierActionState.None;
        currentActionStartedAt = 0f;
        hitReactLockTimer = 0f;
        currentAttackAllowsMovement = false;
        hasLoggedActionStuckWarning = false;

        SoldierAnimator?.HandleActionCompleted(completedAction);
        Combat?.HandleActionCompleted(completedAction);
    }

    public void CancelCurrentAction(bool notifyCombat = true)
    {
        if (ActionState == SoldierActionState.None)
            return;

        if (ActionState == SoldierActionState.Death)
            return;

        SoldierActionState cancelledAction = ActionState;

        ActionState = SoldierActionState.None;
        currentActionStartedAt = 0f;
        hitReactLockTimer = 0f;
        currentAttackAllowsMovement = false;
        hasLoggedActionStuckWarning = false;

        SoldierAnimator?.HandleActionCancelled(cancelledAction);

        if (notifyCombat)
            Combat?.HandleActionInterrupted(cancelledAction, SoldierActionState.None);
    }

    bool CanBeginAction(SoldierActionState newAction)
    {
        if (newAction == SoldierActionState.None)
            return false;

        if (ActionState == SoldierActionState.Death)
            return false;

        if (newAction != SoldierActionState.Death && !IsAlive)
            return false;

        if (ActionState == SoldierActionState.None)
            return true;

        if (ActionState == newAction)
            return false;

        return GetActionPriority(newAction) > GetActionPriority(ActionState);
    }

    int GetActionPriority(SoldierActionState actionState)
    {
        switch (actionState)
        {
            case SoldierActionState.Death:
                return 100;

            case SoldierActionState.HitReact:
                return 50;

            case SoldierActionState.Attack:
                return 25;

            case SoldierActionState.None:
            default:
                return 0;
        }
    }

    void TickHitReactLock()
    {
        if (ActionState != SoldierActionState.HitReact)
            return;

        hitReactLockTimer -= Time.deltaTime;

        if (hitReactLockTimer <= 0f)
            CompleteAction(SoldierActionState.HitReact);
    }

    /// Temporarily blocks voluntary movement while preserving external impulse
    /// displacement. Used by visual launch / knockdown presentation so gameplay
    /// remains grounded on the NavMesh while the model appears airborne.
    public void ApplyImpactMovementLock(
        float duration,
        bool interruptCurrentAction = true)
    {
        if (!IsAlive)
            return;

        duration = Mathf.Max(0f, duration);

        impactMovementLockTimer = Mathf.Max(
            impactMovementLockTimer,
            duration);

        if (interruptCurrentAction &&
            ActionState != SoldierActionState.None &&
            ActionState != SoldierActionState.Death)
        {
            CancelCurrentAction();
        }

        // SoldierMotor.Stop only clears voluntary path/manual movement. External
        // push velocity remains active and continues resolving during this lock.
        Stop();
    }

    void TickImpactMovementLock()
    {
        if (impactMovementLockTimer <= 0f)
            return;

        impactMovementLockTimer = Mathf.Max(
            0f,
            impactMovementLockTimer - Time.deltaTime);
    }

    void TickActionDebugWatchdog()
    {
        if (ActionState != SoldierActionState.Attack)
            return;

        float elapsed = Time.time - currentActionStartedAt;
        float failsafeSeconds = ResolveAttackActionFailsafeSeconds();

        if (actionDebugWarningsEnabled &&
            !hasLoggedActionStuckWarning &&
            elapsed >= Mathf.Min(attackActionWarningSeconds, failsafeSeconds))
        {
            hasLoggedActionStuckWarning = true;

            Debug.LogWarning(
                $"{name}: Attack action has remained locked for {elapsed:0.00}s. " +
                $"It will be force-cancelled at {failsafeSeconds:0.00}s if the animation never completes.",
                this);
        }

        if (elapsed < failsafeSeconds)
            return;

        Debug.LogWarning(
            $"{name}: Recovering stuck Attack action after {elapsed:0.00}s. " +
            "The expected animation completion event was not received.",
            this);

        // Use the normal interruption path so SquadCombat clears any committed
        // melee target, projectile target/weapon, release timer, and other
        // action-owned runtime state. Presentation receives CancelAttack too.
        CancelCurrentAction();
    }

    float ResolveAttackActionFailsafeSeconds()
    {
        float failsafe = attackActionFailsafeSeconds;

        // Ranged attacks deliberately hold before release. Never let the watchdog
        // expire before the authored hold has had ample time to release and finish.
        WeaponProfile weapon = ActiveWeaponProfile;
        if (weapon != null && weapon.weaponKind == WeaponKind.Ranged)
        {
            failsafe = Mathf.Max(
                failsafe,
                weapon.animationRangedAttackHoldTime +
                rangedAttackFailsafeGraceSeconds);
        }

        return failsafe;
    }
    
    #endregion

    #region Combat Visuals / Animation Hooks

    public void OnAttackImpact()
    {
        Combat?.ResolveAttackImpact();
    }

    public void OnProjectileRelease()
    {
        Combat?.ResolveProjectileRelease();
    }

    public void OnAttackEnd()
    {
        CompleteAction(SoldierActionState.Attack);
    }

    public void OnHitEnd()
    {
        CompleteAction(SoldierActionState.HitReact);
    }

    #endregion

    #region Helpers
    
    public void SetCombatRole(SoldierRole role)
    {
        Role = role;
    }

    public void SetCombatTarget(SoldierController target)
    {
        CombatTarget = target;
    }

    public void ClearCombatTarget()
    {
        CombatTarget = null;
    }

    public void MoveToCombatPoint(
        Vector3 position,
        float stoppingDistance,
        float speedMultiplier = 1f)
    {
        if (!IsAlive || IsMovementLocked || IsCombatMoveLocked)
            return;

        Motor.MoveTo(position, stoppingDistance, speedMultiplier);
    }

    public void FaceToward(Vector3 position, float turnSpeed = 350f, bool suppressMotorVelocityRotation = true)
    {
        Vector3 dir = position - transform.position;
        dir.y = 0f;

        if (dir == Vector3.zero)
            return;

        Quaternion targetRotation = Quaternion.LookRotation(
            dir.normalized,
            Vector3.up);

        transform.rotation = Quaternion.RotateTowards(
            transform.rotation,
            targetRotation,
            turnSpeed * Time.deltaTime);

        if (suppressMotorVelocityRotation) // NEW
            Motor?.SuppressVelocityRotation();
    }
    
    #endregion

}
