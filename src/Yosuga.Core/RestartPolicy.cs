namespace Yosuga.Core;

/// <summary>
/// Automatic restart policy for abnormal server exits: failures are counted in a sliding five-minute
/// window and the third failure inside the window disables automatic restarts until a manual start.
/// </summary>
public sealed class RestartPolicy
{
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
    public const int Limit = 3;

    private readonly Queue<DateTimeOffset> failures = new();

    public bool Disabled { get; private set; }

    /// <summary>Records an abnormal exit and returns whether the server may be restarted automatically.</summary>
    public bool RecordFailure(DateTimeOffset now)
    {
        while (failures.TryPeek(out var first) && now - first >= Window) failures.Dequeue();
        failures.Enqueue(now);
        if (failures.Count >= Limit) Disabled = true;
        return !Disabled;
    }

    /// <summary>A manual start clears all recorded failures.</summary>
    public void Reset()
    {
        failures.Clear();
        Disabled = false;
    }
}
