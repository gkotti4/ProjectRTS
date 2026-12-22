using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class SurvivalHUD : MonoBehaviour
{
    private SurvivalGameModeController run;
    private TextMeshProUGUI status;
    private Button next;

    public static void Create(Transform parent, SurvivalGameModeController controller)
    {
        // BattleHUD has a zero-size pivot. Anchor to its canvas for screen-relative placement.
        Canvas canvas = parent.GetComponentInParent<Canvas>();
        RectTransform panel = MakeRect("Survival HUD", canvas.transform, 390, 36, -92);
        panel.gameObject.AddComponent<Image>().color = new Color32(18, 28, 37, 235);
        var hud = panel.gameObject.AddComponent<SurvivalHUD>();
        hud.run = controller;
        hud.status = Label(panel, 390);

        RectTransform button = MakeRect("Start Next Wave", panel, 180, 36, -40);
        var background = button.gameObject.AddComponent<Image>();
        background.color = new Color32(31, 103, 85, 255);
        hud.next = button.gameObject.AddComponent<Button>();
        hud.next.targetGraphic = background;
        Label(button, 180).text = "Start Next Wave";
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

    static TextMeshProUGUI Label(Transform parent, float width)
    {
        var label = MakeRect("Label", parent, width, 36, 0).gameObject.AddComponent<TextMeshProUGUI>();
        label.alignment = TextAlignmentOptions.Center;
        label.fontSize = 17;
        label.raycastTarget = false;
        return label;
    }

    void Refresh(SurvivalGameModeController.Phase phase)
    {
        string state = phase == SurvivalGameModeController.Phase.WaveActive ? "Wave Active" : phase.ToString();
        status.text = $"Wave {run.WaveNumber} / {run.TotalWaveCount}     {state}     Currency {run.CurrentCurrency}";
        RefreshButton();
    }

    void RefreshButton()
    {
        next.gameObject.SetActive(run.State == SurvivalGameModeController.Phase.Preparation && run.HasNextWave);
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
