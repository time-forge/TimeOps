using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class DockerHostRepository(AppDbContext db) : Repository<DockerHost>(db), IDockerHostRepository
{
    public Task<DockerHost?> FindAsync(Guid workspaceId, Guid hostId, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(h => h.WorkspaceId == workspaceId && h.Id == hostId, ct);

    public async Task<IReadOnlyList<DockerHost>> ListAsync(Guid workspaceId, CancellationToken ct) =>
        await Set.AsNoTracking().Where(h => h.WorkspaceId == workspaceId).OrderBy(h => h.Name).ThenBy(h => h.Id).ToListAsync(ct);

    public Task<bool> NameExistsAsync(Guid workspaceId, string name, CancellationToken ct) =>
        Set.AnyAsync(h => h.WorkspaceId == workspaceId && h.Name == name, ct);

    public Task<bool> IsServerUsedAsync(Guid workspaceId, Guid serverId, CancellationToken ct) =>
        Set.AnyAsync(h => h.WorkspaceId == workspaceId && h.ServerId == serverId, ct);

    public async Task<bool> TryClaimRouteSyncAsync(Guid hostId, string ownerId, DateTime leaseUntil, DateTime now, CancellationToken ct) =>
        await Set.Where(h => h.Id == hostId && (h.RouteSyncOwner == null || h.RouteSyncLeaseExpiresAt < now))
            .ExecuteUpdateAsync(u => u
                .SetProperty(h => h.RouteSyncOwner, ownerId)
                .SetProperty(h => h.RouteSyncLeaseExpiresAt, leaseUntil), ct) == 1;

    public Task ReleaseRouteSyncAsync(Guid hostId, string ownerId, CancellationToken ct) =>
        Set.Where(h => h.Id == hostId && h.RouteSyncOwner == ownerId)
            .ExecuteUpdateAsync(u => u
                .SetProperty(h => h.RouteSyncOwner, (string?)null)
                .SetProperty(h => h.RouteSyncLeaseExpiresAt, (DateTime?)null), ct);
}
