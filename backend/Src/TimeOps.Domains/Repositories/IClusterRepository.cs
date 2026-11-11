using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

public interface IClusterRepository : IRepository<Cluster>
{
    /// <summary>Tracked, with its nodes; null when missing or in another workspace.</summary>
    Task<Cluster?> FindAsync(Guid workspaceId, Guid clusterId, CancellationToken ct);

    /// <summary>All clusters of the workspace with their nodes, by name.</summary>
    Task<IReadOnlyList<Cluster>> ListAsync(Guid workspaceId, CancellationToken ct);

    Task<bool> NameExistsAsync(Guid workspaceId, string name, Guid? exceptClusterId, CancellationToken ct);

    /// <summary>The server is a node of some cluster (it cannot be deleted then).</summary>
    Task<bool> IsServerInClusterAsync(Guid workspaceId, Guid serverId, CancellationToken ct);

    Task<bool> HasAppsAsync(Guid workspaceId, Guid clusterId, CancellationToken ct);

    Task<int> CountAppsAsync(Guid workspaceId, Guid clusterId, CancellationToken ct);
}
