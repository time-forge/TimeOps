namespace TimeOps.Kubernetes.Tests;

/// <summary>A clock that moves one second each time it is read, so timeouts expire without real waiting.</summary>
internal sealed class SteppingTime : TimeProvider
{
    private DateTimeOffset _now = new(2026, 11, 10, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now = _now.AddSeconds(1);
}
