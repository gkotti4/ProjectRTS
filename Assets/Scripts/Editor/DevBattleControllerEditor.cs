#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;

[CustomEditor(typeof(DevBattleController))]
public sealed class DevBattleControllerEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Dev Battle setup", EditorStyles.boldLabel);
        EditorGUILayout.HelpBox("Append scans Assets, including prototype data. Existing slots and order are preserved. Undo is supported.", MessageType.Info);
        using (new EditorGUI.DisabledScope(EditorApplication.isPlayingOrWillChangePlaymode))
        {
            if (GUILayout.Button("Append missing squads")) Append<SquadData>("squadCatalog");
            if (GUILayout.Button("Append missing upgrades")) Append<UpgradeData>("upgradeCatalog");
            if (GUILayout.Button("Check scene and catalogs")) CheckScene();
        }
    }

    void Append<T>(string field) where T : ScriptableObject
    {
        serializedObject.Update();
        SerializedProperty list = serializedObject.FindProperty(field);
        var seen = new HashSet<Object>();
        for (int i = 0; i < list.arraySize; i++)
            seen.Add(list.GetArrayElementAtIndex(i).objectReferenceValue);

        var paths = new List<string>();
        foreach (string guid in AssetDatabase.FindAssets("t:" + typeof(T).Name, new[] { "Assets" }))
            paths.Add(AssetDatabase.GUIDToAssetPath(guid));
        paths.Sort(System.StringComparer.OrdinalIgnoreCase);
        int added = 0;
        foreach (string path in paths)
        {
            T item = AssetDatabase.LoadAssetAtPath<T>(path);
            if (item == null || !seen.Add(item)) continue;
            int index = list.arraySize;
            list.arraySize = index + 1;
            list.GetArrayElementAtIndex(index).objectReferenceValue = item;
            added++;
        }
        serializedObject.ApplyModifiedProperties();
        Debug.Log($"Appended {added} {typeof(T).Name} assets.", target);
    }

    void CheckScene()
    {
        var owner = (DevBattleController)target;
        var scene = owner.gameObject.scene;
        if (!scene.IsValid() || !scene.isLoaded)
        {
            Debug.LogWarning("Select the Dev Battle scene instance.", owner);
            return;
        }

        var active = new List<Behaviour>();
        foreach (GameObject root in scene.GetRootGameObjects())
            foreach (Behaviour component in root.GetComponentsInChildren<Behaviour>(true))
                if (component != null && component.enabled && component.gameObject.activeInHierarchy)
                    active.Add(component);

        var issues = new List<string>();
        void Expect<T>(int expected = 1) where T : Behaviour
        {
            int count = active.FindAll(c => c is T).Count;
            if (count != expected) issues.Add($"{typeof(T).Name} active count {count}, expected {expected}.");
        }
        Expect<DevBattleController>();
        Expect<GameManager>();
        Expect<GameLayers>();
        Expect<SquadManager>();
        Expect<SelectionManager>();
        Expect<PlayerInputHandler>();
        Expect<BattleGameModeController>(0);
        Expect<BattleArmyAI>(0);
        Expect<ContractMercenaryController>(0);
        Expect<ContractMercenaryUI>(0);
        Expect<SurvivalGameModeController>(0);
        if (serializedObject.FindProperty("createRuntimePanel").boolValue)
        {
            Expect<EventSystem>();
            Expect<DevBattlePanel>(0);
            if (!active.Exists(c => c is BaseInputModule)) issues.Add("Missing active UI input module.");
        }
        if (!active.Exists(c => c is Camera && c.CompareTag("MainCamera")))
            issues.Add("Missing active camera tagged MainCamera.");
        foreach (Behaviour component in active)
        {
            if (component is GameLayers layers && layers.GroundLayers.value == 0)
                issues.Add("GameLayers has no ground layers.");
            if (component is GameManager manager)
            {
                var config = new SerializedObject(manager);
                foreach (string field in new[] { "playerFactionData", "enemyFactionData" })
                    if (config.FindProperty(field).objectReferenceValue == null)
                        issues.Add("Direct scene play needs GameManager." + field);
            }
        }

        if (owner.SquadCatalog.Count == 0) issues.Add("Empty squad catalog.");
        var seen = new HashSet<Object>();
        foreach (SquadData squad in owner.SquadCatalog)
        {
            if (squad == null) issues.Add("Empty squad slot.");
            else if (!seen.Add(squad)) issues.Add("Duplicate squad " + squad.name);
            else if (squad.squadPrefab == null || squad.soldierData == null || squad.soldierData.prefab == null)
                issues.Add("Missing squad prefab, soldier data or soldier prefab on " + squad.name);
        }
        foreach (UpgradeData upgrade in owner.UpgradeCatalog)
        {
            if (upgrade == null) issues.Add("Empty upgrade slot.");
            else if (!seen.Add(upgrade)) issues.Add("Duplicate upgrade " + upgrade.name);
        }
        if (issues.Count > 0)
            Debug.LogWarning("Dev Battle checks\n" + string.Join("\n", issues), owner);
        else
            Debug.Log("Dev Battle references look ready. Test ground clicks and NavMesh placement in Play Mode.", owner);
    }
}
#endif
