using System.Collections.Generic;
using UnityEngine;

/// -----------------------------------------------------------------------------
/// SelectedAttackTargetVisualizer
/// -----------------------------------------------------------------------------
///
/// Presentation-only indicator for the current attack targets of selected squads.
///
/// While one or more player squads are selected, every distinct live SquadCombat
/// target receives a subtle ground ring + X. The indicator follows the target if
/// it moves and disappears automatically when:
/// - the player's selection changes,
/// - the selected squad clears/switches target,
/// - the target is destroyed.
///
/// This complements OrderFeedbackVisualizer:
/// - OrderFeedbackVisualizer = short confirmation when the order is issued.
/// - SelectedAttackTargetVisualizer = persistent "what am I attacking?" state.
///
/// No scene setup is required. The component creates itself after each scene load.
/// -----------------------------------------------------------------------------
[DisallowMultipleComponent]
public sealed class SelectedAttackTargetVisualizer : MonoBehaviour
{
    #region Tuning

    [Header("Target Marker")]
    [Min(0.1f)]
    [SerializeField] private float targetMarkerRadius = 1.25f;

    [Range(8, 64)]
    [SerializeField] private int targetMarkerSegments = 28;

    [Min(0.005f)]
    [SerializeField] private float targetMarkerLineWidth = 0.045f;

    [Min(0f)]
    [SerializeField] private float targetMarkerHeightOffset = 0.10f;

    [SerializeField] private Color targetMarkerColor =
        new Color(1f, 0.2f, 0.15f, 0.75f);

    #endregion

    #region Runtime

    private static SelectedAttackTargetVisualizer instance;

    private sealed class TargetMarker
    {
        public SquadController target;
        public LineRenderer ring;
        public LineRenderer crossA;
        public LineRenderer crossB;
    }

    private readonly Dictionary<SquadController, TargetMarker> activeMarkers =
        new Dictionary<SquadController, TargetMarker>();

    private readonly HashSet<SquadController> desiredTargets =
        new HashSet<SquadController>();

    private readonly List<SquadController> removalBuffer =
        new List<SquadController>();

    private Material lineMaterial;

    #endregion

    #region Bootstrap

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void EnsureRuntimeInstance()
    {
        if (instance != null)
            return;

        SelectedAttackTargetVisualizer existing =
            FindFirstObjectByType<SelectedAttackTargetVisualizer>();

        if (existing != null)
        {
            instance = existing;
            return;
        }

        GameObject visualizerObject =
            new GameObject("SelectedAttackTargetVisualizer");

        instance =
            visualizerObject.AddComponent<SelectedAttackTargetVisualizer>();
    }

    #endregion

    #region Unity Lifecycle

    void Awake()
    {
        if (instance != null && instance != this)
        {
            Destroy(gameObject);
            return;
        }

        instance = this;

        Shader shader = Shader.Find("Sprites/Default");

        if (shader == null)
            shader = Shader.Find("Unlit/Color");

        if (shader != null)
        {
            lineMaterial = new Material(shader)
            {
                name = "SelectedAttackTarget_RuntimeMaterial",
                hideFlags = HideFlags.HideAndDontSave
            };
        }
    }

    void Update()
    {
        RefreshDesiredTargets();
        SynchronizeMarkers();
        UpdateMarkerPositions();
    }

    void OnDestroy()
    {
        ClearAllMarkers();

        if (lineMaterial != null)
            Destroy(lineMaterial);

        if (instance == this)
            instance = null;
    }

    void OnValidate()
    {
        targetMarkerRadius =
            Mathf.Max(0.1f, targetMarkerRadius);

        targetMarkerSegments =
            Mathf.Clamp(targetMarkerSegments, 8, 64);

        targetMarkerLineWidth =
            Mathf.Max(0.005f, targetMarkerLineWidth);

        targetMarkerHeightOffset =
            Mathf.Max(0f, targetMarkerHeightOffset);
    }

    #endregion

    #region Target Resolution

    void RefreshDesiredTargets()
    {
        desiredTargets.Clear();

        if (SelectionManager.Instance == null)
            return;

        IReadOnlyList<ISelectable> selectedObjects =
            SelectionManager.Instance.GetSelectedObjects();

        if (selectedObjects == null)
            return;

        for (int index = 0; index < selectedObjects.Count; index++)
        {
            if (selectedObjects[index] is not SquadController selectedSquad)
                continue;

            if (selectedSquad.Combat == null)
                continue;

            SquadController target =
                selectedSquad.Combat.TargetSquad;

            if (!IsValidTarget(target))
                continue;

            desiredTargets.Add(target);
        }
    }

