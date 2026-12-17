using System.Threading.RateLimiting;
using TimeOps.Security.Rules;

namespace TimeOps.Security.AspNetCore.Rules;

/// <summary>
/// Fixed windows in this process's memory: a restart clears them, replicas count apart. The framework drops idle counters.
/// </summary>
public sealed class InMemoryRuleCounter : IRuleCounter, IDisposable
{
    private readonly PartitionedRateLimiter<CounterKey> _limiter = PartitionedRateLimiter.Create<CounterKey, CounterKey>(key =>
        RateLimitPartition.GetFixedWindowLimiter(key, k => new FixedWindowRateLimiterOptions
        {
            PermitLimit = k.Limit.PermitLimit,
            Window = k.Limit.Window,
        }));

    public ValueTask<RuleCount> CountAsync(RuleDefinition rule, string client, CancellationToken ct)
    {
        var limit = rule.RateLimit ?? throw new ArgumentException($"Rule {rule.Id} has no rate limit.", nameof(rule));
        using var lease = _limiter.AttemptAcquire(new CounterKey(rule.Id, limit, client));
        if (lease.IsAcquired) return ValueTask.FromResult(new RuleCount(true, TimeSpan.Zero));
        return ValueTask.FromResult(new RuleCount(false,
            lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter) ? retryAfter : limit.Window));
    }

    public void Dispose() => _limiter.Dispose();

    /// <summary>The numbers are part of the key: changed numbers start new counters at once, a new name does not.</summary>
    private readonly record struct CounterKey(Guid RuleId, RateLimit Limit, string Client);
}
