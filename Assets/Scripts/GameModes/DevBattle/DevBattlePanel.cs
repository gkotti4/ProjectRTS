using UnityEngine;
using UnityEngine.UI;

/// <summary>Temporary, self-contained uGUI interface for the standalone sandbox.</summary>
public sealed class DevBattlePanel : MonoBehaviour
{
    private DevBattleController controller;
    private GameObject canvasObject;
    private GameObject body;
    private Text statusText, countText, sideText, aiText, pauseText;
    private Font font;
    private bool playerSide = true;
    private RectTransform catalogContent;
    private Text presetText;
    private int presetSlot;
    private int catalogTab;
    private int shownDeploymentRevision = -1;
    private readonly Color panelColor = new Color(0.09f, 0.12f, 0.16f, 0.96f);
    private readonly Color buttonColor = new Color(0.19f, 0.24f, 0.30f, 1f);

    public void Initialize(DevBattleController owner)
    {
        controller = owner;
        font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        canvasObject = new GameObject("Dev Battle Canvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        canvasObject.transform.SetParent(transform, false);
        Canvas canvas = canvasObject.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 300;
        CanvasScaler scaler = canvasObject.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;

        RectTransform root = Rect("Dev Battle", canvasObject.transform);
        root.anchorMin = root.anchorMax = new Vector2(0, 1);
        root.pivot = new Vector2(0, 1);
        root.anchoredPosition = new Vector2(12, -12);
        root.sizeDelta = new Vector2(330, 0);
        VerticalLayoutGroup rootLayout = Vertical(root, 4, 0);
        rootLayout.childForceExpandHeight = false;
        ContentSizeFitter fitter = root.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        Button toggle = ButtonRow(root, "DEV BATTLE  /  Toggle panel", () =>
        {
            controller.CancelPlacement();
            body.SetActive(!body.activeSelf);
        }, 38);
        toggle.GetComponent<Image>().color = new Color(0.15f, 0.36f, 0.45f);

        RectTransform panel = Rect("Panel", root);
        body = panel.gameObject;
        panel.gameObject.AddComponent<Image>().color = panelColor;
        Vertical(panel, 5, 9);
        countText = Label(panel, "", 15, 23);
        RectTransform controls = Horizontal(panel, 34);
        aiText = ButtonRow(controls, "Enemy AI: OFF", () => controller.SetEnemyAI(!controller.EnemyAIEnabled)).GetComponentInChildren<Text>();
        pauseText = ButtonRow(controls, "Pause", TogglePause).GetComponentInChildren<Text>();
        RectTransform reset = Horizontal(panel, 34);
        ButtonRow(reset, "Restore armies", controller.RestoreArmies);
        ButtonRow(reset, "Clear armies", controller.ClearArmies);
        RectTransform presets = Horizontal(panel, 34);
        presetText = ButtonRow(presets, "Preset 1", () =>
        {
            presetSlot = (presetSlot + 1) % DevBattleController.PresetSlotCount;
            RefreshPresetLabel();
        }).GetComponentInChildren<Text>();
        ButtonRow(presets, "Save", () => controller.SavePreset(presetSlot));
        ButtonRow(presets, "Load", () => controller.LoadPreset(presetSlot));
        RefreshPresetLabel();
        RectTransform team = Horizontal(panel, 34);
        sideText = ButtonRow(team, "Side: Player", () =>
        {
            controller.CancelPlacement();
            playerSide = !playerSide;
        }).GetComponentInChildren<Text>();
        ButtonRow(team, "Heal / replenish", () => controller.HealAndReplenish(playerSide));
        RectTransform tabs = Horizontal(panel, 34);
        ButtonRow(tabs, "Squads", () => SetCatalog(0));
        ButtonRow(tabs, "Upgrades", () => SetCatalog(1));
        ButtonRow(tabs, "Deployment", () => SetCatalog(2));
        BuildScroll(panel);
        ButtonRow(panel, "Finish placement / Esc", controller.CancelPlacement, 30);
        statusText = Label(panel, "", 14, 62);
        statusText.alignment = TextAnchor.UpperLeft;
        statusText.horizontalOverflow = HorizontalWrapMode.Wrap;
        statusText.verticalOverflow = VerticalWrapMode.Truncate;
        SetCatalog(0);
    }

    void Update()
    {
        if (controller == null || countText == null) return;
        countText.text = $"Player {controller.CountLiving(true)}   |   Enemy {controller.CountLiving(false)}   |   Placed {controller.DeploymentCount}";
        sideText.text = playerSide ? "Side: Player" : "Side: Enemy";
        aiText.text = controller.EnemyAIEnabled ? "Enemy AI: ON" : "Enemy AI: OFF";
        pauseText.text = Time.timeScale <= 0f ? "Resume" : "Pause";
        statusText.text = controller.IsBusy ? "Restoring / clearing armies..." : controller.Status;
        if (catalogTab == 2 && shownDeploymentRevision != controller.DeploymentRevision)
            SetCatalog(2);
        RefreshPresetLabel();
    }

    void TogglePause()
    {
        if (GameTimeController.Instance != null) GameTimeController.Instance.TogglePause();
        else Time.timeScale = Time.timeScale <= 0f ? 1f : 0f;
    }

    void RefreshPresetLabel()
    {
        if (presetText != null)
            presetText.text = $"Preset {presetSlot + 1} ({(controller.HasPreset(presetSlot) ? "saved" : "empty")})";
    }

    void SetCatalog(int tab)
    {
        catalogTab = tab;
        controller.CancelPlacement();
        foreach (Transform child in catalogContent)
        {
            child.gameObject.SetActive(false);
            Destroy(child.gameObject);
        }
        if (tab == 2)
        {
            shownDeploymentRevision = controller.DeploymentRevision;
            for (int i = 0; i < controller.DeploymentCount; i++)
            {
                int index = i;
                int revision = shownDeploymentRevision;
                RectTransform row = Horizontal(catalogContent, 35);
                Text name = Label(row, controller.GetDeploymentLabel(index), 14, 35);
                name.GetComponent<LayoutElement>().flexibleWidth = 3;
                ButtonRow(row, "Remove", () => controller.RemoveDeployment(index, revision), 35);
            }
            if (controller.DeploymentCount == 0)
                Label(catalogContent, "No squads placed yet.", 14, 45);
            return;
        }
        if (tab == 1)
        {
            foreach (UpgradeData upgrade in controller.UpgradeCatalog)
            {
                if (upgrade == null) continue;
                UpgradeData item = upgrade;
                ButtonRow(catalogContent, item.upgradeName, () => controller.ApplyUpgrade(item, playerSide), 33);
            }
        }
        else
        {
            foreach (SquadData squad in controller.SquadCatalog)
            {
                if (squad == null) continue;
                SquadData item = squad;
                ButtonRow(catalogContent, $"{item.squadName}  ·  {item.category}", () => controller.BeginPlacement(item, playerSide), 35);
            }
        }
        if (catalogContent.GetComponentsInChildren<Button>(false).Length == 0)
            Label(catalogContent, "Populate the catalog in the Inspector.", 14, 45);
    }

    void BuildScroll(RectTransform parent)
    {
        RectTransform scrollRoot = Rect("Catalog Scroll", parent);
        scrollRoot.gameObject.AddComponent<LayoutElement>().preferredHeight = 260;
        scrollRoot.gameObject.AddComponent<Image>().color = new Color(0.05f, 0.07f, 0.09f, 0.8f);
        ScrollRect scroll = scrollRoot.gameObject.AddComponent<ScrollRect>();
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 30f;
        RectTransform viewport = Rect("Viewport", scrollRoot);
        Stretch(viewport, 3);
        viewport.gameObject.AddComponent<RectMask2D>();
        catalogContent = Rect("Content", viewport);
        catalogContent.anchorMin = new Vector2(0, 1);
        catalogContent.anchorMax = new Vector2(1, 1);
        catalogContent.pivot = new Vector2(0.5f, 1);
        catalogContent.sizeDelta = Vector2.zero;
        catalogContent.anchoredPosition = Vector2.zero;
        Vertical(catalogContent, 4, 2);
        ContentSizeFitter fit = catalogContent.gameObject.AddComponent<ContentSizeFitter>();
        fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        scroll.viewport = viewport;
        scroll.content = catalogContent;
    }

    static RectTransform Rect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        return go.GetComponent<RectTransform>();
    }

