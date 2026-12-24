using TMPro;
using UnityEngine;
using UnityEngine.UI;

[RequireComponent(typeof(Button))]
public class ActionButtonUI : MonoBehaviour
{
    private enum ButtonMode
    {
        None,
        Command,
        Production,
        Build
    }

    [Header("UI Refs")]
    [SerializeField] private Image iconImage;
    [SerializeField] private TextMeshProUGUI label;
    [SerializeField] private TextMeshProUGUI hotkeyLabel;

    [Header("Colors")]
    [SerializeField] private Color affordableColor = Color.lightBlue;
    [SerializeField] private Color unaffordableColor = Color.red;

    private Button button;
    private ButtonMode mode = ButtonMode.None;

    private CommandData commandData;
    private ProductionOptionData productionOption;
    private BuildOptionData buildOption;

    private bool canAfford = false;

    void Awake()
    {
        button = GetComponent<Button>();
        button.onClick.AddListener(OnClick);
    }

    void Start()
    {
        GameEvents.OnResourcesChanged += UpdateAffordability;
    }

    void OnDestroy()
    {
        GameEvents.OnResourcesChanged -= UpdateAffordability;
    }

    public void InitializeCommand(CommandData command)
    {
        Clear();

        if (command == null)
            return;

        mode = ButtonMode.Command;
        commandData = command;

        SetVisuals(command.icon, command.commandName, command.hotkey);
        SetButtonColor(affordableColor);
    }

    public void InitializeProduction(ProductionOptionData option)
    {
        Clear();

        if (option == null)
            return;

        mode = ButtonMode.Production;
        productionOption = option;

        SetVisuals(option.icon, option.productionName, option.hotkey);

        canAfford = GameManager.Instance.CanAfford(
            option.cost,
            GameManager.Instance.PlayerFaction);

        SetButtonColor(canAfford ? affordableColor : unaffordableColor);
    }

    public void InitializeBuild(BuildOptionData option)
    {
        Clear();

        if (option == null)
            return;

        mode = ButtonMode.Build;
        buildOption = option;

        SetVisuals(option.icon, option.buildingName, option.hotkey);
        SetButtonColor(affordableColor);
    }

    public void Clear()
    {
        mode = ButtonMode.None;

        commandData = null;
        productionOption = null;
        buildOption = null;

        canAfford = false;

        if (iconImage != null)
            iconImage.sprite = null;

        if (label != null)
            label.text = string.Empty;

        if (hotkeyLabel != null)
            hotkeyLabel.text = string.Empty;
    }

    void OnClick()
    {
        switch (mode)
        {
            case ButtonMode.Command:
                PlayerInputHandler.Instance.ExecuteSelectedCommand(commandData.commandType);
                return;

            case ButtonMode.Production:
                HandleProductionClick();
                return;

            case ButtonMode.Build:
                BuildingPlacer.Instance.StartPlacing(buildOption);
                return;
        }
    }

    void HandleProductionClick()
    {
        if (productionOption == null)
            return;

        if (!canAfford)
            return;

        foreach (ISelectable selectable in SelectionManager.Instance.GetSelectedObjects())
        {
            if (selectable is not BuildingController building)
                continue;

            building.EnqueueProduction(productionOption);
        }
    }

    void UpdateAffordability(FactionInstance factionInstance)
    {
        if (mode != ButtonMode.Production)
            return;

        if (productionOption == null)
            return;

        if (factionInstance != GameManager.Instance.PlayerFaction)
            return;

        canAfford = GameManager.Instance.CanAfford(
            productionOption.cost,
            GameManager.Instance.PlayerFaction);

        SetButtonColor(canAfford ? affordableColor : unaffordableColor);
    }

    void SetVisuals(Sprite icon, string text, HotkeySlot hotkey)
    {
        if (iconImage != null)
            iconImage.sprite = icon;

        if (label != null)
            label.text = text;

        if (hotkeyLabel != null)
            hotkeyLabel.text = hotkey == HotkeySlot.None ? string.Empty : hotkey.ToString();
    }

    void SetButtonColor(Color color)
    {
        if (iconImage != null)
            iconImage.color = color;
    }
}
