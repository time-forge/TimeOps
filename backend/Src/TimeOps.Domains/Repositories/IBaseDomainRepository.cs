using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

public interface IBaseDomainRepository : IRepository<BaseDomain>
{
    /// <summary>Tracked; null when missing or in another workspace.</summary>
    Task<BaseDomain?> FindAsync(Guid workspaceId, Guid id, CancellationToken ct);

    /// <summary>Every base domain of the workspace (one Docker host's when given), default first, then by name; no tracking.</summary>
    Task<IReadOnlyList<BaseDomain>> ListAsync(Guid workspaceId, Guid? dockerHostId, CancellationToken ct);

    /// <summary>Tracked: the base domains of one Docker host (to move the default).</summary>
    Task<IReadOnlyList<BaseDomain>> ListForHostTrackedAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);

    /// <summary>The Docker host's default base domain ("Generate domain"); no tracking.</summary>
    Task<BaseDomain?> FindDefaultForHostAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);

    Task<bool> NameExistsAsync(Guid workspaceId, Guid dockerHostId, string name, CancellationToken ct);

    /// <summary>Saves; false when the unique (target, name) index refused it (a concurrent create).</summary>
    Task<bool> TrySaveAsync(CancellationToken ct);
}
