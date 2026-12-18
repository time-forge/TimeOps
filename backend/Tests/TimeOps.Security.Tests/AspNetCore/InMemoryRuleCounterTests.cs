using TimeOps.Security.AspNetCore.Rules;
using TimeOps.Security.Rules;
using TimeOps.Security.Tests.Rules;
using Xunit;

namespace TimeOps.Security.Tests.AspNetCore;

[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class InMemoryRuleCounterTests : IDisposable
{
    private const string Client = "203.0.113.1";
    private static readonly RuleDefinition Rule =
        TestRules.Rule([TestRules.Condition(RuleField.Path, RuleOperator.StartsWith, "/")]) with { RateLimit = new RateLimit(5, TimeSpan.FromMinutes(1)) };

    private readonly InMemoryRuleCounter _counter = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _counter.Dispose();

    private async Task UseUpAsync(RuleDefinition rule, string client)
    {
        for (var i = 0; i < rule.RateLimit!.PermitLimit; i++) Assert.True((await _counter.CountAsync(rule, client, Ct)).Allowed);
        Assert.False((await _counter.CountAsync(rule, client, Ct)).Allowed);
    }

    [Fact]
    public async Task Count_OverTheLimit_SaysHowLongToWait()
    {
        await UseUpAsync(Rule, Client);

        var count = await _counter.CountAsync(Rule, Client, Ct);

        Assert.False(count.Allowed);
        Assert.InRange(count.RetryAfter, TimeSpan.FromTicks(1), TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Count_OtherClientOrRule_HasItsOwnCounter()
    {
        await UseUpAsync(Rule, Client);

        Assert.True((await _counter.CountAsync(Rule, "203.0.113.2", Ct)).Allowed);
        Assert.True((await _counter.CountAsync(Rule with { Id = Guid.NewGuid() }, Client, Ct)).Allowed);
    }

    [Fact]
    public async Task Count_AfterNewNumbers_StartsAgain_ButNotAfterANewName()
    {
        await UseUpAsync(Rule, Client);

        Assert.False((await _counter.CountAsync(Rule with { Name = "Renamed", RateLimit = Rule.RateLimit! with { } }, Client, Ct)).Allowed);
        Assert.True((await _counter.CountAsync(Rule with { RateLimit = new RateLimit(6, TimeSpan.FromMinutes(1)) }, Client, Ct)).Allowed);
    }

    [Fact]
    public async Task Count_RuleWithoutRateLimit_Throws()
    {
        // Only a rate limit rule is counted: a custom rule reaching the counter is a bug of the caller, not "allowed".
        await Assert.ThrowsAsync<ArgumentException>(async () => await _counter.CountAsync(Rule with { RateLimit = null }, Client, Ct));
    }
}
