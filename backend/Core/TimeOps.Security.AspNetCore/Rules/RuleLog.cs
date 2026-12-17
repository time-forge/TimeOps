using Microsoft.Extensions.Logging;
using TimeOps.Security.Rules;

namespace TimeOps.Security.AspNetCore.Rules;

/// <summary>
/// Logs what a rule stops: at most one line per rule, client and window (a custom rule: minute), so an attack cannot fill the disk. Never the
/// path: it is the client's text and may hold line breaks or secrets.
/// </summary>
internal sealed class RuleLog(ILogger<RuleLog> logger) : IDisposable
{
    private static readonly RateLimit OncePerMinute = new(1, TimeSpan.FromMinutes(1));

    private readonly InMemoryRuleCounter _lines = new();

    /// <summary>A custom rule matched.</summary>
    public async ValueTask MatchedAsync(RuleDefinition rule, string client, CancellationToken ct)
    {
        var line = await _lines.CountAsync(rule with { RateLimit = OncePerMinute }, client, ct);
        if (!line.Allowed) return;
        logger.LogWarning("Security rule {RuleName} ({RuleId}): client {Client} matches; action {Action}.",
            rule.Name, rule.Id, client, rule.Action);
    }

    public async ValueTask OverLimitAsync(RuleDefinition rule, RateLimit limit, string client, CancellationToken ct)
    {
        var line = await _lines.CountAsync(rule with { RateLimit = limit with { PermitLimit = 1 } }, client, ct);
        if (!line.Allowed) return;
        logger.LogWarning(
            "Security rule {RuleName} ({RuleId}): client {Client} is over {PermitLimit} requests in {WindowSeconds} s; action {Action}.",
            rule.Name, rule.Id, client, limit.PermitLimit, limit.Window.TotalSeconds, rule.Action);
    }

    public void Dispose() => _lines.Dispose();
}
