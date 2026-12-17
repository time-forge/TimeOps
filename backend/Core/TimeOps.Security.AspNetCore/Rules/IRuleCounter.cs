using TimeOps.Security.Rules;

namespace TimeOps.Security.AspNetCore.Rules;

/// <param name="RetryAfter">Time until the client may try again; zero when allowed.</param>
public readonly record struct RuleCount(bool Allowed, TimeSpan RetryAfter);

/// <summary>
/// Counts requests per rule and client. In memory by default (<see cref="InMemoryRuleCounter"/>); replace the registration to
/// share counters between replicas. An implementation over a network must answer when that is down: count in memory again,
/// never refuse everyone.
/// </summary>
public interface IRuleCounter
{
    /// <param name="client">The key of the client (<see cref="Network.ClientAddress.Key"/>).</param>
    ValueTask<RuleCount> CountAsync(RuleDefinition rule, string client, CancellationToken ct);
}
