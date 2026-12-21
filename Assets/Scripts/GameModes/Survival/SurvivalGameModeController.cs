using System.Collections.Generic;
using UnityEngine;

[DefaultExecutionOrder(100)]
public sealed class SurvivalGameModeController : MonoBehaviour
{
    public enum Phase { Preparation, WaveActive, Victory, Defeat, Error, Setup }
    public Phase State { get; private set; } = Phase.Setup;

    public event System.Action<Phase> OnSurvivalStateChanged;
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

        BattleGameModeController.Instance.gameObject.AddComponent<SurvivalGameModeController>();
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

        battle.OnBattleResolved += HandleResult;
        if (BattleHUDUI.Instance != null)
            SurvivalHUD.Create(BattleHUDUI.Instance.transform, this);

        BeginWave();
    }

    void OnDestroy()
    {
        if (battle != null)
            battle.OnBattleResolved -= HandleResult;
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
        if (State != Phase.Preparation || !HasNextWave || battle == null)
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

    void SetState(Phase state)
    {
        State = state;
        OnSurvivalStateChanged?.Invoke(state);
    }

    void Fail(string message)
    {
        SetState(Phase.Error);
        Debug.LogError(message, this);
    }
}