    static void Stretch(RectTransform rect, float padding)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(padding, padding);
        rect.offsetMax = new Vector2(-padding, -padding);
    }

    static VerticalLayoutGroup Vertical(RectTransform parent, int spacing, int padding)
    {
        var group = parent.gameObject.AddComponent<VerticalLayoutGroup>();
        group.padding = new RectOffset(padding, padding, padding, padding);
        group.spacing = spacing;
        group.childControlWidth = true;
        group.childControlHeight = true;
        group.childForceExpandWidth = true;
        group.childForceExpandHeight = false;
        return group;
    }

    static RectTransform Horizontal(RectTransform parent, float height)
    {
        RectTransform row = Rect("Row", parent);
        row.gameObject.AddComponent<LayoutElement>().preferredHeight = height;
        var group = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        group.spacing = 5;
        group.childControlWidth = true;
        group.childControlHeight = true;
        group.childForceExpandWidth = true;
        group.childForceExpandHeight = true;
        return row;
    }

    Text Label(RectTransform parent, string value, int size, float height)
    {
        RectTransform rect = Rect("Label", parent);
        rect.gameObject.AddComponent<LayoutElement>().preferredHeight = height;
        Text text = rect.gameObject.AddComponent<Text>();
        text.font = font;
        text.fontSize = size;
        text.color = new Color(0.92f, 0.94f, 0.96f);
        text.alignment = TextAnchor.MiddleLeft;
        text.text = value;
        text.raycastTarget = false;
        return text;
    }

    Button ButtonRow(RectTransform parent, string label, UnityEngine.Events.UnityAction action, float height = 34)
    {
        RectTransform rect = Rect(label, parent);
        LayoutElement element = rect.gameObject.AddComponent<LayoutElement>();
        element.preferredHeight = height;
        element.flexibleWidth = 1;
        Image image = rect.gameObject.AddComponent<Image>();
        image.color = buttonColor;
        Button button = rect.gameObject.AddComponent<Button>();
        button.targetGraphic = image;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(action);
        RectTransform labelRect = Rect("Text", rect);
        Stretch(labelRect, 4);
        Text text = labelRect.gameObject.AddComponent<Text>();
        text.font = font;
        text.fontSize = 15;
        text.color = Color.white;
        text.alignment = TextAnchor.MiddleCenter;
        text.text = label;
        text.raycastTarget = false;
        return button;
    }

    void OnDestroy()
    {
        if (canvasObject != null) Destroy(canvasObject);
    }
}
