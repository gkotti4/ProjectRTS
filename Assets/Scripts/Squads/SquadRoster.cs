using System;
using System.Collections.Generic;
using UnityEngine;

/// -----------------------------------------------------------------------------
/// SquadRoster
/// -----------------------------------------------------------------------------
///
/// Owns the runtime soldier list for a squad.
/// Handles spawning starting soldiers from SquadData/SoldierData, assigning slot
/// indices, tracking living/existing soldiers, and notifying the squad when
/// members die or are removed.
///
/// This class is the authority for squad membership. Other systems may read the
/// roster, but should not directly own or rebuild the soldier list.
///
/// Design role:
/// The squad's "membership/body" system.
///
public class SquadRoster : MonoBehaviour
{
    public event Action<SquadRoster> OnRosterChanged;

    private Transform soldierParent; // WAS serialized

    private readonly List<SoldierController> soldiers = new List<SoldierController>();

    private SquadController squad;
    private SquadData squadData;
    private FactionInstance _faction;

    public IReadOnlyList<SoldierController> Soldiers => soldiers;
    public int Count => GetExistingCount();
    public int LivingCount => GetLivingCount();
    public bool HasLivingSoldiers => LivingCount > 0;
    public FactionInstance Faction => _faction;

    public void Initialize(
        SquadController owner,
        SquadData data,
        FactionInstance ownerFactionInstance,
        int startingSoldierCountOverride = -1)
    {
        squad = owner;
        squadData = data;
        _faction = ownerFactionInstance;

        if (soldierParent == null)
            soldierParent = GetOrCreateRuntimeSoldierParent(); // Big Play

        DestroyAllSoldiers();
        SpawnStartingSoldiers(startingSoldierCountOverride);

        OnRosterChanged?.Invoke(this);
    }
    
    public void AddExistingSoldier(SoldierController soldier)
    {
        if (soldier == null)
            return;

        if (soldiers.Contains(soldier))
            return;

        if (soldierParent == null)
            soldierParent = GetOrCreateRuntimeSoldierParent();

        soldier.transform.SetParent(soldierParent, true);

        soldiers.Add(soldier);
        soldier.SetSquad(squad, this);
        soldier.SetSlotIndex(soldiers.Count - 1);

        OnRosterChanged?.Invoke(this);
    }

    public void RemoveSoldier(SoldierController soldier)
    {
        if (soldier == null)
            return;

        if (!soldiers.Remove(soldier))
            return;

        ReassignLivingSlotIndices();
        OnRosterChanged?.Invoke(this);

        if (!HasLivingSoldiers)
            HandleEmptySquad();
    }

    public void NotifySoldierDied(SoldierController soldier)
    {
        if (soldier != null)
            soldier.SetSlotIndex(-1);

        OnRosterChanged?.Invoke(this);

        // Do not compact slots during active melee.
        // Mid-combat compaction is what causes flipping/crossing.
        // TODO: CHECK IF WORKS - We want units to look more natural and not immediately reassign slots
        // if (squad != null &&
        //     squad.State != SquadState.InCombat &&
        //     squad.State != SquadState.ApproachingCombat &&
        //     squad.State != SquadState.Charging)
        // {
        //     ReassignLivingSlotIndices();
        //
        //     if (squad.Formation != null)
        //         squad.Formation.Rebuild();
        //
        //     if (squad.Movement != null)
        //         squad.Movement.BeginReform(false);
        // }

        if (!HasLivingSoldiers)
            HandleEmptySquad();
    }

    void SpawnStartingSoldiers(int startingSoldierCountOverride = -1)
    {
        if (squadData == null)
        {
            Debug.LogError($"{name}: SquadRoster has no SquadData.");
            return;
        }

        SoldierData soldierData = squadData.soldierData;

        if (soldierData == null)
        {
            Debug.LogError($"{name}: SquadData has no SoldierData.");
            return;
        }

        if (soldierData.prefab == null)
        {
            Debug.LogError($"{name}: SoldierData has no Soldier prefab.");
            return;
        }

        int authoredStartingCount = squad != null && squad.Stats != null
            ? Mathf.Max(1, squad.Stats.capacity.startingSoldierCount)
            : Mathf.Max(1, squadData.ResolvedStartingSoldierCount);

        int maximumCount = squad != null && squad.Stats != null
            ? Mathf.Max(1, squad.Stats.capacity.maximumSoldierCount)
            : Mathf.Max(1, squadData.maxSoldierCount);

        int count = startingSoldierCountOverride >= 0
            ? Mathf.Clamp(startingSoldierCountOverride, 1, maximumCount)
            : Mathf.Clamp(authoredStartingCount, 1, maximumCount);

        for (int i = 0; i < count; i++)
            SpawnSoldier(i, count);
    }

    SoldierController SpawnSoldier(int index, int count)
    {
        Vector3 position = GetInitialSpawnPosition(index, count);
        SoldierData data = squadData.soldierData;
        SoldierController soldier = Instantiate(data.prefab, position, transform.rotation, soldierParent);
        soldier.Initialize(data, squad, this, _faction);
        soldier.SetSlotIndex(index);
        soldier.SetLastSlotPosition(position);
        soldiers.Add(soldier);
        return soldier;
    }

