using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(SoldierController))]
public sealed class SoldierRuntimeInspector : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        if (!Application.isPlaying) return;
        var soldier = (SoldierController)target;
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Runtime — read only", EditorStyles.boldLabel);
        EditorGUILayout.LabelField("Alive", soldier.IsAlive.ToString());
        EditorGUILayout.LabelField("Action", soldier.ActionState.ToString());
        EditorGUILayout.LabelField("Movement locked", soldier.IsMovementLocked.ToString());
        EditorGUILayout.LabelField("Combat move locked", soldier.IsCombatMoveLocked.ToString());
        using (new EditorGUI.DisabledScope(true))
        {
            EditorGUILayout.ObjectField("Local target", soldier.CombatTarget, typeof(SoldierController), true);
            if (soldier.Combat != null)
            {
                EditorGUILayout.ObjectField("Pending target", soldier.Combat.PendingTarget, typeof(SoldierController), true);
                EditorGUILayout.FloatField("Attack elapsed", soldier.Combat.AttackElapsed);
                EditorGUILayout.FloatField("Cooldown", soldier.Combat.AttackCooldown);
                EditorGUILayout.Toggle("Impact consumed", soldier.Combat.HasReleasedAttack);
            }
        }
    }

    public override bool RequiresConstantRepaint() => Application.isPlaying;
}

[CustomEditor(typeof(SquadController))]
public sealed class SquadRuntimeInspector : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        if (!Application.isPlaying) return;
        var squad = (SquadController)target;
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Runtime — read only", EditorStyles.boldLabel);
        EditorGUILayout.LabelField("Initialized", squad.IsInitialized.ToString());
        EditorGUILayout.LabelField("Order", squad.CurrentOrder.ToString());
        EditorGUILayout.LabelField("State", squad.State.ToString());
        EditorGUILayout.LabelField("Previous state", squad.PreviousState.ToString());
        EditorGUILayout.LabelField("Time in state", Mathf.Max(0f, Time.time - squad.StateEnteredAt).ToString("F2"));
        EditorGUILayout.LabelField("Queued orders", squad.QueuedCommandCount.ToString());
        if (squad.Health != null)
            EditorGUILayout.LabelField("Health", squad.Health.CurrentHealth + " / " + squad.Health.MaxHealth);
        if (squad.Combat != null)
        {
            EditorGUILayout.LabelField("Guard position", squad.Combat.AutoEngagementGuardPosition?.ToString() ?? "None");
            EditorGUILayout.LabelField("Ammo", squad.Combat.CurrentRangedAmmunition + " / " + squad.Combat.MaximumRangedAmmunition);
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.ObjectField("Squad target", squad.Combat.TargetSquad, typeof(SquadController), true);
        }
    }

    public override bool RequiresConstantRepaint() => Application.isPlaying;
}
