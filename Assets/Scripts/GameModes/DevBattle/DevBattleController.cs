using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.EventSystems;

/// <summary>Standalone sandbox. Does not advance a campaign or resolve victory.</summary>
[DisallowMultipleComponent]
public sealed class DevBattleController : MonoBehaviour
{
    [Header("Catalog")]
    [SerializeField] private List<SquadData> squadCatalog = new List<SquadData>();
    [SerializeField] private List<UpgradeData> upgradeCatalog = new List<UpgradeData>();
    [Header("Placement")]
    [Min(0.1f)] [SerializeField] private float placementNavMeshSnapDistance = 2f;
    [Header("Enemy AI")]
    [Min(0.1f)] [SerializeField] private float aiThinkInterval = 0.75f;
    [Min(0f)] [SerializeField] private float aiTargetCrowdingPenalty = 14f;
    [Header("UI")]
    [SerializeField] private bool createRuntimePanel = true;

    private struct Deployment
    {
        public SquadData data;
        public bool playerSide;
        public Vector3 position;
        public Quaternion rotation;
    }

    private readonly List<Deployment> deployment = new List<Deployment>();
    private readonly List<SquadController> spawnedSquads = new List<SquadController>();
    private readonly HashSet<SoldierController> spawnedSoldiers = new HashSet<SoldierController>();
    private readonly Dictionary<SquadController, int> aiTargetCounts = new Dictionary<SquadController, int>();
    private SquadData placementData;
    private bool placementPlayerSide;
    private bool placementActive;
    private bool waitForPlacementRelease;
    private bool previousSelectionInput;
    private bool previousOrderInput;
    private bool rebuilding;
    private float aiThinkTimer;
    private DevBattlePanel panel;

    public IReadOnlyList<SquadData> SquadCatalog => squadCatalog;
    public IReadOnlyList<UpgradeData> UpgradeCatalog => upgradeCatalog;
    public bool EnemyAIEnabled { get; private set; }
    public bool PlacementActive => placementActive;
    public bool IsBusy => rebuilding;
    public string Status { get; private set; } = "Choose a squad to place.";
    public int DeploymentCount => deployment.Count;

    void Start()
    {
        if (GameManager.Instance == null || GameManager.Instance.PlayerFaction == null ||
            GameManager.Instance.EnemyFaction == null || SquadManager.Instance == null ||
            GameLayers.Instance == null || SelectionManager.Instance == null ||
            PlayerInputHandler.Instance == null)
        {
            Debug.LogError("Dev Battle requires the standard initialized battle-scene managers and factions.", this);
            enabled = false;
            return;
        }
        if (createRuntimePanel)
        {
            if (EventSystem.current == null)
            {
                Debug.LogError("Dev Battle panel requires the scene's existing EventSystem.", this);
                return;
            }
            panel = gameObject.AddComponent<DevBattlePanel>();
            panel.Initialize(this);
        }
    }

    void Update()
    {
        if (rebuilding) return;
        if (placementActive) TickPlacement();
        if (!EnemyAIEnabled || Time.timeScale <= 0f) return;
        aiThinkTimer -= Time.deltaTime;
        if (aiThinkTimer > 0f) return;
        aiThinkTimer = Mathf.Max(0.1f, aiThinkInterval);
        TickEnemyAI();
    }

    public void BeginPlacement(SquadData data, bool playerSide)
    {
        if (rebuilding || data == null) return;
        if (!placementActive)
        {
            previousSelectionInput = SelectionManager.Instance.TacticalInputEnabled;
            previousOrderInput = PlayerInputHandler.Instance.TacticalInputEnabled;
            SelectionManager.Instance.SetTacticalInputEnabled(false);
            PlayerInputHandler.Instance.SetTacticalInputEnabled(false);
        }
        placementData = data;
        placementPlayerSide = playerSide;
        placementActive = true;
        waitForPlacementRelease = true;
        Status = $"Place {data.squadName}: left click ground; Esc cancels.";
    }

