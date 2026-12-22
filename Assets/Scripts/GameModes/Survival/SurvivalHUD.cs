using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class SurvivalHUD : MonoBehaviour
{
    private SurvivalGameModeController run;
    private TextMeshProUGUI status;
    private TextMeshProUGUI preview;
    private Button next;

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

        RectTransform button = MakeRect("Start Next Wave", panel, 180, 36, -116);
        var background = button.gameObject.AddComponent<Image>();
        background.color = new Color32(31, 103, 85, 255);
        hud.next = button.gameObject.AddComponent<Button>();
        hud.next.targetGraphic = background;
        Label(button, 180, 36, 0, 17).text = "Start Next Wave";
        hud.next.onClick.AddListener(controller.StartNextWave);

        controller.OnSurvivalStateChanged += hud.Refresh;
        controller.OnUpgradeChoiceResolved += hud.RefreshButton;
        hud.Refresh(controller.State);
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

        status.text = $"{waveLabel}   •   {state}   •   Currency {run.CurrentCurrency}";
        RefreshPreview();
        RefreshButton();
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

    void RefreshButton()
    {
        next.gameObject.SetActive(
            run.State == SurvivalGameModeController.Phase.Preparation &&
            run.HasNextWave);
        next.interactable = run.CanStartNextWave;
    }

    void OnDestroy()
    {
        if (run != null)
        {
            run.OnSurvivalStateChanged -= Refresh;
            run.OnUpgradeChoiceResolved -= RefreshButton;
        }
    }
}
