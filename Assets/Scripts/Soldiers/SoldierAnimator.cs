using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Shared gameplay-to-animation interface. The prefab owns its controller,
/// transitions, masks and layers. No runtime controller or layer swapping.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Animator))]
public class SoldierAnimator : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Animator animator;
    [SerializeField] private SoldierController soldierController;
    [SerializeField] private SoldierMotor soldierMotor;

    [Header("Attack Variants")]
    [Min(1)] [SerializeField] private int meleeAttackVariantCount = 1;
    [Min(1)] [SerializeField] private int rangedAttackVariantCount = 1;
    [Min(1)] [SerializeField] private int chargeAttackVariantCount = 1;

    [Header("Locomotion")]
    [Tooltip("Minimum measured horizontal displacement speed (units/second) needed to animate movement.")]
    [Min(0f)] [SerializeField] private float locomotionVelocityDeadZone = 0.025f;
    [Min(0f)] [SerializeField] private float locomotionReleaseDelay = 0.04f;
    [Min(0f)] [SerializeField] private float locomotionBlendDampTime = 0.12f;
    [Min(0f)] [SerializeField] private float locomotionWalkBlendValue = 0.5f;
    [Min(0f)] [SerializeField] private float locomotionRunBlendValue = 1f;
    [SerializeField] private bool locomotionBackwardsWalkEnabled = true;
    [Range(-1f, 0f)] [SerializeField] private float locomotionBackwardsDotThreshold = -0.25f;

    [Header("Combat Presentation")]
    [SerializeField] private bool useCombatStateFromSquad = true;
    [SerializeField] private bool approachCountsAsCombat = true;
    [SerializeField] private bool useReserveRallyAnimation = true;
    [Range(0f, 1f)] [SerializeField] private float reserveRallyAnimationChance = 0.45f;
    [Min(0.1f)] [SerializeField] private float reserveRallyAnimationMinTime = 6f;
    [Min(0.1f)] [SerializeField] private float reserveRallyAnimationMaxTime = 12f;

    private readonly Dictionary<int, AnimatorControllerParameterType> parameters = new();
    private int locomotionSampleFrame = -1;
    private Vector3 locomotionPreviousPosition;
    private bool locomotionHasPositionSample;
    private float locomotionReleaseTimer;
    private float reserveRallyAnimationTimer;
    public bool IsMovingVisual { get; private set; }
    public bool IsRunningVisual { get; private set; }
    public float LocomotionBlendValue { get; private set; }

    private static readonly int IsMoving = Animator.StringToHash("IsMoving");
    private static readonly int MoveSpeed = Animator.StringToHash("MoveSpeed");
    private static readonly int InCombat = Animator.StringToHash("InCombat");
    private static readonly int IsUsingRangedWeapon = Animator.StringToHash("IsUsingRangedWeapon");
    private static readonly int IsAttacking = Animator.StringToHash("IsAttacking");
    private static readonly int Attack = Animator.StringToHash("Attack");
    private static readonly int ChargeAttack = Animator.StringToHash("ChargeAttack");
    private static readonly int Interrupt = Animator.StringToHash("Interrupt");
    private static readonly int AttackVariant = Animator.StringToHash("AttackVariant");
    private static readonly int HitReact = Animator.StringToHash("HitReact");
    private static readonly int Death = Animator.StringToHash("Death");
    private static readonly int Rally = Animator.StringToHash("Rally");

    void Awake()
    {
        if (animator == null) animator = GetComponent<Animator>();
        if (soldierController == null) soldierController = GetComponentInParent<SoldierController>();
        if (soldierMotor == null) soldierMotor = GetComponentInParent<SoldierMotor>();
        if (animator == null || animator.runtimeAnimatorController == null || soldierController == null || soldierMotor == null)
        {
            Debug.LogError($"{name}: SoldierAnimator requires a prefab controller, soldier and motor.", this);
            enabled = false;
            return;
        }
        foreach (var parameter in animator.parameters)
            parameters[parameter.nameHash] = parameter.type;
        ValidateParameter(Attack, AnimatorControllerParameterType.Trigger, "Attack");
        ValidateParameter(Interrupt, AnimatorControllerParameterType.Trigger, "Interrupt");
        ValidateParameter(Death, AnimatorControllerParameterType.Trigger, "Death");
        ValidateParameter(MoveSpeed, AnimatorControllerParameterType.Float, "MoveSpeed");
        reserveRallyAnimationTimer = NextRallyTime();
    }

    void ValidateParameter(int hash, AnimatorControllerParameterType type, string parameterName)
    {
        if (!Has(hash, type)) Debug.LogWarning($"{name}: Animator is missing {type} '{parameterName}'. Check the controller contract.", this);
    }

    void Update()
    {
        if (soldierController == null || animator == null) return;
        SampleLocomotion();
        SetBool(IsMoving, IsMovingVisual);
        if (Has(MoveSpeed, AnimatorControllerParameterType.Float))
            animator.SetFloat(MoveSpeed, LocomotionBlendValue, locomotionBlendDampTime, Time.deltaTime);
        SetBool(InCombat, IsInCombat());
        SetBool(IsAttacking, soldierController.ActionState == SoldierActionState.Attack);
        RefreshActiveWeaponParameter();
        TickReserveRally();
    }

    /// <summary>
    /// Samples actual horizontal movement of the soldier root, once per frame.
    /// Rider and mount share this sample regardless of their Update order.
    /// </summary>
    public void SampleLocomotion()
    {
        if (locomotionSampleFrame == Time.frameCount) return;

        bool consecutiveSample = locomotionHasPositionSample &&
            locomotionSampleFrame == Time.frameCount - 1;
        locomotionSampleFrame = Time.frameCount;

        if (soldierController == null)
        {
            locomotionHasPositionSample = false;
            ClearLocomotion();
            return;
        }

        // Sample the gameplay root, not the animated model or its bones.
        Vector3 position = soldierController.transform.position;
        Vector3 displacement = position - locomotionPreviousPosition;
        locomotionPreviousPosition = position;
        locomotionHasPositionSample = true;

        // Always advance the position baseline, including during movement locks.
        // Avoid a false movement spike on the first sample or after a skipped frame.
        if (!consecutiveSample || !soldierController.IsAlive || soldierController.IsMovementLocked)
        {
            ClearLocomotion();
            return;
        }

        if (Time.deltaTime <= 0f) return;

        displacement.y = 0f;
        Vector3 velocity = displacement / Time.deltaTime;
        bool moving = velocity.sqrMagnitude > locomotionVelocityDeadZone * locomotionVelocityDeadZone;
        if (moving) locomotionReleaseTimer = locomotionReleaseDelay;
        else locomotionReleaseTimer = Mathf.Max(0f, locomotionReleaseTimer - Time.deltaTime);
        IsMovingVisual = moving || locomotionReleaseTimer > 0f;
        SquadState state = soldierController.Squad != null ? soldierController.Squad.State : SquadState.Idle;
        IsRunningVisual = IsMovingVisual && (state == SquadState.Charging || state == SquadState.Routing);
        bool backwards = moving && locomotionBackwardsWalkEnabled &&
            Vector3.Dot(soldierController.transform.forward, velocity.normalized) <= locomotionBackwardsDotThreshold;
        if (backwards) IsRunningVisual = false;
        LocomotionBlendValue = !IsMovingVisual ? 0f : backwards ? -locomotionWalkBlendValue : IsRunningVisual ? locomotionRunBlendValue : locomotionWalkBlendValue;
    }

    void ClearLocomotion()
    {
        IsMovingVisual = false;
        IsRunningVisual = false;
        LocomotionBlendValue = 0f;
        locomotionReleaseTimer = 0f;
    }

    bool IsInCombat()
    {
        if (!useCombatStateFromSquad || soldierController.Squad == null || !soldierController.IsAlive) return false;
        SquadState state = soldierController.Squad.State;
        return state == SquadState.InCombat || state == SquadState.Charging || (approachCountsAsCombat && state == SquadState.ApproachingCombat);
    }

    public void RefreshActiveWeaponParameter() => SetBool(IsUsingRangedWeapon, soldierController != null && soldierController.IsUsingRangedWeapon);

    public void PlayAction(SoldierActionState actionState, bool preserveLocomotion = false)
    {
        if (animator == null) return;
        if (!preserveLocomotion)
        {
            ClearLocomotion();
            SetBool(IsMoving, false);
            if (Has(MoveSpeed, AnimatorControllerParameterType.Float)) animator.SetFloat(MoveSpeed, 0f);
        }
        // A newly committed action takes precedence over a reset requested
        // when the previous action was cancelled in the same frame.
        Reset(Interrupt);
        Reset(Attack); Reset(ChargeAttack); Reset(HitReact); Reset(Rally);
        SetBool(IsAttacking, actionState == SoldierActionState.Attack);
        switch (actionState)
        {
            case SoldierActionState.Attack:
                bool charge = preserveLocomotion && Has(ChargeAttack, AnimatorControllerParameterType.Trigger);
                int count = charge ? chargeAttackVariantCount : soldierController != null && soldierController.IsUsingRangedWeapon ? rangedAttackVariantCount : meleeAttackVariantCount;
                if (Has(AttackVariant, AnimatorControllerParameterType.Int)) animator.SetInteger(AttackVariant, Random.Range(1, Mathf.Max(1, count) + 1));
                RefreshActiveWeaponParameter();
                Trigger(charge ? ChargeAttack : Attack);
                break;
            case SoldierActionState.HitReact: Trigger(HitReact); break;
            case SoldierActionState.Death: Trigger(Death); break;
        }
    }

    /// <summary>
    /// Returns temporary animation states to the controller's normal idle or
    /// locomotion state. Presentation only: does not cancel gameplay actions.
    /// Death is terminal and must never be interrupted.
    /// </summary>
    public void InterruptAnimation()
    {
        if (animator == null ||
            (soldierController != null && soldierController.ActionState == SoldierActionState.Death))
            return;

        // Clear pending action triggers so the reset cannot accidentally
        // start a stale attack, hit reaction or rally.
        Reset(Attack);
        Reset(ChargeAttack);
        Reset(HitReact);
        Reset(Rally);
        SetBool(IsAttacking, false);
        Trigger(Interrupt);
    }

    /// <summary>Reset presentation when a temporary gameplay action finishes.</summary>
    public void HandleActionCompleted(SoldierActionState actionState)
    {
        if (actionState != SoldierActionState.None && actionState != SoldierActionState.Death)
            InterruptAnimation();
    }

    /// <summary>Reset presentation when a temporary gameplay action is cancelled.</summary>
    public void HandleActionCancelled(SoldierActionState actionState)
    {
        if (actionState != SoldierActionState.None && actionState != SoldierActionState.Death)
            InterruptAnimation();
    }

    bool Has(int hash, AnimatorControllerParameterType type) => animator != null && parameters.TryGetValue(hash, out var actual) && actual == type;
    void SetBool(int hash, bool value) { if (Has(hash, AnimatorControllerParameterType.Bool)) animator.SetBool(hash, value); }
    void Trigger(int hash) { if (Has(hash, AnimatorControllerParameterType.Trigger)) animator.SetTrigger(hash); }
    void Reset(int hash) { if (Has(hash, AnimatorControllerParameterType.Trigger)) animator.ResetTrigger(hash); }

    // Existing clip event names remain for serialized animation compatibility.
    // They no longer drive gameplay.
    public void OnAttackImpact() => soldierController?.OnAttackImpact();
    public void OnProjectileRelease() => soldierController?.OnProjectileRelease();
    public void OnAttackEnd() => soldierController?.OnAttackEnd();
    public void OnHitEnd() => soldierController?.OnHitEnd();
    public void OnHitReactEnd() => soldierController?.OnHitEnd();

    float NextRallyTime() => Random.Range(Mathf.Max(0.1f, reserveRallyAnimationMinTime), Mathf.Max(0.1f, reserveRallyAnimationMinTime, reserveRallyAnimationMaxTime));
    void TickReserveRally()
    {
        if (!useReserveRallyAnimation || !Has(Rally, AnimatorControllerParameterType.Trigger) || !soldierController.IsAlive || soldierController.Role != SoldierRole.Reserve || soldierController.IsActionLocked || IsMovingVisual) return;
        reserveRallyAnimationTimer -= Time.deltaTime;
        if (reserveRallyAnimationTimer > 0f) return;
        reserveRallyAnimationTimer = NextRallyTime();
        if (Random.value < reserveRallyAnimationChance)
        {
            Reset(Interrupt);
            Trigger(Rally);
        }
    }
}
