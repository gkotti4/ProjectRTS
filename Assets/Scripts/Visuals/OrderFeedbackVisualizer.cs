using System.Collections.Generic;
using UnityEngine;

/// -----------------------------------------------------------------------------
/// OrderFeedbackVisualizer
/// -----------------------------------------------------------------------------
///
/// Lightweight, presentation-only confirmation for player-issued squad orders.
/// Creates itself on first use; no scene object or prefab setup is required.
///
/// Move order:
/// - circular destination marker
/// - one short line from each ordered squad toward its assigned destination
///
/// Attack order:
/// - circular target marker with an X
/// - one short line from each ordered squad toward the target squad
///
/// This is intentionally transient feedback, not a persistent representation of
/// the complete queued-command state.
/// -----------------------------------------------------------------------------
[DisallowMultipleComponent]
public sealed class OrderFeedbackVisualizer : MonoBehaviour
{
    #region Tuning

    [Header("Lifetime")]
    [Min(0.05f)]
    [SerializeField] private float orderFeedbackDuration = 0.85f;

    [Header("Line")]
    [Min(0.005f)]
    [SerializeField] private float orderFeedbackLineWidth = 0.055f;

    [Min(0f)]
    [SerializeField] private float orderFeedbackHeightOffset = 0.12f;

    [Header("Marker")]
    [Min(0.1f)]
    [SerializeField] private float moveMarkerRadius = 0.8f;

    [Min(0.1f)]
    [SerializeField] private float attackMarkerRadius = 1.0f;

    [Range(8, 64)]
    [SerializeField] private int markerSegments = 28;

    [Header("Colors")]
    [SerializeField] private Color moveOrderColor =
        new Color(0.25f, 0.85f, 1f, 0.9f);

    [SerializeField] private Color attackOrderColor =
        new Color(1f, 0.25f, 0.2f, 0.95f);

    #endregion

    #region Runtime

    private static OrderFeedbackVisualizer instance;

    private readonly List<LineRenderer> activeRenderers =
        new List<LineRenderer>();

    private Material lineMaterial;
    private float feedbackTimer = 0f;

    #endregion

    #region Static API

    public static void ShowMoveOrder(
        IReadOnlyList<SquadController> squads,
        IReadOnlyList<Vector3> destinations,
        Vector3 groupDestination)
    {
        OrderFeedbackVisualizer visualizer = GetOrCreate();
        visualizer?.DisplayMoveOrder(
            squads,
            destinations,
            groupDestination);
    }

    public static void ShowAttackOrder(
        IReadOnlyList<SquadController> squads,
        SquadController targetSquad)
    {
        OrderFeedbackVisualizer visualizer = GetOrCreate();
        visualizer?.DisplayAttackOrder(
            squads,
            targetSquad);
    }

