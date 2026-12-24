/// <summary>Elapsed simulation time for one committed attack. No animation dependency.</summary>
public sealed class SoldierActionTimeline
{
    public enum Step { None, Impact, Complete }
    public float Elapsed { get; private set; }
    public float Windup { get; private set; }
    public float Duration { get; private set; }
    public bool ImpactConsumed { get; private set; }
    public bool Active { get; private set; }

    public void Begin(float windup, float recovery)
    {
        Windup = System.Math.Max(0f, windup);
        Duration = System.Math.Max(0.01f, Windup + System.Math.Max(0f, recovery));
        Elapsed = 0f;
        ImpactConsumed = false;
        Active = true;
    }

    // Call once with dt, then once with zero after handling Impact to drain
    // completion in the same frame when a large dt crosses both boundaries.
    public Step Advance(float dt)
    {
        if (!Active) return Step.None;
        Elapsed += System.Math.Max(0f, dt);
        if (!ImpactConsumed && Elapsed >= Windup)
        {
            ImpactConsumed = true;
            return Step.Impact;
        }
        if (Elapsed >= Duration)
        {
            Active = false;
            return Step.Complete;
        }
        return Step.None;
    }

    public void Cancel()
    {
        Active = false;
        ImpactConsumed = true;
    }
}
