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

    // Route sync worker (by host id after a listing that carried the workspace id; documented exception):

    /// <summary>Compare-and-swap: takes the host's route sync lease when it is free or expired.</summary>
    Task<bool> TryClaimRouteSyncAsync(Guid hostId, string ownerId, DateTime leaseUntil, DateTime now, CancellationToken ct);

    /// <summary>Frees the lease if <paramref name="ownerId"/> still holds it.</summary>
    Task ReleaseRouteSyncAsync(Guid hostId, string ownerId, CancellationToken ct);
}
