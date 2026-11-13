namespace TimeOps.Sources.Tests.Support;

/// <summary>A clock tests move by hand.</summary>
public sealed class FakeTime(DateTime start) : TimeProvider
{
    public DateTime Now { get; set; } = start;

    public override DateTimeOffset GetUtcNow() => new(DateTime.SpecifyKind(Now, DateTimeKind.Utc));

    public void Advance(TimeSpan by) => Now += by;
}
