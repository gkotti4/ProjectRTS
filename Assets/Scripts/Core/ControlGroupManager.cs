// SESSION: Squad Control Refactor

using UnityEngine;

public class ControlGroupManager : MonoBehaviour
{
    public static ControlGroupManager Instance { get; private set; }

    [SerializeField] private int groupCount = 9;

    private ControlGroup[] controlGroups;

    public ControlGroup[] GetControlGroups() => controlGroups;

    #region Unity Lifecycle

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;

        controlGroups = new ControlGroup[groupCount];

        for (int i = 0; i < controlGroups.Length; i++)
            controlGroups[i] = new ControlGroup();
    }

    #endregion

    #region Public API

    public ControlGroup GetControlGroup(int groupIndex)
    {
        if (!IsValidGroupIndex(groupIndex))
            return null;

        return controlGroups[groupIndex];
    }

    public void AssignControlGroup(int groupIndex)
    {
        if (!IsValidGroupIndex(groupIndex))
            return;

        ControlGroup group = controlGroups[groupIndex];
        group.members.Clear();

        foreach (ISelectable selectable in SelectionManager.Instance.GetSelectedObjects())
        {
            if (selectable == null) continue;
            if (selectable.GetGameObject() == null) continue;
            if (group.members.Contains(selectable)) continue;

            group.members.Add(selectable);
        }

        Debug.Log($"Assigned control group {groupIndex + 1}: {group.members.Count} objects");
    }

    public void SelectControlGroup(int groupIndex)
    {
        if (!IsValidGroupIndex(groupIndex))
            return;

        ControlGroup group = controlGroups[groupIndex];

        if (group == null || group.members.Count == 0)
            return;

        SelectionManager.Instance.DeselectAll();

        for (int i = group.members.Count - 1; i >= 0; i--)
        {
            ISelectable selectable = group.members[i];

            if (selectable == null || selectable.GetGameObject() == null)
            {
                group.members.RemoveAt(i);
                continue;
            }

            SelectionManager.Instance.SelectExternal(selectable);
        }
    }

    public void RemoveFromGroup(ISelectable selectable)
    {
        if (selectable == null)
            return;

        foreach (ControlGroup group in controlGroups)
        {
            if (group == null) continue;
            group.members.Remove(selectable);
        }
    }

    public void ClearControlGroup(int groupIndex)
    {
        if (!IsValidGroupIndex(groupIndex))
            return;

        controlGroups[groupIndex].members.Clear();
    }

    public void ClearAllControlGroups()
    {
        foreach (ControlGroup group in controlGroups)
        {
            if (group == null) continue;
            group.members.Clear();
        }
    }

    #endregion

    #region Helpers

    bool IsValidGroupIndex(int groupIndex)
    {
        return groupIndex >= 0 &&
               controlGroups != null &&
               groupIndex < controlGroups.Length;
    }

    #endregion
}
