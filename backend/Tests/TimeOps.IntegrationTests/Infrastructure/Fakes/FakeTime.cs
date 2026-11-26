namespace TimeOps.IntegrationTests.Infrastructure.Fakes;

/// <summary>
/// A clock tests move by hand. Replaces the Api's <see cref="TimeProvider"/> in a factory of its own: moving it also
/// ages session cookies, so tests sharing a factory must not advance it.
/// </summary>
public sealed class FakeTime(DateTime start) : TimeProvider
{
    private DateTime _now = DateTime.SpecifyKind(start, DateTimeKind.Utc);
    private readonly Lock _lock = new();

    public override DateTimeOffset GetUtcNow()
    {
        lock (_lock) return new DateTimeOffset(_now);
    }

    public void Advance(TimeSpan by)
    {
        lock (_lock) _now += by;
    }
}
