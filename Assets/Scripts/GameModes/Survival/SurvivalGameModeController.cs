using System.Collections.Generic;
using UnityEngine;

[DefaultExecutionOrder(100)]
public sealed class SurvivalGameModeController : MonoBehaviour
{
    public enum Phase { Preparation, WaveActive, Victory, Defeat, Error, Setup }
    public Phase State { get; private set; } = Phase.Setup;

    public event System.Action<Phase> OnSurvivalStateChanged;
    public event System.Action OnUpgradeChoiceResolved;
    public bool HasPendingUpgradeChoice { get; private set; }
    public bool CanStartNextWave => State == Phase.Preparation && HasNextWave && !HasPendingUpgradeChoice;
    public int CurrentWaveIndex { get; private set; } = -1;
    public int WaveNumber => CurrentWaveIndex + 1;
    public int TotalWaveCount => waves.Count > 0 ? waves.Count : 2;
    public bool HasNextWave => WaveNumber < TotalWaveCount && State != Phase.Defeat && State != Phase.Error;
    public int CurrentCurrency { get; private set; }
    public int WavesCleared { get; private set; }
    public int TotalCasualtiesSuffered { get; private set; }
    public int TotalDamageDealt { get; private set; }
    public float RunBattleTime { get; private set; }
    public int SurvivingPlayerSquadCount => battle != null ? battle.SurvivingPlayerSquadCount : 0;
    public bool IsFinalWave => CurrentWaveIndex >= 0 && CurrentWaveIndex == TotalWaveCount - 1;
    public string CurrentWaveDisplayName => GetWaveDisplayName(CurrentWaveIndex);
    public string NextWaveDisplayName => HasNextWave ? GetWaveDisplayName(CurrentWaveIndex + 1) : string.Empty;
    public string NextWavePreviewText => HasNextWave ? GetWavePreviewText(CurrentWaveIndex + 1) : string.Empty;
    public string NextWaveArmySummary => HasNextWave ? BuildWaveArmySummary(CurrentWaveIndex + 1) : string.Empty;

    [Tooltip("Ordered waves. Leave empty to use the original two slots and test defaults.")]
    [SerializeField] private List<SurvivalWaveData> waves = new List<SurvivalWaveData>();
    [SerializeField] private SurvivalWaveData firstWave;
    [SerializeField] private SurvivalWaveData secondWave;

    [Header("Preparation recovery")]
    [SerializeField, Range(0f, 1f)] private float survivalRecoveryHealFraction = 0.50f;
    [SerializeField, Range(0f, 1f)] private float survivalRecoveryCasualtyReplenishFraction = 0.25f;

    public int LastRecoveryHealthRestored { get; private set; }
    public int LastRecoverySoldiersRestored { get; private set; }

    [Header("Preparation rewards")]
    [SerializeField] private List<UpgradeData> upgradePool = new List<UpgradeData>();
    [SerializeField] private UpgradeSelectionPanelUI upgradePanel;
    private BattleGameModeController battle;
    private int activeReward;
    private readonly UpgradeRewardSelection rewardSelection = new UpgradeRewardSelection();
    private List<UpgradeData> currentOffer = new List<UpgradeData>();

#if UNITY_EDITOR
    [UnityEditor.MenuItem("Tools/Project RTS/Start Survival (Play Mode)")]
    static void LaunchFromHub()
    {
        if (!Application.isPlaying || BattleGameModeController.Instance == null ||
            BattleGameModeController.Instance.State != BattleGameState.Setup ||
            FindFirstObjectByType<SurvivalGameModeController>() != null)
        {
            Debug.LogWarning("Start Survival in Play Mode while the battle is still in Setup.");
            return;
        }

        var run = BattleGameModeController.Instance.gameObject.AddComponent<SurvivalGameModeController>();
        // This editor-only launch creates a component without Inspector references.
        foreach (string guid in UnityEditor.AssetDatabase.FindAssets("Survival_ t:UpgradeData",
                     new[] { "Assets/ScriptableObjects/Progression/Upgrades" }))
        {
            string path = UnityEditor.AssetDatabase.GUIDToAssetPath(guid);
            run.upgradePool.Add(UnityEditor.AssetDatabase.LoadAssetAtPath<UpgradeData>(path));
        }

        // Prototype SurvivalWaveData assets are intentionally discovered by path/name
        // so the Play Mode launcher remains scene-wiring free.
        const string survivalPrototypeWaveAssetFolder =
            "Assets/ScriptableObjects/GameModes/Survival";

        string[] waveGuids = UnityEditor.AssetDatabase.FindAssets(
            "t:SurvivalWaveData",
            new[] { survivalPrototypeWaveAssetFolder });

        var wavePaths = new List<string>(waveGuids.Length);
        foreach (string guid in waveGuids)
            wavePaths.Add(UnityEditor.AssetDatabase.GUIDToAssetPath(guid));

        wavePaths.Sort(System.StringComparer.Ordinal);
        foreach (string path in wavePaths)
        {
            SurvivalWaveData wave =
                UnityEditor.AssetDatabase.LoadAssetAtPath<SurvivalWaveData>(path);

            if (wave != null)
                run.waves.Add(wave);
        }
    }
#endif