    void TickPlacement()
    {
        if (Input.GetKeyDown(KeyCode.Escape)) { CancelPlacement(); return; }
        if (waitForPlacementRelease)
        {
            if (!Input.GetMouseButton(0)) waitForPlacementRelease = false;
            return;
        }
        if (!Input.GetMouseButtonDown(0) ||
            (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())) return;
        Camera camera = Camera.main;
        if (camera == null || !Physics.Raycast(camera.ScreenPointToRay(Input.mousePosition),
                out RaycastHit hit, Mathf.Infinity, GameLayers.Instance.GroundLayers))
        {
            Status = "Click valid battlefield ground.";
            return;
        }
        if (!NavMesh.SamplePosition(hit.point, out NavMeshHit navHit, placementNavMeshSnapDistance, NavMesh.AllAreas))
        {
            Status = "No NavMesh near that point.";
            return;
        }
        var entry = new Deployment
        {
            data = placementData, playerSide = placementPlayerSide, position = navHit.position,
            rotation = BattleMap.Instance != null ? BattleMap.Instance.GetDeploymentRotation(placementPlayerSide)
                : Quaternion.LookRotation(placementPlayerSide ? Vector3.forward : Vector3.back)
        };
        if (Spawn(entry))
        {
            deployment.Add(entry);
            Status = $"Placed {entry.data.squadName}. Click again to place more; Esc cancels.";
        }
    }

    public void CancelPlacement()
    {
        if (!placementActive) return;
        placementActive = false;
        placementData = null;
        if (SelectionManager.Instance != null) SelectionManager.Instance.SetTacticalInputEnabled(previousSelectionInput);
        if (PlayerInputHandler.Instance != null) PlayerInputHandler.Instance.SetTacticalInputEnabled(previousOrderInput);
        Status = "Placement finished.";
    }

    bool Spawn(Deployment entry)
    {
        FactionInstance faction = entry.playerSide ? GameManager.Instance.PlayerFaction : GameManager.Instance.EnemyFaction;
        SquadController squad = SquadFactory.SpawnSquad(entry.data, entry.position, entry.rotation, faction);
        if (squad == null) { Status = "Spawn failed; check squad prefab and data."; return false; }
        spawnedSquads.Add(squad);
        TrackSoldiers(squad);
        return true;
    }

    void TrackSoldiers(SquadController squad)
    {
        foreach (SoldierController soldier in squad.Roster.Soldiers)
            if (soldier != null) spawnedSoldiers.Add(soldier);
    }

    public void SetEnemyAI(bool enabled)
    {
        if (rebuilding) return;
        EnemyAIEnabled = enabled;
        aiThinkTimer = 0f;
        if (!enabled)
            foreach (SquadController squad in spawnedSquads)
                if (IsLiving(squad) && squad.Faction == GameManager.Instance.EnemyFaction)
                    squad.OrderStop();
        Status = enabled ? "Enemy AI issuing attack orders." : "Enemy AI off; local combat behavior remains active.";
    }

    void TickEnemyAI()
    {
        aiTargetCounts.Clear();
        FactionInstance enemy = GameManager.Instance.EnemyFaction;
        FactionInstance player = GameManager.Instance.PlayerFaction;
        foreach (SquadController squad in spawnedSquads)
        {
            if (!IsLiving(squad) || squad.Faction != enemy) continue;
            SquadController target = squad.Combat.TargetSquad;
            if (IsLiving(target) && target.Faction == player && squad.State != SquadState.Idle) CountTarget(target);
        }
        foreach (SquadController squad in spawnedSquads)
        {
            if (!IsLiving(squad) || squad.Faction != enemy) continue;
            SquadController target = squad.Combat.TargetSquad;
            if (IsLiving(target) && target.Faction == player && squad.State != SquadState.Idle) continue;
            SquadController best = null;
            float bestScore = float.PositiveInfinity;
            foreach (SquadController candidate in spawnedSquads)
            {
                if (!IsLiving(candidate) || candidate.Faction != player) continue;
                aiTargetCounts.TryGetValue(candidate, out int count);
                float score = Vector3.Distance(squad.transform.position, candidate.transform.position) + count * aiTargetCrowdingPenalty;
                if (score < bestScore) { best = candidate; bestScore = score; }
            }
            if (best == null) continue;
            CountTarget(best);
            squad.OrderAttack(best);
        }
    }

