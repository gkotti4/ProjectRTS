using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public sealed class SurvivalHUD : MonoBehaviour
{
    private SurvivalGameModeController run;
    private TextMeshProUGUI status;
    private TextMeshProUGUI preview;
    private TextMeshProUGUI preparationFeedback;
    private TextMeshProUGUI nextLabel;
    private Button next;

    private GameObject resultPanel;
    private TextMeshProUGUI resultTitle;
    private TextMeshProUGUI resultSummary;
    private Button returnToHub;

    public static void Create(Transform parent, SurvivalGameModeController controller)
    {
        // BattleHUD has a zero-size pivot. Anchor to its canvas for screen-relative placement.
        Canvas canvas = parent.GetComponentInParent<Canvas>();
        RectTransform panel = MakeRect("Survival HUD", canvas.transform, 520, 36, -92);
        panel.gameObject.AddComponent<Image>().color = new Color32(18, 28, 37, 235);

        var hud = panel.gameObject.AddComponent<SurvivalHUD>();
        hud.run = controller;
        hud.status = Label(panel, 520, 36, 0, 17);

        RectTransform previewPanel = MakeRect("Wave Preview", panel, 520, 58, -48);
        previewPanel.gameObject.AddComponent<Image>().color = new Color32(18, 28, 37, 220);
        hud.preview = Label(previewPanel, 500, 54, 0, 15);
        hud.preview.enableWordWrapping = true;

        RectTransform feedbackPanel = MakeRect("Preparation Feedback", panel, 520, 34, -112);
        feedbackPanel.gameObject.AddComponent<Image>().color = new Color32(18, 28, 37, 205);
        hud.preparationFeedback = Label(feedbackPanel, 500, 32, 0, 14);

        RectTransform button = MakeRect("Start Next Wave", panel, 210, 36, -154);
        var background = button.gameObject.AddComponent<Image>();
        background.color = new Color32(31, 103, 85, 255);
        hud.next = button.gameObject.AddComponent<Button>();
        hud.next.targetGraphic = background;
        hud.nextLabel = Label(button, 210, 36, 0, 17);
        hud.nextLabel.text = "Start Next Wave";
        hud.next.onClick.AddListener(controller.StartNextWave);

        hud.CreateResultPanel(canvas.transform);

        controller.OnSurvivalStateChanged += hud.Refresh;
        controller.OnUpgradeChoiceResolved += hud.RefreshPreparationState;
        hud.Refresh(controller.State);
    }

    void CreateResultPanel(Transform canvas)
    {
        RectTransform panel = MakeRect("Survival Result", canvas, 430, 250, -180);
        panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
        panel.anchoredPosition = Vector2.zero;
        panel.gameObject.AddComponent<Image>().color = new Color32(18, 28, 37, 245);
        resultPanel = panel.gameObject;

        resultTitle = Label(panel, 390, 48, 82, 30);
        resultTitle.fontStyle = FontStyles.Bold;

        resultSummary = Label(panel, 390, 105, 10, 17);
        resultSummary.enableWordWrapping = true;

        RectTransform buttonRect = MakeRect("Return To Hub", panel, 190, 40, -82);
        var background = buttonRect.gameObject.AddComponent<Image>();
        background.color = new Color32(31, 103, 85, 255);
        returnToHub = buttonRect.gameObject.AddComponent<Button>();
        returnToHub.targetGraphic = background;
        Label(buttonRect, 190, 40, 0, 17).text = "Return to Hub";
        returnToHub.onClick.AddListener(ReturnToHub);

        resultPanel.SetActive(false);
    }

    static RectTransform MakeRect(string title, Transform parent, float width, float height, float y)
    {
        var rect = new GameObject(title, typeof(RectTransform)).GetComponent<RectTransform>();
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 1f);
        rect.sizeDelta = new Vector2(width, height);
        rect.anchoredPosition = new Vector2(0, y);
        return rect;
    }

    static TextMeshProUGUI Label(
        Transform parent,
        float width,
        float height,
        float y,
        float fontSize)
    {
        var label = MakeRect("Label", parent, width, height, y)
            .gameObject.AddComponent<TextMeshProUGUI>();
        label.alignment = TextAlignmentOptions.Center;
        label.fontSize = fontSize;
        label.raycastTarget = false;
        return label;
    }

    void Refresh(SurvivalGameModeController.Phase phase)
    {
        string state = phase == SurvivalGameModeController.Phase.WaveActive
            ? "Wave Active"
            : phase.ToString();

        string waveLabel = run.CurrentWaveIndex >= 0
            ? run.CurrentWaveDisplayName
            : "Survival";

        status.text = $"{waveLabel}   |   {state}   |   Currency {run.CurrentCurrency}";
        RefreshPreview();
        RefreshPreparationState();
        RefreshResult();
    }

    void RefreshPreview()
    {
        bool showPreview =
            run.State == SurvivalGameModeController.Phase.Preparation &&
            run.HasNextWave;

        preview.transform.parent.gameObject.SetActive(showPreview);
        if (!showPreview)
            return;

        string finalTag = run.WaveNumber + 1 == run.TotalWaveCount
            ? "FINAL: "
            : string.Empty;

        string hint = string.IsNullOrWhiteSpace(run.NextWavePreviewText)
            ? string.Empty
            : $"\n{run.NextWavePreviewText}";

        preview.text =
            $"{finalTag}{run.NextWaveDisplayName}\n" +
            $"{run.NextWaveArmySummary}{hint}";
    }

    void RefreshPreparationState()
    {
        bool isPreparation =
            run.State == SurvivalGameModeController.Phase.Preparation &&
            run.HasNextWave;

        preparationFeedback.transform.parent.gameObject.SetActive(isPreparation);
        next.gameObject.SetActive(isPreparation);

        if (!isPreparation)
            return;

        string recoveryText =
            $"Recovered +{run.LastRecoveryHealthRestored} HP";

        if (run.LastRecoverySoldiersRestored > 0)
            recoveryText += $"   |   +{run.LastRecoverySoldiersRestored} soldiers";

        string actionText = run.HasPendingUpgradeChoice
            ? "Choose an upgrade to continue"
            : "Army ready";

        preparationFeedback.text =
            $"{recoveryText}   |   {actionText}";

        next.interactable = run.CanStartNextWave;
        nextLabel.text = run.HasPendingUpgradeChoice
            ? "Choose Upgrade First"
            : "Start Next Wave";
    }

    void RefreshResult()
    {
        bool showResult =
            run.State == SurvivalGameModeController.Phase.Victory ||
            run.State == SurvivalGameModeController.Phase.Defeat;

        resultPanel.SetActive(showResult);
        if (!showResult)
            return;

        bool victory = run.State == SurvivalGameModeController.Phase.Victory;
        resultTitle.text = victory ? "SURVIVAL VICTORY" : "SURVIVAL DEFEAT";

        int totalSeconds = Mathf.Max(0, Mathf.FloorToInt(run.RunBattleTime));
        int minutes = totalSeconds / 60;
        int seconds = totalSeconds % 60;

        resultSummary.text =
            $"Waves Cleared: {run.WavesCleared} / {run.TotalWaveCount}\n" +
            $"Surviving Squads: {run.SurvivingPlayerSquadCount}\n" +
            $"Casualties Suffered: {run.TotalCasualtiesSuffered}\n" +
            $"Damage Dealt: {run.TotalDamageDealt}\n" +
            $"Currency Earned: {run.CurrentCurrency}   |   Battle Time: {minutes:00}:{seconds:00}";
    }

    void ReturnToHub()
    {
        Scene activeScene = SceneManager.GetActiveScene();
        SceneManager.LoadScene(activeScene.name);
    }

    void OnDestroy()
    {
        if (run != null)
        {
            run.OnSurvivalStateChanged -= Refresh;
            run.OnUpgradeChoiceResolved -= RefreshPreparationState;
        }

        if (returnToHub != null)
            returnToHub.onClick.RemoveListener(ReturnToHub);
    }
}
