using System.Collections.Generic;

/// <summary>Build eligible faction reward offers independent of UI or the combat random stream.</summary>
public sealed class UpgradeRewardSelection
{
    private readonly System.Random random;
    public UpgradeRewardSelection(int? seed = null)
    {
        random = seed.HasValue ? new System.Random(seed.Value) : new System.Random();
    }

    public List<UpgradeData> Draw(IReadOnlyList<UpgradeData> pool, FactionInstance faction, int maximumChoices)
    {
        var choices = new List<UpgradeData>();
        if (pool == null || faction == null || maximumChoices <= 0) return choices;
        foreach (UpgradeData upgrade in pool)
            if (upgrade != null && faction.CanApplyUpgrade(upgrade) && !choices.Contains(upgrade))
                choices.Add(upgrade);
        for (int i = choices.Count - 1; i > 0; i--)
        {
            int j = random.Next(i + 1);
            UpgradeData item = choices[i];
            choices[i] = choices[j];
            choices[j] = item;
        }
        if (choices.Count > maximumChoices) choices.RemoveRange(maximumChoices, choices.Count - maximumChoices);
        return choices;
    }
}
