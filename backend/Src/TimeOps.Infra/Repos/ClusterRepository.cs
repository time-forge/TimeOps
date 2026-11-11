using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class ClusterRepository(AppDbContext db) : Repository<Cluster>(db), IClusterRepository
{
    private DbSet<ClusterNode> Nodes => DbContext.Set<ClusterNode>();

    public Task<Cluster?> FindAsync(Guid workspaceId, Guid clusterId, CancellationToken ct) =>
        Set.Include(c => c.Nodes).FirstOrDefaultAsync(c => c.WorkspaceId == workspaceId && c.Id == clusterId, ct);

    public async Task<IReadOnlyList<Cluster>> ListAsync(Guid workspaceId, CancellationToken ct) =>
        await Set.AsNoTracking().Include(c => c.Nodes).Where(c => c.WorkspaceId == workspaceId)
            .OrderBy(c => c.Name).ThenBy(c => c.Id).ToListAsync(ct);

    public Task<bool> NameExistsAsync(Guid workspaceId, string name, Guid? exceptClusterId, CancellationToken ct) =>
        Set.AnyAsync(c => c.WorkspaceId == workspaceId && c.Name == name && c.Id != exceptClusterId, ct);

    public Task<bool> IsServerInClusterAsync(Guid workspaceId, Guid serverId, CancellationToken ct) =>
        Nodes.AnyAsync(n => n.WorkspaceId == workspaceId && n.ServerId == serverId, ct);

    public Task<bool> HasAppsAsync(Guid workspaceId, Guid clusterId, CancellationToken ct) =>
        DbContext.Set<App>().AnyAsync(a => a.WorkspaceId == workspaceId && a.ClusterId == clusterId, ct);

    public Task<int> CountAppsAsync(Guid workspaceId, Guid clusterId, CancellationToken ct) =>
        DbContext.Set<App>().CountAsync(a => a.WorkspaceId == workspaceId && a.ClusterId == clusterId, ct);
}
