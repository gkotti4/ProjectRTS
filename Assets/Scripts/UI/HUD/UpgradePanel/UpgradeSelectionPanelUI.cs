using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Shared faction reward cards. The parameterless entry point owns the Battle Test
/// flow. Other modes provide their own selection handler and decide when to close.
/// </summary>
[DisallowMultipleComponent]
public class UpgradeSelectionPanelUI : MonoBehaviour
{
    #region References

    [Header("Battle")]
    [SerializeField] private BattleGameModeController battleGameModeController;

    [Header("Panel")]
    [Tooltip("Not required. Automatically created during runtime.")]
    [SerializeField] private CanvasGroup upgradeCanvasGroup;
    [SerializeField] private Transform cardContainer;
    [SerializeField] private UpgradeCardUI upgradeCardPrefab;

    #endregion

    #region Tuning

    [Header("Choices")]
    [Min(1)]
    [SerializeField] private int upgradeChoiceCount = 3;

    #endregion

    #region Runtime

    private readonly List<UpgradeCardUI> spawnedCards =
        new List<UpgradeCardUI>();

    private readonly UpgradeRewardSelection legacyRewardSelection = new UpgradeRewardSelection();

    private bool selectionCommitted = false;

    #endregion

    #region Unity Lifecycle

    void Awake()
    {
        if (upgradeCanvasGroup == null)
            upgradeCanvasGroup = GetComponent<CanvasGroup>();

        if (upgradeCanvasGroup == null)
            upgradeCanvasGroup = gameObject.AddComponent<CanvasGroup>();

        SetPanelVisible(false);
    }

    #endregion

    #region Public API

    public bool ShowUpgradeChoices()
    {
        ResolveBattleController();
        return ShowUpgradeChoices(battleGameModeController?.BattleDefinition?.rewardUpgradePool,
            HandleUpgradeSelected, upgradeChoiceCount);
    }

    public bool ShowUpgradeChoices(IReadOnlyList<UpgradeData> pool,
        System.Action<UpgradeData> onSelected, int maxChoices)
    {
        FactionInstance faction = GameManager.Instance != null ? GameManager.Instance.PlayerFaction : null;
        return ShowOffer(legacyRewardSelection.Draw(pool, faction, maxChoices), faction, onSelected);
    }

    /// <summary>Display an existing gameplay offer; never roll or apply rewards here.</summary>
    public bool ShowOffer(IReadOnlyList<UpgradeData> offer, FactionInstance faction,
        System.Action<UpgradeData> onSelected)
    {
        ClearCards();
        selectionCommitted = false;
        if (cardContainer == null || upgradeCardPrefab == null || onSelected == null ||
            faction == null || offer == null || offer.Count == 0)
        {
            SetPanelVisible(false);
            return false;
        }
        gameObject.SetActive(true);
        enabled = true;
        if (!isActiveAndEnabled) return false;
        foreach (UpgradeData upgrade in offer)
        {
            UpgradeCardUI card = Instantiate(upgradeCardPrefab, cardContainer);
            card.Initialize(upgrade, faction.GetUpgradeStackCount(upgrade), onSelected);
            spawnedCards.Add(card);
        }
        SetPanelVisible(spawnedCards.Count > 0);
        return spawnedCards.Count > 0;
    }

    public void HideUpgradeChoices()
    {
        SetPanelVisible(false);
        ClearCards();
        selectionCommitted = false;
    }

    #endregion

    #region Selection

    void HandleUpgradeSelected(UpgradeData upgrade)
    {
        if (selectionCommitted || upgrade == null)
            return;

        if (GameManager.Instance == null ||
            GameManager.Instance.PlayerFaction == null)
        {
            return;
        }

        selectionCommitted = true;
        SetCardsInteractable(false);

        bool applied = GameManager.Instance.TryApplyFactionUpgrade(
            upgrade,
            GameManager.Instance.PlayerFaction,
            UpgradeGrantSource.ScenarioReward);

        if (!applied)
        {
            selectionCommitted = false;
            SetCardsInteractable(true);

            Debug.LogWarning(
                $"{name}: Could not apply post-battle upgrade '{upgrade.upgradeName}'.",
                this);

            return;
        }

        HideUpgradeChoices();

        if (battleGameModeController != null)
            battleGameModeController.AdvanceBattleRun();
    }

    void SetCardsInteractable(bool interactable)
    {
        for (int index = 0; index < spawnedCards.Count; index++)
        {
            UpgradeCardUI card = spawnedCards[index];

            if (card == null)
                continue;

            UnityEngine.UI.Button button = card.GetComponent<UnityEngine.UI.Button>();

            if (button != null)
                button.interactable = interactable;
        }
    }

    #endregion

    #region Panel

    void ResolveBattleController()
    {
        if (battleGameModeController == null)
            battleGameModeController = BattleGameModeController.Instance;
    }

    void SetPanelVisible(bool visible)
    {
        if (upgradeCanvasGroup == null)
            return;

        upgradeCanvasGroup.alpha = visible ? 1f : 0f;
        upgradeCanvasGroup.interactable = visible;
        upgradeCanvasGroup.blocksRaycasts = visible;
    }

    void ClearCards()
    {
        for (int index = spawnedCards.Count - 1; index >= 0; index--)
        {
            UpgradeCardUI card = spawnedCards[index];

            if (card != null)
            {
                card.Clear();
                card.gameObject.SetActive(false);
                Destroy(card.gameObject);
            }
        }

        spawnedCards.Clear();
    }

    #endregion
}
