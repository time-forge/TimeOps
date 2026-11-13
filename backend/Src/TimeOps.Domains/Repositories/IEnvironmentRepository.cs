using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

/// <summary>Environments of a workspace with their rules (always loaded).</summary>
public interface IEnvironmentRepository : IRepository<AppEnvironment>
{
    /// <summary>Tracked; null when missing or in another workspace.</summary>
    Task<AppEnvironment?> FindAsync(Guid workspaceId, Guid environmentId, CancellationToken ct);

    /// <summary>Tracked (a reorder changes them all); ordered by <see cref="AppEnvironment.SortOrder"/>.</summary>
    Task<IReadOnlyList<AppEnvironment>> ListTrackedAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>Ordered by <see cref="AppEnvironment.SortOrder"/>; no tracking.</summary>
    Task<IReadOnlyList<AppEnvironment>> ListAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>Another environment of the workspace has this normalized name.</summary>
    Task<bool> NameExistsAsync(Guid workspaceId, string normalizedName, Guid? exceptEnvironmentId, CancellationToken ct);

    Task<int> CountAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>The highest sort order of the workspace; -1 when it has no environment.</summary>
    Task<int> MaxSortOrderAsync(Guid workspaceId, CancellationToken ct);
}