    // Replace losses only. An under-strength deployment must not grow to the prefab cap.
    public int MissingSoldierCount
    {
        get
        {
            if (squad == null || !squad.IsInitialized)
                return 0;

            var capacity = squad.Stats.capacity;
            int target = Mathf.Min(squad.Health.TotalSoldiers,
                Mathf.Min(capacity.startingSoldierCount, capacity.maximumSoldierCount));
            return Mathf.Max(0, target - LivingCount);
        }
    }

    public int Replenish(int requested)
    {
        if (requested <= 0 || !HasLivingSoldiers || squad == null ||
            (squad.Morale != null && squad.Morale.HasRoutedOffField))
            return 0;

        int amount = Mathf.Min(requested, MissingSoldierCount);
        if (amount == 0)
            return 0;

        if (soldierParent == null)
            soldierParent = GetOrCreateRuntimeSoldierParent();

        // Dead bodies already own their delayed destruction. Drop their roster entries
        // so a subsequent stat refresh cannot count them alongside replacements.
        soldiers.RemoveAll(soldier => soldier == null || !soldier.IsAlive);
        squad.Movement.SyncRootToLivingSoldierCenter();
        int targetCount = soldiers.Count + amount;
        TeamVisualSettings visuals = _faction.Visuals;
        for (int i = soldiers.Count; i < targetCount; i++)
        {
            SoldierController soldier = SpawnSoldier(i, targetCount);
            soldier.ApplyTeamColors(visuals.selectionColor, visuals.hoverColor);
            soldier.SetSelectionVisual(squad.IsSelected);
        }

        // An earlier upgrade may have recalculated max HP from a smaller roster.
        // Preserve the starting denominator unless the live roster outgrows it.
        int liveMaximum = 0;
        foreach (SoldierController soldier in soldiers)
            liveMaximum += soldier.Health.MaxHealth;
        if (liveMaximum > squad.Health.MaxHealth)
            squad.Health.RefreshMaximumHealthFromRoster();

        squad.Formation.Rebuild();
        if (squad.State != SquadState.Routing)
        {
            squad.Movement.BeginReform();
            squad.SetState(SquadState.Reforming);
        }

        OnRosterChanged?.Invoke(this);
        return amount;
    }

    Vector3 GetInitialSpawnPosition(int index, int count)
    {
        int unitsPerRow = squad != null && squad.Stats != null
            ? Mathf.Max(1, squad.Stats.formation.defaultUnitsPerRow)
            : Mathf.Max(1, squadData.defaultUnitsPerRow);
        float spacing = squad != null && squad.Stats != null
            ? Mathf.Max(0.1f, squad.Stats.formation.spacing)
            : Mathf.Max(0.1f, squadData.defaultSpacing);

        int row = index / unitsPerRow;
        int col = index % unitsPerRow;

        int unitsInRow = Mathf.Min(unitsPerRow, count - row * unitsPerRow);
        float rowWidth = (unitsInRow - 1) * spacing;

        Vector3 right = transform.right;
        Vector3 back = -transform.forward;

        return transform.position +
               right * (col * spacing - rowWidth / 2f) +
               back * (row * spacing);
    }

    int GetLivingCount()
    {
        int living = 0;

        foreach (SoldierController soldier in soldiers)
        {
            if (soldier != null && soldier.IsAlive)
                living++;
        }

        return living;
    }

    void ReassignLivingSlotIndices()
    {
        int nextSlotIndex = 0;

        foreach (SoldierController soldier in soldiers)
        {
            if (soldier == null)
                continue;

            if (!soldier.IsAlive)
            {
                soldier.SetSlotIndex(-1);
                continue;
            }

            soldier.SetSlotIndex(nextSlotIndex);
            nextSlotIndex++;
        }
    }

    public void DestroyAllSoldiers()
    {
        for (int i = soldiers.Count - 1; i >= 0; i--)
        {
            if (soldiers[i] != null)
                Destroy(soldiers[i].gameObject);
        }

        soldiers.Clear();
    }

    void HandleEmptySquad() // check?
    {
        // Final behavior can move to SquadController later.
        Destroy(gameObject); 
    }
    
    /// Runtime soldiers must not be parented under the squad root.
    /// The squad root is a virtual formation anchor, and moving it should not
    /// physically drag soldier NavMeshAgents through the world.
    Transform GetOrCreateRuntimeSoldierParent()
    {
        GameObject parentObject = GameObject.Find("Runtime Soldiers");

        if (parentObject == null)
            parentObject = new GameObject("Runtime Soldiers");

        return parentObject.transform;
    }
    
    int GetExistingCount()
    {
        int count = 0;

        foreach (SoldierController soldier in soldiers)
        {
            if (soldier != null)
                count++;
        }

        return count;
    }
}


