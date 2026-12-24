using UnityEngine;

/// <summary>Soldier-owned attack commitment and cooldown. SquadCombat supplies tactical decisions.</summary>
[DisallowMultipleComponent]
public class SoldierCombat : MonoBehaviour
{
    private SoldierController soldier;
    private readonly SoldierActionTimeline timeline = new SoldierActionTimeline();

    public SoldierController CurrentTarget => soldier != null ? soldier.CombatTarget : null;
    public bool HasTarget => CurrentTarget != null && CurrentTarget.IsAlive;
    public bool IsAttacking => soldier != null && soldier.ActionState == SoldierActionState.Attack;
    public bool IsHitReacting => soldier != null && soldier.ActionState == SoldierActionState.HitReact;
    public float AttackCooldown { get; private set; }
    public float AttackElapsed => timeline.Elapsed;
    public bool HasReleasedAttack => timeline.ImpactConsumed;
    public SoldierController PendingTarget => timeline.Active && !timeline.ImpactConsumed ? committedTarget : null;
    public WeaponProfile PendingWeapon => PendingTarget != null ? committedWeapon : null;

    private SoldierController committedTarget;
    private WeaponProfile committedWeapon;
    private MeleeCombatStats committedMelee;
    private RangedCombatStats committedRanged;
    private bool committedIsRanged;
    private bool committedCharge;
    private uint actionVersion;

    // Tactical runtime belongs to the soldier. SquadCombat still coordinates the
    // existing formation algorithms using these values.
    internal float TargetRefreshTimer;
    internal float ReserveSideStepTimer;
    internal float ReserveBlockedSitTimer;
    internal float ReserveBehindFriendlySearchTimer;
    internal bool ReserveBlocked;
    internal Vector3? ReserveSideStepDestination;
    internal Vector3? ReserveBehindFriendlyDestination;
    internal SoldierController DisengagementCandidate;
    internal SoldierController DisengagementTarget;
    internal float DisengagementTime;

    internal void ResetTacticalState(bool keepDisengagement, bool keepAttack)
    {
        soldier.ClearCombatTarget();
        TargetRefreshTimer = 0f;
        ReserveSideStepTimer = 0f;
        ClearReserveState();
        DisengagementCandidate = null;
        if (!keepDisengagement)
        {
            DisengagementTarget = null;
            DisengagementTime = 0f;
        }
        if (!keepAttack && IsAttacking) soldier.CancelCurrentAction();
    }

    internal void ClearReserveState()
    {
        ReserveBlocked = false;
        ReserveBlockedSitTimer = 0f;
        ReserveSideStepDestination = null;
        ReserveBehindFriendlyDestination = null;
        ReserveBehindFriendlySearchTimer = 0f;
    }

    void Awake() => soldier = GetComponent<SoldierController>();
    public void Initialize(SoldierController owner) => soldier = owner;

    /// <summary>Commits target, weapon and damage values before the action can advance.</summary>
    public bool TryAttack(SoldierController target, WeaponProfile weapon, float cooldown, bool charge = false)
    {
        if (soldier == null || target == null || !target.IsAlive || weapon == null ||
            (!charge && AttackCooldown > 0f) ||
            soldier.ActiveWeaponProfile != weapon ||
            !soldier.TryBeginAction(SoldierActionState.Attack, charge))
            return false;

        committedTarget = target;
        committedWeapon = weapon;
        committedIsRanged = weapon.weaponKind == WeaponKind.Ranged;
        committedCharge = charge;
        committedMelee = soldier.Stats != null ? soldier.Stats.melee : weapon.melee;
        committedRanged = soldier.Stats != null ? soldier.Stats.ranged : weapon.ranged;
        SoldierData data = soldier.Data;
        float windup = charge ? (data != null ? data.chargeWindup : 0.15f)
            : committedIsRanged ? (data != null ? data.rangedWindup : 0.65f) : (data != null ? data.meleeWindup : 0.35f);
        float recovery = charge ? (data != null ? data.chargeRecovery : 0.35f)
            : committedIsRanged ? (data != null ? data.rangedRecovery : 0.45f) : (data != null ? data.meleeRecovery : 0.45f);
        timeline.Begin(windup, recovery);
        actionVersion++;
        SetAttackCooldown(cooldown);
        return true;
    }

    public void SetAttackCooldown(float seconds) => AttackCooldown = Mathf.Max(0f, seconds);

    /// <summary>Advance even while out of combat, so issuing a move cannot reset attack cadence.</summary>
    public void Tick(float dt)
    {
        if (soldier == null || !soldier.IsAlive || dt <= 0f) return;
        AttackCooldown = Mathf.Max(0f, AttackCooldown - dt);
        if (!IsAttacking) return;
        if (!timeline.Active)
        {
            soldier.CancelCurrentAction();
            return;
        }
        uint version = actionVersion;
        SoldierActionTimeline.Step step = timeline.Advance(dt);
        if (step == SoldierActionTimeline.Step.Impact)
        {
            SoldierController target = committedTarget;
            WeaponProfile weapon = committedWeapon;
            // The timeline consumes impact before invoking any gameplay callbacks.
            if (target != null && target.IsAlive && soldier.ActiveWeaponProfile == weapon)
            {
                SquadCombat squadCombat = soldier.Squad != null ? soldier.Squad.Combat : null;
                if (squadCombat != null)
                {
                    if (committedIsRanged)
                        squadCombat.ReleaseCommittedProjectile(soldier, target, weapon, committedRanged);
                    else
                        squadCombat.ResolveCommittedMelee(soldier, target, committedMelee, committedCharge);
                }
            }
            // Damage callbacks may have interrupted/replaced this action.
            if (version != actionVersion || !IsAttacking) return;
            step = timeline.Advance(0f);
        }
        if (step == SoldierActionTimeline.Step.Complete)
            soldier.CompleteAction(SoldierActionState.Attack);
    }

    public void ClearCombat()
    {
        if (soldier == null) return;
        if (IsAttacking) soldier.CancelCurrentAction();
        soldier.ClearCombatTarget();
    }

    public void HandleActionCompleted(SoldierActionState action)
    {
        if (action == SoldierActionState.Attack) ClearCommitment();
    }

    public void HandleActionInterrupted(SoldierActionState action, SoldierActionState next)
    {
        if (action == SoldierActionState.Attack) ClearCommitment();
    }

    void ClearCommitment()
    {
        timeline.Cancel();
        committedTarget = null;
        committedWeapon = null;
        actionVersion++;
    }
}
