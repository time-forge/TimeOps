using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class SecretGroupRepository(AppDbContext db) : Repository<SecretGroup>(db), ISecretGroupRepository
{
    private DbSet<SecretGroupScope> Scopes => DbContext.Set<SecretGroupScope>();

    public Task<SecretGroup?> FindAsync(Guid workspaceId, Guid groupId, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(g => g.WorkspaceId == workspaceId && g.Id == groupId, ct);

    public Task<bool> NameExistsAsync(Guid workspaceId, string name, CancellationToken ct) =>
        Set.AnyAsync(g => g.WorkspaceId == workspaceId && g.Name == name, ct);

    public async Task<IReadOnlyList<SecretGroup>> ListAsync(Guid workspaceId, CancellationToken ct) =>
        await Set.AsNoTracking().Where(g => g.WorkspaceId == workspaceId).OrderBy(g => g.Name).ToListAsync(ct);

    public async Task<IReadOnlyList<SecretGroup>> ListByIdsAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, CancellationToken ct) =>
        groupIds.Count == 0
            ? []
            : await Set.AsNoTracking().Where(g => g.WorkspaceId == workspaceId && groupIds.Contains(g.Id)).ToListAsync(ct);

    public async Task<IReadOnlyList<string>> ListNamesScopedToClusterAsync(Guid workspaceId, Guid clusterId, CancellationToken ct) =>
        await Set.AsNoTracking()
            .Where(g => g.WorkspaceId == workspaceId && Scopes.Any(s => s.WorkspaceId == workspaceId && s.GroupId == g.Id && s.ClusterId == clusterId))
            .OrderBy(g => g.Name).Select(g => g.Name).ToListAsync(ct);

    public async Task<IReadOnlyList<string>> ListNamesScopedToEnvironmentAsync(Guid workspaceId, Guid environmentId, CancellationToken ct) =>
        await Set.AsNoTracking()
            .Where(g => g.WorkspaceId == workspaceId
                        && Scopes.Any(s => s.WorkspaceId == workspaceId && s.GroupId == g.Id && s.EnvironmentId == environmentId))
            .OrderBy(g => g.Name).Select(g => g.Name).ToListAsync(ct);
}
