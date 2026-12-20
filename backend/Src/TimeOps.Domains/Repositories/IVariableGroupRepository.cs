using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

/// <summary>Variable groups of a workspace with their scopes (always loaded).</summary>
public interface IVariableGroupRepository : IRepository<VariableGroup>
{
    /// <summary>Tracked; null when missing or in another workspace.</summary>
    Task<VariableGroup?> FindAsync(Guid workspaceId, Guid groupId, CancellationToken ct);

    Task<bool> NameExistsAsync(Guid workspaceId, string name, CancellationToken ct);

    /// <summary>Ordered by name; no tracking.</summary>
    Task<IReadOnlyList<VariableGroup>> ListAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>The groups among <paramref name="groupIds"/> that exist in the workspace; no tracking.</summary>
    Task<IReadOnlyList<VariableGroup>> ListByIdsAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, CancellationToken ct);

    /// <summary>Names of the groups whose scopes name the cluster.</summary>
    Task<IReadOnlyList<string>> ListNamesScopedToClusterAsync(Guid workspaceId, Guid clusterId, CancellationToken ct);

    /// <summary>Names of the groups whose scopes name the environment.</summary>
    Task<IReadOnlyList<string>> ListNamesScopedToEnvironmentAsync(Guid workspaceId, Guid environmentId, CancellationToken ct);
}
