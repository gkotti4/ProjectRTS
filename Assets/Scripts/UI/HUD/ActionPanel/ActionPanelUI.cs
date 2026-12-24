using System.Collections.Generic;
using UnityEngine;

public class ActionPanelUI : MonoBehaviour
{
    [Header("Buttons")]
    [SerializeField] private GameObject actionButtonPrefab;
    [SerializeField] private int maxButtons = 15;

    private readonly List<ActionButtonUI> buttons = new List<ActionButtonUI>();

    private WorkerController currentWorker;
    private bool inBuildSubmenu = false;

    void Start()
    {
        BuildButtonPool();
        GameEvents.OnPlacementModeChanged += HandlePlacementModeChanged;
    }

    void OnDestroy()
    {
        GameEvents.OnPlacementModeChanged -= HandlePlacementModeChanged;
    }

    public void ShowCommandPanel(ICommandable commandable)
    {
        currentWorker = commandable as WorkerController;
        inBuildSubmenu = false;

        HidePanel();

        if (commandable == null)
            return;

        List<CommandData> commands = commandable.GetCommands();

        foreach (CommandData command in commands)
        {
            if (command == null)
                continue;

            if (!command.showButton)
                continue;

            if (command.hotkey == HotkeySlot.None)
                continue;

            int slotIndex = GetSlotIndex(command.hotkey);

            FillSlot(slotIndex, button =>
            {
                button.InitializeCommand(command);
            });
        }
    }

    public void ShowBuildingPanel(BuildingController building)
    {
        currentWorker = null;
        inBuildSubmenu = false;

        HidePanel();

        if (building == null)
            return;

        List<ProductionOptionData> options = building.GetProductionOptions();

        for (int i = 0; i < options.Count && i < maxButtons; i++)
        {
            ProductionOptionData option = options[i];

            if (option == null)
                continue;

            FillSlot(i, button =>
            {
                button.InitializeProduction(option);
            });
        }
    }

    public void ShowBuildPanel(WorkerController worker)
    {
        currentWorker = worker;
        inBuildSubmenu = true;

        HidePanel();

        if (worker == null || worker.Data == null)
            return;

        foreach (BuildOptionData option in worker.Data.buildOptions)
        {
            if (option == null)
                continue;

            if (option.hotkey == HotkeySlot.None)
                continue;

            int slotIndex = GetSlotIndex(option.hotkey);

            FillSlot(slotIndex, button =>
            {
                button.InitializeBuild(option);
            });
        }
    }

    public void ExitBuildPanel()
    {
        if (!inBuildSubmenu)
            return;

        inBuildSubmenu = false;

        if (currentWorker != null)
            ShowCommandPanel(currentWorker);
        else
            HidePanel();
    }

    public void HidePanel()
    {
        for (int i = 0; i < buttons.Count; i++)
            HideSlot(i);
    }

    void BuildButtonPool()
    {
        buttons.Clear();

        for (int i = 0; i < maxButtons; i++)
        {
            GameObject buttonObject = Instantiate(actionButtonPrefab, transform);

            CanvasGroup canvasGroup = buttonObject.GetComponent<CanvasGroup>();
            if (canvasGroup == null)
                canvasGroup = buttonObject.AddComponent<CanvasGroup>();

            canvasGroup.alpha = 0f;
            canvasGroup.blocksRaycasts = false;

            ActionButtonUI button = buttonObject.GetComponent<ActionButtonUI>();

            if (button == null)
            {
                Debug.LogError("Action button prefab missing ActionButtonUI.");
                continue;
            }

            buttons.Add(button);
        }
    }

    void FillSlot(int index, System.Action<ActionButtonUI> initialize)
    {
        if (!IsValidButtonIndex(index))
            return;

        ActionButtonUI button = buttons[index];
        initialize(button);
        ShowSlot(index);
    }

    void ShowSlot(int index)
    {
        if (!IsValidButtonIndex(index))
            return;

        CanvasGroup canvasGroup = buttons[index].GetComponent<CanvasGroup>();
        canvasGroup.alpha = 1f;
        canvasGroup.blocksRaycasts = true;
    }

    void HideSlot(int index)
    {
        if (!IsValidButtonIndex(index))
            return;

        ActionButtonUI button = buttons[index];
        button.Clear();

        CanvasGroup canvasGroup = button.GetComponent<CanvasGroup>();
        canvasGroup.alpha = 0f;
        canvasGroup.blocksRaycasts = false;
    }

    bool IsValidButtonIndex(int index)
    {
        return index >= 0 &&
               index < buttons.Count &&
               buttons[index] != null;
    }

    int GetSlotIndex(HotkeySlot hotkey)
    {
        return (int)hotkey - 1;
    }

    void HandlePlacementModeChanged(bool isPlacing)
    {
        if (!isPlacing && inBuildSubmenu)
            ExitBuildPanel();
    }
}
