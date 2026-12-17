using Microsoft.Extensions.Logging;
using TimeOps.Application.Features.SecurityRules;
using TimeOps.Application.Services;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.SecurityRules;

public sealed class SecurityRuleBootstrapService(
    ISecurityRuleRepository rules,
    TimeProvider time,
    ILogger<SecurityRuleBootstrapService> logger) : ISecurityRuleBootstrapService
{
    public async Task EnsureSystemRulesAsync(CancellationToken ct)
    {
        foreach (var (key, definition) in SystemSecurityRules.All)
        {
            if (await rules.SystemKeyExistsAsync(key, ct)) continue;

            var rule = SecurityRule.CreateSystem(key, definition.Name, definition.Kind.ToEntity(), definition.Action.ToEntity(),
                definition.RateLimit?.PermitLimit, (int?)definition.RateLimit?.Window.TotalSeconds, time.GetUtcNow().UtcDateTime);
            await rules.AddAsync(rule, ct);
            // Another replica added it at the same moment, or someone's rule has the name: the catalog's rule applies anyway.
            if (!await rules.TrySaveAsync(rule, ct))
                logger.LogWarning("System security rule {SystemKey} was not added: it exists already or its name is taken.", key);
        }
    }
}