    static OrderFeedbackVisualizer GetOrCreate()
    {
        if (instance != null)
            return instance;

        instance = FindFirstObjectByType<OrderFeedbackVisualizer>();

        if (instance != null)
            return instance;

        GameObject visualizerObject =
            new GameObject("OrderFeedbackVisualizer");

        instance =
            visualizerObject.AddComponent<OrderFeedbackVisualizer>();

        return instance;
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
                name = "OrderFeedback_RuntimeMaterial",
                hideFlags = HideFlags.HideAndDontSave
            };
        }
    }

    void Update()
    {
        if (activeRenderers.Count == 0)
            return;

        feedbackTimer -= Time.deltaTime;

        if (feedbackTimer <= 0f)
            Clear();
    }

    void OnDestroy()
    {
        if (instance == this)
            instance = null;

        if (lineMaterial != null)
            Destroy(lineMaterial);
    }

    void OnValidate()
    {
        orderFeedbackDuration =
            Mathf.Max(0.05f, orderFeedbackDuration);

        orderFeedbackLineWidth =
            Mathf.Max(0.005f, orderFeedbackLineWidth);

        orderFeedbackHeightOffset =
            Mathf.Max(0f, orderFeedbackHeightOffset);

        moveMarkerRadius =
            Mathf.Max(0.1f, moveMarkerRadius);

        attackMarkerRadius =
            Mathf.Max(0.1f, attackMarkerRadius);

        markerSegments =
            Mathf.Clamp(markerSegments, 8, 64);
    }

    #endregion

    #region Presentation

    void DisplayMoveOrder(
        IReadOnlyList<SquadController> squads,
        IReadOnlyList<Vector3> destinations,
        Vector3 groupDestination)
    {
        Clear();

        CreateCircle(
            groupDestination,
            moveMarkerRadius,
            moveOrderColor);

        int count = Mathf.Min(
            squads != null ? squads.Count : 0,
            destinations != null ? destinations.Count : 0);

        for (int index = 0; index < count; index++)
        {
            SquadController squad = squads[index];

            if (squad == null)
                continue;

            CreateLine(
                squad.transform.position,
                destinations[index],
                moveOrderColor);
        }

        BeginLifetime();
    }

    void DisplayAttackOrder(
        IReadOnlyList<SquadController> squads,
        SquadController targetSquad)
    {
        if (targetSquad == null)
            return;

        Clear();

        Vector3 targetPosition =
            targetSquad.transform.position;

        CreateCircle(
            targetPosition,
            attackMarkerRadius,
            attackOrderColor);

        CreateAttackCross(
            targetPosition,
            attackMarkerRadius * 0.7f,
            attackOrderColor);

        if (squads != null)
        {
            for (int index = 0; index < squads.Count; index++)
            {
                SquadController squad = squads[index];

                if (squad == null)
                    continue;

                CreateLine(
                    squad.transform.position,
                    targetPosition,
                    attackOrderColor);
            }
        }

        BeginLifetime();
    }

    void BeginLifetime()
    {
        feedbackTimer =
            Mathf.Max(0.05f, orderFeedbackDuration);
    }

    void Clear()
    {
        for (int index = 0; index < activeRenderers.Count; index++)
        {
            LineRenderer renderer = activeRenderers[index];

            if (renderer != null)
                Destroy(renderer.gameObject);
        }

        activeRenderers.Clear();
        feedbackTimer = 0f;
    }

    #endregion

    #region Primitive Drawing

    void CreateCircle(
        Vector3 center,
        float radius,
        Color color)
    {
        int segments =
            Mathf.Clamp(markerSegments, 8, 64);

        Vector3[] points =
            new Vector3[segments + 1];

        Vector3 raisedCenter =
            Raise(center);

        for (int index = 0; index <= segments; index++)
        {
            float angle =
                (index / (float)segments) *
                Mathf.PI *
                2f;

            points[index] =
                raisedCenter +
                new Vector3(
                    Mathf.Cos(angle) * radius,
                    0f,
                    Mathf.Sin(angle) * radius);
        }

        CreatePolyline(
            points,
            color);
    }

    void CreateAttackCross(
        Vector3 center,
        float halfSize,
        Color color)
    {
        Vector3 raisedCenter =
            Raise(center);

        CreatePolyline(
            new[]
            {
                raisedCenter + new Vector3(-halfSize, 0f, -halfSize),
                raisedCenter + new Vector3( halfSize, 0f,  halfSize)
            },
            color);

        CreatePolyline(
            new[]
            {
                raisedCenter + new Vector3(-halfSize, 0f,  halfSize),
                raisedCenter + new Vector3( halfSize, 0f, -halfSize)
            },
            color);
    }

    void CreateLine(
        Vector3 start,
        Vector3 end,
        Color color)
    {
        CreatePolyline(
            new[]
            {
                Raise(start),
                Raise(end)
            },
            color);
    }

    void CreatePolyline(
        Vector3[] points,
        Color color)
    {
        if (points == null || points.Length < 2)
            return;

        GameObject lineObject =
            new GameObject("OrderFeedbackLine");

        lineObject.transform.SetParent(
            transform,
            worldPositionStays: true);

        LineRenderer renderer =
            lineObject.AddComponent<LineRenderer>();

        renderer.useWorldSpace = true;
        renderer.loop = false;
        renderer.positionCount = points.Length;

        renderer.startWidth =
            Mathf.Max(0.005f, orderFeedbackLineWidth);

        renderer.endWidth =
            Mathf.Max(0.005f, orderFeedbackLineWidth);

        renderer.startColor = color;
        renderer.endColor = color;

        renderer.numCapVertices = 2;
        renderer.numCornerVertices = 2;

        if (lineMaterial != null)
            renderer.material = lineMaterial;

        renderer.SetPositions(points);

        activeRenderers.Add(renderer);
    }

    Vector3 Raise(Vector3 position)
    {
        position.y +=
            Mathf.Max(0f, orderFeedbackHeightOffset);

        return position;
    }

    #endregion
}
