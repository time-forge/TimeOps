using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

/// <summary>The security rules of the installation (no workspace id).</summary>
public interface ISecurityRuleRepository : IRepository<SecurityRule>
{
    /// <summary>All rules in order, system rules first; not tracked.</summary>
    Task<IReadOnlyList<SecurityRule>> ListAsync(CancellationToken ct);

    /// <summary>The switched-on rules people created; tracked, to switch them off.</summary>
    Task<IReadOnlyList<SecurityRule>> ListEnabledUserRulesAsync(CancellationToken ct);

    /// <summary>Tracked; null when missing.</summary>
    Task<SecurityRule?> FindAsync(Guid ruleId, CancellationToken ct);

    Task<bool> SystemKeyExistsAsync(string systemKey, CancellationToken ct);

    /// <summary>Saves; false when another rule has the name of <paramref name="rule"/>, or its system key.</summary>
    Task<bool> TrySaveAsync(SecurityRule rule, CancellationToken ct);
}
