using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

public interface IDockerHostRepository : IRepository<DockerHost>
{
    /// <summary>Tracked; null when missing or in another workspace.</summary>
    Task<DockerHost?> FindAsync(Guid workspaceId, Guid hostId, CancellationToken ct);

    /// <summary>By name, then id; no tracking.</summary>
    Task<IReadOnlyList<DockerHost>> ListAsync(Guid workspaceId, CancellationToken ct);

    Task<bool> NameExistsAsync(Guid workspaceId, string name, CancellationToken ct);

    /// <summary>A Docker host is built on the server (one per server; server delete check).</summary>
    Task<bool> IsServerUsedAsync(Guid workspaceId, Guid serverId, CancellationToken ct);
}
