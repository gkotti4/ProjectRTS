using System;
using UnityEditor;
using UnityEngine;

/// <summary>Fast edit-mode smoke checks without a Unity Test Framework dependency.</summary>
public static class ProjectRTSFoundationChecks
{
    [MenuItem("Tools/Project RTS/Run Foundation Checks")]
    public static void Run()
    {
        var timeline = new SoldierActionTimeline();
        timeline.Begin(0.5f, 0.5f);
        Expect(timeline.Advance(0.25f) == SoldierActionTimeline.Step.None, "Windup");
        Expect(timeline.Advance(0.25f) == SoldierActionTimeline.Step.Impact, "Impact");
        Expect(timeline.Advance(0f) == SoldierActionTimeline.Step.None, "No duplicate impact");
        Expect(timeline.Advance(0.5f) == SoldierActionTimeline.Step.Complete, "Recovery");
        Expect(timeline.Advance(1f) == SoldierActionTimeline.Step.None, "Completed stays complete");
        timeline.Begin(0.5f, 0.5f);
        Expect(timeline.Advance(5f) == SoldierActionTimeline.Step.Impact, "Large delta still impacts");
        Expect(timeline.Advance(0f) == SoldierActionTimeline.Step.Complete, "Drain completion");
        timeline.Begin(0.5f, 0.5f);
        timeline.Cancel();
        Expect(timeline.Advance(5f) == SoldierActionTimeline.Step.None, "Interrupted never hits");
        timeline.Begin(0f, 0f);
        Expect(timeline.Advance(0f) == SoldierActionTimeline.Step.Impact, "Zero windup");
        Expect(timeline.Advance(0.1f) == SoldierActionTimeline.Step.Complete, "Zero timing completes");
        Debug.Log("Project RTS foundation timeline checks passed.");
    }

    static void Expect(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("Foundation check failed: " + message);
    }
}