    void CountTarget(SquadController target)
    {
        aiTargetCounts.TryGetValue(target, out int count);
        aiTargetCounts[target] = count + 1;
    }

    static bool IsLiving(SquadController squad) => squad != null && squad.IsInitialized &&
        squad.Roster != null && squad.Roster.HasLivingSoldiers &&
        (squad.Morale == null || !squad.Morale.IsRoutingOrRouted);

    public int CountLiving(bool playerSide)
    {
        if (GameManager.Instance == null) return 0;
        FactionInstance faction = playerSide ? GameManager.Instance.PlayerFaction : GameManager.Instance.EnemyFaction;
        int count = 0;
        foreach (SquadController squad in spawnedSquads)
            if (IsLiving(squad) && squad.Faction == faction) count++;
        return count;
    }

    public void RestoreArmies()
    {
        if (!rebuilding) StartCoroutine(RebuildArmies(false));
    }

    public void ClearArmies()
    {
        if (!rebuilding) StartCoroutine(RebuildArmies(true));
    }

    IEnumerator RebuildArmies(bool clearDeployment)
    {
        rebuilding = true;
        CancelPlacement();
        EnemyAIEnabled = false;
        SelectionManager.Instance.DeselectAll();
        foreach (SquadController squad in spawnedSquads)
            if (squad != null) squad.DestroySquad();
        spawnedSquads.Clear();
        // Also remove detached corpses from earlier replenishments.
        foreach (SoldierController soldier in spawnedSoldiers)
            if (soldier != null) Destroy(soldier.gameObject);
        spawnedSoldiers.Clear();
        // This is a dedicated sandbox: discard in-flight projectiles before the replay.
        foreach (ProjectileController projectile in FindObjectsByType<ProjectileController>(FindObjectsSortMode.None))
            Destroy(projectile.gameObject);
        yield return null;
        // Squad destruction schedules destruction of independent soldier objects.
        yield return null;
        int failed = 0;
        if (clearDeployment) deployment.Clear();
        else foreach (Deployment entry in deployment)
            if (!Spawn(entry)) failed++;
        rebuilding = false;
        Status = clearDeployment ? "Armies cleared." : failed > 0
            ? $"Restore incomplete: {failed} spawn(s) failed."
            : "Original deployment restored; faction upgrades retained.";
    }

    public void HealAndReplenish(bool playerSide)
    {
        if (rebuilding) return;
        FactionInstance faction = playerSide ? GameManager.Instance.PlayerFaction : GameManager.Instance.EnemyFaction;
        foreach (SquadController squad in spawnedSquads)
        {
            if (!IsLiving(squad) || squad.Faction != faction) continue;
            squad.Roster.Replenish(squad.Roster.MissingSoldierCount);
            TrackSoldiers(squad);
            foreach (SoldierController soldier in squad.Roster.Soldiers)
                if (soldier != null && soldier.IsAlive) soldier.Health.Heal(soldier.Health.MaxHealth);
        }
        Status = "Living squads healed and replenished.";
    }

    public void ApplyUpgrade(UpgradeData upgrade, bool playerSide)
    {
        if (rebuilding || upgrade == null) return;
        FactionInstance faction = playerSide ? GameManager.Instance.PlayerFaction : GameManager.Instance.EnemyFaction;
        bool applied = GameManager.Instance.TryApplyFactionUpgrade(upgrade, faction, UpgradeGrantSource.Debug);
        Status = applied ? $"Applied {upgrade.upgradeName}." : "Upgrade rejected by normal upgrade rules.";
    }

    void OnDisable() { CancelPlacement(); EnemyAIEnabled = false; }
}
