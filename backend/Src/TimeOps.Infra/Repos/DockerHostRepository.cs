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
}
