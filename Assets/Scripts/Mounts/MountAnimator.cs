using System.Collections.Generic;
using UnityEngine;

/// <summary>Mount presentation mirrors the rider's shared locomotion sample.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Animator))]
public class MountAnimator : MonoBehaviour
{
    [Header("References")]
    [SerializeField] private Animator animator;
    [SerializeField] private SoldierController soldierController;
    [Header("Locomotion")]
    [Min(0f)] [SerializeField] private float locomotionBlendDampTime = 0.12f;
    private SoldierAnimator rider;
    private SoldierActionState previousActionState;
    private readonly Dictionary<int, AnimatorControllerParameterType> parameters = new();
    private static readonly int IsWalking = Animator.StringToHash("isWalking");
    private static readonly int IsRunning = Animator.StringToHash("isRunning");
    private static readonly int IsMoving = Animator.StringToHash("IsMoving");
    private static readonly int MoveSpeed = Animator.StringToHash("MoveSpeed");
    private static readonly int Hit = Animator.StringToHash("Hit");
    private static readonly int Die = Animator.StringToHash("Die");

    void Awake()
    {
        if (animator == null) animator = GetComponent<Animator>();
        if (soldierController == null) soldierController = GetComponentInParent<SoldierController>();
        if (animator == null || animator.runtimeAnimatorController == null || soldierController == null)
        {
            Debug.LogError($"{name}: MountAnimator requires an Animator controller and owning soldier.", this);
            enabled = false;
            return;
        }
        foreach (var parameter in animator.parameters) parameters[parameter.nameHash] = parameter.type;
    }

    void Start()
    {
        rider = soldierController.SoldierAnimator;
        if (rider == null) Debug.LogWarning($"{name}: MountAnimator has no rider SoldierAnimator.", this);
    }

    void Update()
    {
        if (soldierController == null || animator == null) return;
        if (rider != null) rider.SampleLocomotion();
        bool moving = rider != null && rider.IsMovingVisual && soldierController.IsAlive && !soldierController.IsMovementLocked;
        bool running = moving && rider.IsRunningVisual;
        SetBool(IsMoving, moving);
        SetBool(IsWalking, moving && !running);
        SetBool(IsRunning, running);
        if (Has(MoveSpeed, AnimatorControllerParameterType.Float))
            animator.SetFloat(MoveSpeed, moving ? rider.LocomotionBlendValue : 0f, locomotionBlendDampTime, Time.deltaTime);
        SoldierActionState state = soldierController.ActionState;
        if (state == previousActionState) return;
        if (state == SoldierActionState.HitReact && Has(Hit, AnimatorControllerParameterType.Trigger)) animator.SetTrigger(Hit);
        if (state == SoldierActionState.Death)
        {
            if (Has(Hit, AnimatorControllerParameterType.Trigger)) animator.ResetTrigger(Hit);
            if (Has(Die, AnimatorControllerParameterType.Trigger)) animator.SetTrigger(Die);
        }
        previousActionState = state;
    }
    bool Has(int hash, AnimatorControllerParameterType type) => parameters.TryGetValue(hash, out var actual) && actual == type;
    void SetBool(int hash, bool value) { if (Has(hash, AnimatorControllerParameterType.Bool)) animator.SetBool(hash, value); }
}
