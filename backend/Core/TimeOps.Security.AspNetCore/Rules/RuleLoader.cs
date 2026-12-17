using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using TimeOps.Security.Rules;

namespace TimeOps.Security.AspNetCore.Rules;

/// <summary>
/// Reads the rules from the application's <see cref="IRuleSource"/>, in a scope of its own (the source may use a database).
/// Called by one <see cref="Snapshot{T}"/>, which never runs two loads at a time.
/// </summary>
internal sealed class RuleLoader(IServiceScopeFactory scopes, ILogger<RuleLoader> logger)
{
    /// <summary>Invalid rules already logged: each is logged once, not at every refresh.</summary>
    private HashSet<Guid> _reported = [];

    public async Task<RuleSet> LoadAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var rules = await scope.ServiceProvider.GetRequiredService<IRuleSource>().LoadAsync(ct);

        var invalid = new HashSet<Guid>();
        var set = RuleSet.Create(rules, (rule, problems) =>
        {
            invalid.Add(rule.Id);
            if (!_reported.Contains(rule.Id))
                logger.LogError("Security rule {RuleId} is invalid and not applied: {Problems}",
                    rule.Id, string.Join(" ", problems.Select(p => $"{p.Field}: {p.Message}")));
        });
        _reported = invalid;
        return set;
    }
}
