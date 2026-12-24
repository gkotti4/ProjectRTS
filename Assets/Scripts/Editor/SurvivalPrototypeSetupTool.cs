#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// One-click authoring helper for the current Survival vertical slice.
///
/// Creates/refreshes five prototype SurvivalWaveData assets using the project's
/// existing default Infantry, Ranged, and Cavalry SquadData assets. The normal
/// Play Mode Survival launcher discovers these assets automatically by filename.
///
/// This is deliberately prototype content tooling, not runtime progression logic.
/// </summary>
public static class SurvivalPrototypeSetupTool
{
    public const string WaveAssetFolder =
        "Assets/ScriptableObjects/GameModes/Survival";

    [MenuItem("Tools/Project RTS/Legacy/Setup Survival Prototype Waves")]
    static void SetupPrototypeWaves()
    {
        SquadData infantry = FindSquad(SquadCategory.Infantry);
        SquadData ranged = FindSquad(SquadCategory.Ranged);
        SquadData cavalry = FindSquad(SquadCategory.Cavalry);

        if (infantry == null || ranged == null || cavalry == null)
        {
            Debug.LogError(
                "Survival prototype setup needs one Infantry, Ranged, and Cavalry SquadData asset.");
            return;
        }

        EnsureFolder("Assets/ScriptableObjects/GameModes", "Survival");

        CreateOrUpdateWave(
            "SurvivalWave_01_FirstContact.asset",
            "First Contact",
            "A small infantry probing force. Establish your line before the pressure increases.",
            10,
            BattleSquadEntry.Create(infantry, 1));

        CreateOrUpdateWave(
            "SurvivalWave_02_MissileScreen.asset",
            "Missile Screen",
            "Infantry screens enemy archers. Close the distance or protect your own ranged squad.",
            15,
            BattleSquadEntry.Create(infantry, 1),
            BattleSquadEntry.Create(ranged, 1));

        CreateOrUpdateWave(
            "SurvivalWave_03_HammerAndAnvil.asset",
            "Hammer and Anvil",
            "Cavalry joins the attack. Watch your flanks while the infantry fixes your line.",
            20,
            BattleSquadEntry.Create(infantry, 2),
            BattleSquadEntry.Create(cavalry, 1));

        CreateOrUpdateWave(
            "SurvivalWave_04_CombinedArms.asset",
            "Combined Arms",
            "A mixed force attacks together. Use positioning and your accumulated upgrades.",
            25,
            BattleSquadEntry.Create(infantry, 2),
            BattleSquadEntry.Create(ranged, 1),
            BattleSquadEntry.Create(cavalry, 1));

        CreateOrUpdateWave(
            "SurvivalWave_05_FinalAssault.asset",
            "Final Assault",
            "The strongest attack of the run. Hold the army together and commit everything.",
            40,
            BattleSquadEntry.Create(infantry, 2),
            BattleSquadEntry.Create(ranged, 2),
            BattleSquadEntry.Create(cavalry, 1));

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Selection.activeObject =
            AssetDatabase.LoadAssetAtPath<SurvivalWaveData>(
                $"{WaveAssetFolder}/SurvivalWave_01_FirstContact.asset");

        Debug.Log(
            "Survival prototype waves ready: 5 authored waves created/refreshed. " +
            "Enter Play Mode at the company hub, then use Tools/Project RTS/Legacy/Start Survival (Play Mode).");
    }

    static SquadData FindSquad(SquadCategory category)
    {
        string[] guids = AssetDatabase.FindAssets(
            "t:SquadData",
            new[] { "Assets/ScriptableObjects/Military/Squad" });

        for (int index = 0; index < guids.Length; index++)
        {
            string path = AssetDatabase.GUIDToAssetPath(guids[index]);
            SquadData squad = AssetDatabase.LoadAssetAtPath<SquadData>(path);

            if (squad != null && squad.category == category)
                return squad;
        }

        return null;
    }

    static void CreateOrUpdateWave(
        string fileName,
        string waveName,
        string previewText,
        int rewardCurrency,
        params BattleSquadEntry[] enemyArmy)
    {
        string path = $"{WaveAssetFolder}/{fileName}";
        SurvivalWaveData wave =
            AssetDatabase.LoadAssetAtPath<SurvivalWaveData>(path);

        if (wave == null)
        {
            wave = ScriptableObject.CreateInstance<SurvivalWaveData>();
            AssetDatabase.CreateAsset(wave, path);
        }

        Undo.RecordObject(wave, "Setup Survival Prototype Wave");

        wave.waveName = waveName;
        wave.previewText = previewText;
        wave.rewardCurrency = Mathf.Max(0, rewardCurrency);
        wave.enemyArmy.Clear();

        if (enemyArmy != null)
            wave.enemyArmy.AddRange(enemyArmy);

        EditorUtility.SetDirty(wave);
    }

    static void EnsureFolder(string parentFolder, string childFolder)
    {
        string fullPath = $"{parentFolder}/{childFolder}";

        if (!AssetDatabase.IsValidFolder(fullPath))
            AssetDatabase.CreateFolder(parentFolder, childFolder);
    }
}
#endif
