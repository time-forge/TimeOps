using TimeOps.Security.AspNetCore.Rules;
using TimeOps.Security.Rules;

namespace TimeOps.IntegrationTests.Infrastructure.Fakes;

/// <summary>Counts nothing: the rules match, and nobody is ever over a limit.</summary>
public sealed class UnlimitedRuleCounter : IRuleCounter
{
    public ValueTask<RuleCount> CountAsync(RuleDefinition rule, string client, CancellationToken ct) =>
        ValueTask.FromResult(new RuleCount(true, TimeSpan.Zero));
}