    bool IsValidTarget(SquadController target)
    {
        return target != null &&
               target.IsInitialized &&
               target.Roster != null &&
               target.Roster.HasLivingSoldiers;
    }

    #endregion

    #region Marker Lifetime

    void SynchronizeMarkers()
    {
        foreach (SquadController target in desiredTargets)
        {
            if (activeMarkers.ContainsKey(target))
                continue;

            activeMarkers[target] =
                CreateTargetMarker(target);
        }

        removalBuffer.Clear();

        foreach (KeyValuePair<SquadController, TargetMarker> pair in activeMarkers)
        {
            if (pair.Key == null ||
                !desiredTargets.Contains(pair.Key))
            {
                removalBuffer.Add(pair.Key);
            }
        }

        for (int index = 0; index < removalBuffer.Count; index++)
            RemoveTargetMarker(removalBuffer[index]);

        removalBuffer.Clear();
    }

    TargetMarker CreateTargetMarker(SquadController target)
    {
        GameObject root =
            new GameObject($"AttackTarget_{target.name}");

        root.transform.SetParent(
            transform,
            worldPositionStays: true);

        TargetMarker marker = new TargetMarker
        {
            target = target,
            ring = CreateRenderer(root.transform, "Ring"),
            crossA = CreateRenderer(root.transform, "CrossA"),
            crossB = CreateRenderer(root.transform, "CrossB")
        };

        return marker;
    }

    void RemoveTargetMarker(SquadController target)
    {
        if (!activeMarkers.TryGetValue(target, out TargetMarker marker))
            return;

        if (marker != null)
        {
            GameObject root =
                marker.ring != null
                    ? marker.ring.transform.parent.gameObject
                    : null;

            if (root != null)
                Destroy(root);
        }

        activeMarkers.Remove(target);
    }

    void ClearAllMarkers()
    {
        foreach (TargetMarker marker in activeMarkers.Values)
        {
            if (marker == null || marker.ring == null)
                continue;

            Transform parent = marker.ring.transform.parent;

            if (parent != null)
                Destroy(parent.gameObject);
        }

        activeMarkers.Clear();
    }

    #endregion

    #region Marker Presentation

    void UpdateMarkerPositions()
    {
        foreach (TargetMarker marker in activeMarkers.Values)
        {
            if (marker == null || !IsValidTarget(marker.target))
                continue;

            Vector3 center =
                marker.target.transform.position;

            center.y += targetMarkerHeightOffset;

            UpdateRing(marker.ring, center);
            UpdateCross(marker.crossA, marker.crossB, center);
        }
    }

    void UpdateRing(
        LineRenderer renderer,
        Vector3 center)
    {
        if (renderer == null)
            return;

        int segments =
            Mathf.Clamp(targetMarkerSegments, 8, 64);

        renderer.positionCount = segments + 1;

        for (int index = 0; index <= segments; index++)
        {
            float angle =
                (index / (float)segments) *
                Mathf.PI *
                2f;

            Vector3 point =
                center +
                new Vector3(
                    Mathf.Cos(angle) * targetMarkerRadius,
                    0f,
                    Mathf.Sin(angle) * targetMarkerRadius);

            renderer.SetPosition(index, point);
        }
    }

    void UpdateCross(
        LineRenderer crossA,
        LineRenderer crossB,
        Vector3 center)
    {
        float halfSize =
            targetMarkerRadius * 0.65f;

        if (crossA != null)
        {
            crossA.positionCount = 2;
            crossA.SetPosition(
                0,
                center + new Vector3(-halfSize, 0f, -halfSize));

            crossA.SetPosition(
                1,
                center + new Vector3(halfSize, 0f, halfSize));
        }

        if (crossB != null)
        {
            crossB.positionCount = 2;
            crossB.SetPosition(
                0,
                center + new Vector3(-halfSize, 0f, halfSize));

            crossB.SetPosition(
                1,
                center + new Vector3(halfSize, 0f, -halfSize));
        }
    }

    LineRenderer CreateRenderer(
        Transform parent,
        string objectName)
    {
        GameObject lineObject =
            new GameObject(objectName);

        lineObject.transform.SetParent(
            parent,
            worldPositionStays: true);

        LineRenderer renderer =
            lineObject.AddComponent<LineRenderer>();

        renderer.useWorldSpace = true;
        renderer.loop = false;

        renderer.startWidth =
            targetMarkerLineWidth;

        renderer.endWidth =
            targetMarkerLineWidth;

        renderer.startColor =
            targetMarkerColor;

        renderer.endColor =
            targetMarkerColor;

        renderer.numCapVertices = 2;
        renderer.numCornerVertices = 2;

        if (lineMaterial != null)
            renderer.material = lineMaterial;

        return renderer;
    }

    #endregion
}
