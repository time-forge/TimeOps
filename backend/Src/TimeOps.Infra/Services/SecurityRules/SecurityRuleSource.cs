using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TimeOps.Application.Features.SecurityRules;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Security.Rules;

namespace TimeOps.Infra.Services.SecurityRules;

/// <summary>
/// The rules that apply, for the security library: the switched-on rows of the table. A system rule that is missing or
/// damaged applies as in the catalog: only switching it off removes it.
/// </summary>
public sealed class SecurityRuleSource(
    ISecurityRuleRepository rules,
    IOptions<SecurityOptions> options,
    ILogger<SecurityRuleSource> logger) : IRuleSource
{
    public async Task<IReadOnlyList<RuleDefinition>> LoadAsync(CancellationToken ct)
    {
        // Before the database: this is also the way out when it cannot be reached.
        if (!options.Value.RulesEnabled) return SystemSecurityRules.Definitions;

        var rows = await rules.ListAsync(ct);
        var system = SystemSecurityRules.All
            .Select(rule => ToDefinition(rule, rows.FirstOrDefault(row => row.SystemKey == rule.Key)))
            .OfType<RuleDefinition>();
        return [.. system, .. rows.Where(row => row is { IsSystem: false, Enabled: true }).Select(row => row.ToDefinition())];
    }

    /// <summary>Null when someone switched it off.</summary>
    private RuleDefinition? ToDefinition(SystemSecurityRule rule, SecurityRule? row)
    {
        if (row is null) return rule.Definition;
        if (!row.Enabled) return null;
        var definition = row.ToDefinition();
        if (RuleValidator.Validate(definition).Count == 0) return definition;
        logger.LogWarning("System security rule {SystemKey} is not valid in the database; its default applies.", rule.Key);
        return rule.Definition;
    }
}
