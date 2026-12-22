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
    public int SurvivingPlayerSquadCount => battle != null ? battle.SurvivingPlayerSquadCount : 0;

    [Tooltip("Ordered waves. Leave empty to use the original two slots and test defaults.")]
    [SerializeField] private List<SurvivalWaveData> waves = new List<SurvivalWaveData>();
    [SerializeField] private SurvivalWaveData firstWave;
    [SerializeField] private SurvivalWaveData secondWave;

    [Header("Preparation rewards")]
    [SerializeField] private List<UpgradeData> upgradePool = new List<UpgradeData>();
    [SerializeField] private UpgradeSelectionPanelUI upgradePanel;
    private BattleGameModeController battle;
    private int activeReward;

#if UNITY_EDITOR
    [UnityEditor.MenuItem("Tools/Project RTS/Start Survival (Play Mode)")]
    static void LaunchFromHub()
    {
        if (!Application.isPlaying || BattleGameModeController.Instance == null ||
            BattleGameModeController.Instance.State != BattleGameState.Setup ||
            FindFirstObjectByType<SurvivalGameModeController>() != null ||
            ContractMercenaryUI.Instance == null ||
            ContractMercenaryUI.Instance.State != ContractMercenaryUIState.CompanyHub)
        {
            Debug.LogWarning("Start Survival from the initial company hub in Play Mode.");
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

        // Only the running Survival session takes over the shared battle scene.
        if (ContractMercenaryController.Instance != null)
            ContractMercenaryController.Instance.enabled = false;
        if (ContractMercenaryUI.Instance != null)
        {
            ContractMercenaryUI.Instance.enabled = false;
            ContractMercenaryUI.Instance.SetUIState(ContractMercenaryUIState.Battle);
        }
        foreach (var panel in FindObjectsByType<BattleResultPanelUI>(
                     FindObjectsInactive.Include, FindObjectsSortMode.None))
            panel.enabled = false;

        if (upgradePanel == null)
            upgradePanel = FindFirstObjectByType<UpgradeSelectionPanelUI>(FindObjectsInactive.Include);

        battle.OnBattleResolved += HandleResult;
        if (BattleHUDUI.Instance != null)
            SurvivalHUD.Create(BattleHUDUI.Instance.transform, this);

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
        SurvivalWaveData wave = waves.Count > 0 ? waves[next] : (next == 0 ? firstWave : secondWave);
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

        battle.FinishSurvivalWave();
        if (!result.PlayerWon)
        {
            SetState(Phase.Defeat);
            return;
        }

        CurrentCurrency += activeReward;
        SetState(HasNextWave ? Phase.Preparation : Phase.Victory);
    }

    void OfferUpgrade()
    {
        HasPendingUpgradeChoice = upgradePanel != null &&
            upgradePanel.ShowUpgradeChoices(upgradePool, SelectUpgrade, 3);
    }

    void SelectUpgrade(UpgradeData upgrade)
    {
        if (State != Phase.Preparation || !HasPendingUpgradeChoice)
            return;

        // Consume the offer before synchronous faction notifications can re-enter it.
        upgradePanel.HideUpgradeChoices();
        var manager = GameManager.Instance;
        if (manager == null || !manager.TryApplyFactionUpgrade(
                upgrade, manager.PlayerFaction, UpgradeGrantSource.ScenarioReward))
        {
            // Eligibility may have changed since the cards were generated.
            OfferUpgrade();
            if (HasPendingUpgradeChoice)
                return;
        }

        HasPendingUpgradeChoice = false;
        OnUpgradeChoiceResolved?.Invoke();
    }

    void CloseChoice()
    {
        if (HasPendingUpgradeChoice && upgradePanel != null)
            upgradePanel.HideUpgradeChoices();
        HasPendingUpgradeChoice = false;
    }

    void SetState(Phase state)
    {
        State = state;
        if (state == Phase.Preparation)
            OfferUpgrade();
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
