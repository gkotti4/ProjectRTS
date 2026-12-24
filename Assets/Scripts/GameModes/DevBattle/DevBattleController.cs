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

    private sealed class Deployment
    {
        public SquadData data;
        public bool playerSide;
        public Vector3 position;
        public Quaternion rotation;
        public SquadController squad;
        public readonly HashSet<SoldierController> soldiers = new HashSet<SoldierController>();
    }

    private readonly List<Deployment> deployment = new List<Deployment>();
    private readonly List<SquadController> spawnedSquads = new List<SquadController>();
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
    public int DeploymentRevision { get; private set; }
    public const int PresetSlotCount = 3;

    [System.Serializable]
    private sealed class Preset
    {
        public int version = 1;
        public List<PresetEntry> entries = new List<PresetEntry>();
    }

    [System.Serializable]
    private sealed class PresetEntry
    {
        public string squadId;
        public string assetName;
        public bool playerSide;
        public Vector3 position;
        public Quaternion rotation;
    }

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
            DeploymentRevision++;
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
        entry.squad = squad;
        TrackSoldiers(entry);
        return true;
    }

    void TrackSoldiers(Deployment entry)
    {
        if (entry.squad == null) return;
        foreach (SoldierController soldier in entry.squad.Roster.Soldiers)
            if (soldier != null) entry.soldiers.Add(soldier);
    }

    // Include detached corpses even if the squad itself has already been eliminated.
    void Despawn(Deployment entry)
    {
        if (!ReferenceEquals(entry.squad, null))
            spawnedSquads.Remove(entry.squad);
        if (entry.squad != null)
        {
            TrackSoldiers(entry);
            entry.squad.DestroySquad();
        }
        entry.squad = null;
        foreach (SoldierController soldier in entry.soldiers)
            if (soldier != null) Destroy(soldier.gameObject);
        entry.soldiers.Clear();
    }

    public string GetDeploymentLabel(int index)
    {
        if (index < 0 || index >= deployment.Count) return string.Empty;
        Deployment entry = deployment[index];
        return $"#{index + 1} {(entry.playerSide ? "Player" : "Enemy")} - {entry.data.squadName}";
    }

    public void RemoveDeployment(int index, int expectedRevision)
    {
        if (rebuilding || expectedRevision != DeploymentRevision ||
            index < 0 || index >= deployment.Count) return;
        CancelPlacement();
        SelectionManager.Instance.DeselectAll();
        Deployment entry = deployment[index];
        Despawn(entry);
        deployment.RemoveAt(index);
        DeploymentRevision++;
        Status = $"Removed {entry.data.squadName} from the deployment.";
    }

    string PresetKey(int slot) =>
        "ProjectRTS.DevBattle.Preset.v1." + (string.IsNullOrEmpty(gameObject.scene.path) ? gameObject.scene.name : gameObject.scene.path) + "." + slot;

    bool ValidSlot(int slot) => slot >= 0 && slot < PresetSlotCount;

    public bool HasPreset(int slot) =>
        ValidSlot(slot) && PlayerPrefs.HasKey(PresetKey(slot));

    // Stable ID first. Older assets without an ID may use a unique asset name.
    SquadData ResolvePresetSquad(PresetEntry entry)
    {
        SquadData found = null;
        foreach (SquadData data in squadCatalog)
        {
            if (data == null) continue;
            bool matches = !string.IsNullOrWhiteSpace(entry.squadId)
                ? data.squadId == entry.squadId
                : data.name == entry.assetName;
            if (!matches) continue;
            if (found != null && found != data) return null;
            found = data;
        }
        return found;
    }

    public void SavePreset(int slot)
    {
        if (rebuilding || !ValidSlot(slot)) return;
        CancelPlacement();
        if (deployment.Count == 0) { Status = "Place squads before saving a preset."; return; }
        var preset = new Preset();
        foreach (Deployment entry in deployment)
        {
            var saved = new PresetEntry
            {
                squadId = entry.data.squadId,
                assetName = entry.data.name,
                playerSide = entry.playerSide,
                position = entry.position,
                rotation = entry.rotation
            };
            if (ResolvePresetSquad(saved) != entry.data)
            {
                Status = $"Cannot save: {entry.data.name} needs a unique squad ID or asset name.";
                return;
            }
            preset.entries.Add(saved);
        }
        try
        {
            PlayerPrefs.SetString(PresetKey(slot), JsonUtility.ToJson(preset));
            PlayerPrefs.Save();
            Status = $"Saved {deployment.Count} squads to preset {slot + 1}.";
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning("Dev Battle preset save failed: " + ex.Message, this);
            Status = "Preset save failed. See Console.";
        }
    }

    public void LoadPreset(int slot)
    {
        if (rebuilding || !ValidSlot(slot)) return;
        if (!HasPreset(slot)) { Status = $"Preset {slot + 1} is empty."; return; }

        // Resolve everything before removing the current armies.
        var resolved = new List<Deployment>();
        try
        {
            Preset preset = JsonUtility.FromJson<Preset>(PlayerPrefs.GetString(PresetKey(slot)));
            if (preset == null || preset.version != 1 || preset.entries == null || preset.entries.Count == 0)
            { Status = "Preset is invalid or unsupported."; return; }
            foreach (PresetEntry saved in preset.entries)
            {
                SquadData data = saved == null ? null : ResolvePresetSquad(saved);
                if (data == null || data.squadPrefab == null || data.soldierData == null || data.soldierData.prefab == null)
                { Status = "Preset has missing or ambiguous squad data. Current armies kept."; return; }
                if (!NavMesh.SamplePosition(saved.position, out NavMeshHit hit,
                    placementNavMeshSnapDistance, NavMesh.AllAreas))
                { Status = "Preset placement has no nearby NavMesh. Current armies kept."; return; }
                float rotationLength = Quaternion.Dot(saved.rotation, saved.rotation);
                if (float.IsNaN(rotationLength) || float.IsInfinity(rotationLength) || rotationLength < 0.001f)
                { Status = "Preset has an invalid rotation. Current armies kept."; return; }
                resolved.Add(new Deployment
                {
                    data = data, playerSide = saved.playerSide,
                    position = hit.position, rotation = saved.rotation.normalized
                });
            }
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning("Dev Battle preset load failed: " + ex.Message, this);
            Status = "Preset load failed. Current armies kept.";
            return;
        }
        StartCoroutine(RebuildArmies(false, resolved, slot));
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

    IEnumerator RebuildArmies(bool clearDeployment, List<Deployment> replacement = null, int presetSlot = -1)
    {
        rebuilding = true;
        CancelPlacement();
        EnemyAIEnabled = false;
        SelectionManager.Instance.DeselectAll();
        foreach (Deployment entry in deployment) Despawn(entry);
        spawnedSquads.Clear();
        // This is a dedicated sandbox: discard in-flight projectiles before the replay.
        foreach (ProjectileController projectile in FindObjectsByType<ProjectileController>(FindObjectsSortMode.None))
            Destroy(projectile.gameObject);
        yield return null;
        // Squad destruction schedules destruction of independent soldier objects.
        yield return null;
        int failed = 0;
        if (clearDeployment) deployment.Clear();
        else
        {
            if (replacement != null)
            {
                deployment.Clear();
                deployment.AddRange(replacement);
            }
            foreach (Deployment entry in deployment)
                if (!Spawn(entry)) failed++;
        }
        DeploymentRevision++;
        rebuilding = false;
        Status = clearDeployment ? "Armies cleared." : failed > 0
            ? $"Restore incomplete: {failed} spawn(s) failed."
            : presetSlot >= 0
                ? $"Loaded preset {presetSlot + 1}; faction upgrades retained."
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
            Deployment entry = deployment.Find(item => item.squad == squad);
            if (entry != null) TrackSoldiers(entry);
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