    void Start()
    {
        battle = BattleGameModeController.Instance;
        if (battle == null || !battle.DeploySurvivalArmy())
        {
            Fail("Could not deploy the starting army.");
            return;
        }

        foreach (var panel in FindObjectsByType<BattleResultPanelUI>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
            panel.enabled = false;

        if (upgradePanel == null)
            upgradePanel = FindFirstObjectByType<UpgradeSelectionPanelUI>(FindObjectsInactive.Include);

        battle.OnBattleResolved += HandleResult;
        if (BattleHUDUI.Instance != null)
        {
            BattleHUDUI.Instance.SetVisible(true);
            SurvivalHUD.Create(BattleHUDUI.Instance.transform, this);
        }

        BeginWave();
    }

    void OnDestroy()
    {
        if (battle != null)
            battle.OnBattleResolved -= HandleResult;
        CloseChoice();
    }

    void Update()
    {
        if (State != Phase.Preparation)
            return;

        if (!battle.HasSurvivalArmy)
        {
            SetState(Phase.Defeat);
            return;
        }

#if UNITY_EDITOR
        // DEBUG shortcut for testing preparation without the HUD.
        if (Input.GetKeyDown(KeyCode.N))
            StartNextWave();
#endif
    }

    public void StartNextWave()
    {
        if (!CanStartNextWave || battle == null)
            return;

        if (!battle.HasSurvivalArmy)
        {
            SetState(Phase.Defeat);
            return;
        }

        BeginWave();
    }

    void BeginWave()
    {
        int next = CurrentWaveIndex + 1;
        SurvivalWaveData wave = GetWave(next);
        if (waves.Count > 0 && wave == null)
        {
            Fail($"Missing Survival wave at index {next}.");
            return;
        }

        List<BattleSquadEntry> enemies = wave != null
            ? wave.enemyArmy : battle.BattleDefinition.enemyArmy;

        // The asset-free test uses one squad, then the full authored enemy army.
        if (wave == null && next == 0 && enemies != null)
        {
            BattleSquadEntry entry = enemies.Find(item => item.squadData != null);
            enemies = new List<BattleSquadEntry> { BattleSquadEntry.Create(entry.squadData) };
        }

        if (!battle.StartSurvivalWave(enemies))
        {
            Fail($"Could not start wave {next + 1}. Check the enemy army.");
            return;
        }

        CurrentWaveIndex = next;
        activeReward = wave != null ? Mathf.Max(0, wave.rewardCurrency) : 10;
        SetState(Phase.WaveActive);
    }

    void HandleResult(BattleResult result)
    {
        if (State != Phase.WaveActive)
            return;

        RecordWaveResult(result);
        battle.FinishSurvivalWave();

        if (result == null || !result.PlayerWon)
        {
            SetState(Phase.Defeat);
            return;
        }

        WavesCleared++;
        CurrentCurrency += activeReward;
        SetState(HasNextWave ? Phase.Preparation : Phase.Victory);
    }

    void RecordWaveResult(BattleResult result)
    {
        if (result == null)
            return;

        RunBattleTime += Mathf.Max(0f, result.battleDuration);

        if (result.playerSquads == null)
            return;

        for (int index = 0; index < result.playerSquads.Count; index++)
        {
            BattleSquadResult squadResult = result.playerSquads[index];
            if (squadResult == null)
                continue;

            TotalCasualtiesSuffered += Mathf.Max(0, squadResult.casualtyCount);
            TotalDamageDealt += Mathf.Max(0, squadResult.damageDealt);
        }
    }

    SurvivalWaveData GetWave(int waveIndex)
    {
        if (waveIndex < 0 || waveIndex >= TotalWaveCount)
            return null;

        if (waves.Count > 0)
            return waveIndex < waves.Count ? waves[waveIndex] : null;

        return waveIndex == 0 ? firstWave : secondWave;
    }

    string GetWaveDisplayName(int waveIndex)
    {
        if (waveIndex < 0 || waveIndex >= TotalWaveCount)
            return string.Empty;

        SurvivalWaveData wave = GetWave(waveIndex);
        if (wave != null && !string.IsNullOrWhiteSpace(wave.waveName))
            return wave.waveName.Trim();

        return waveIndex == TotalWaveCount - 1
            ? $"Final Wave ({waveIndex + 1})"
            : $"Wave {waveIndex + 1}";
    }

    string GetWavePreviewText(int waveIndex)
    {
        SurvivalWaveData wave = GetWave(waveIndex);
        return wave != null && !string.IsNullOrWhiteSpace(wave.previewText)
            ? wave.previewText.Trim()
            : string.Empty;
    }

    string BuildWaveArmySummary(int waveIndex)
    {
        SurvivalWaveData wave = GetWave(waveIndex);
        IReadOnlyList<BattleSquadEntry> enemies = wave != null
            ? wave.enemyArmy
            : battle != null && battle.BattleDefinition != null
                ? battle.BattleDefinition.enemyArmy
                : null;

        if (enemies == null || enemies.Count == 0)
            return "Enemy force unknown";

        var parts = new List<string>();
        for (int index = 0; index < enemies.Count; index++)
        {
            BattleSquadEntry entry = enemies[index];
            if (entry.squadData == null)
                continue;

            int count = Mathf.Max(1, entry.squadCount);
            string squadName = !string.IsNullOrWhiteSpace(entry.squadData.squadName)
                ? entry.squadData.squadName
                : entry.squadData.name;

            parts.Add(count > 1 ? $"{count}x {squadName}" : squadName);
        }

        return parts.Count > 0
            ? string.Join("   ÃƒÂ¢Ã¢â€šÂ¬Ã‚Â¢   ", parts)
            : "Enemy force unknown";
    }

    void RecoverSurvivors()
    {
        LastRecoveryHealthRestored = 0;
        LastRecoverySoldiersRestored = 0;
        float healFraction = Mathf.Clamp01(survivalRecoveryHealFraction);
        float replenishFraction = Mathf.Clamp01(survivalRecoveryCasualtyReplenishFraction);

        foreach (SquadController squad in battle.PlayerSquads)
        {
            if (!BattleGameModeController.IsSurvivor(squad))
                continue;

            SquadRoster roster = squad.Roster;
            foreach (SoldierController soldier in roster.Soldiers)
            {
                if (soldier == null || !soldier.IsAlive)
                    continue;

                SoldierHealth health = soldier.Health;
                int before = health.CurrentHealth;
                int amount = Mathf.CeilToInt((health.MaxHealth - before) * healFraction);
                if (amount <= 0)
                    continue;

                health.Heal(amount);
                LastRecoveryHealthRestored += health.CurrentHealth - before;
            }

            int replacements = Mathf.CeilToInt(roster.MissingSoldierCount * replenishFraction);
            LastRecoverySoldiersRestored += roster.Replenish(replacements);
        }
    }

    void OfferUpgrade()
    {
        FactionInstance faction = GameManager.Instance != null ? GameManager.Instance.PlayerFaction : null;
        currentOffer = rewardSelection.Draw(upgradePool, faction, 3);
        HasPendingUpgradeChoice = currentOffer.Count > 0;
        if (HasPendingUpgradeChoice && (upgradePanel == null || !upgradePanel.ShowOffer(currentOffer, faction, SelectUpgrade)))
        {
            // An authored offer does not disappear because presentation is missing.
            Fail("Survival reward panel is missing or not configured. Assign UpgradeSelectionPanelUI.");
        }
    }

    void SelectUpgrade(UpgradeData upgrade)
    {
        if (State != Phase.Preparation || !HasPendingUpgradeChoice || !currentOffer.Contains(upgrade)) return;
        HasPendingUpgradeChoice = false;
        FactionInstance faction = GameManager.Instance != null ? GameManager.Instance.PlayerFaction : null;
        if (faction == null || !faction.TryApplyUpgrade(upgrade, UpgradeGrantSource.ScenarioReward))
        {
            // Keep the same offer if possible rather than silently rerolling it.
            currentOffer.RemoveAll(item => faction == null || !faction.CanApplyUpgrade(item));
            HasPendingUpgradeChoice = currentOffer.Count > 0;
            if (HasPendingUpgradeChoice)
            {
                if (upgradePanel == null || !upgradePanel.ShowOffer(currentOffer, faction, SelectUpgrade))
                    Fail("Unable to redisplay eligible upgrade choices.");
                return;
            }
        }
        CloseChoice();
        OnUpgradeChoiceResolved?.Invoke();
    }

    void CloseChoice()
    {
        if (upgradePanel != null) upgradePanel.HideUpgradeChoices();
        HasPendingUpgradeChoice = false;
        currentOffer.Clear();
    }

    void SetState(Phase state)
    {
        State = state;
        if (state == Phase.Preparation)
        {
            RecoverSurvivors();
            OfferUpgrade();
            if (State != state) return;
        }
        else
            CloseChoice();
        OnSurvivalStateChanged?.Invoke(state);
    }

    void Fail(string message)
    {
        SetState(Phase.Error);
        Debug.LogError(message, this);
    }
}
