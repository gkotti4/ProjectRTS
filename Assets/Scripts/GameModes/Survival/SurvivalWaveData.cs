using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Scriptable Objects/Game Modes/Survival Wave")]
public sealed class SurvivalWaveData : ScriptableObject
{
    [Min(0)] public int rewardCurrency = 10;
    public List<BattleSquadEntry> enemyArmy = new List<BattleSquadEntry>();
}
