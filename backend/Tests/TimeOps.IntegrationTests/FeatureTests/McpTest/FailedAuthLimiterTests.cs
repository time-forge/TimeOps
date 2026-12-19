using Microsoft.Extensions.Options;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using TimeOps.Mcp;
using TimeOps.Mcp.Authentication;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.McpTest;

/// <summary>The failed-token counter under many clients (an attacker rotating addresses): ended windows go, running ones stay.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class FailedAuthLimiterTests
{
    private const int Limit = 3;
    private const int ManyClients = 10_001;

    private readonly FakeTime _time = new(new DateTime(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc));

    private FailedAuthLimiter New() => new(Options.Create(new McpOptions { FailedAuthPerMinute = Limit }), _time);

    private static void Fail(FailedAuthLimiter limiter, string client, int times = Limit)
    {
        for (var i = 0; i < times; i++) limiter.RecordFailure(client);
    }

    [Fact]
    public void ManyClients_DroppingEndedWindows_KeepsTheBlockOfARunningOne()
    {
        var limiter = New();
        for (var i = 0; i < ManyClients - 1; i++) limiter.RecordFailure($"old-{i}");
        _time.Advance(FailedAuthLimiter.Window);

        Fail(limiter, "attacker"); // over the tracking limit: the old windows have ended and are dropped

        Assert.NotNull(limiter.BlockedFor("attacker"));
        Assert.Null(limiter.BlockedFor("old-0"));
    }

    [Fact]
    public void ManyClients_InRunningWindows_AreNeverDropped()
    {
        var limiter = New();
        Fail(limiter, "attacker");

        for (var i = 0; i < ManyClients; i++) limiter.RecordFailure($"other-{i}");

        Assert.NotNull(limiter.BlockedFor("attacker"));
    }
}
