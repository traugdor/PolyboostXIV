namespace PolyBoost.Core;

/// <summary>Allows an action a few times in a stretch of time, so that two plugins reacting to each other cannot loop for ever.</summary>
public sealed class RateLimit(int times, TimeSpan within)
{
    private readonly Queue<DateTime> used = new();

    public bool Allow(DateTime now)
    {
        while (used.Count > 0 && now - used.Peek() >= within)
            used.Dequeue();
        if (used.Count >= times)
            return false;
        used.Enqueue(now);
        return true;
    }

    public void Reset() => used.Clear();
}
