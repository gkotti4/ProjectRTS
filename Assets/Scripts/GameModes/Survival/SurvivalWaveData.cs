using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Scriptable Objects/Game Modes/Survival Wave")]
public sealed class SurvivalWaveData : ScriptableObject
{
    [Header("Identity")]
    [Tooltip("Optional player-facing name. Falls back to Wave N when left blank.")]
    public string waveName;

    [TextArea]
    [Tooltip("Optional short warning or tactical hint shown during Preparation.")]
    public string previewText;

    [Header("Rewards")]
    [Min(0)] public int rewardCurrency = 10;

    [Header("Enemy Army")]
    public List<BattleSquadEntry> enemyArmy = new List<BattleSquadEntry>();
}
