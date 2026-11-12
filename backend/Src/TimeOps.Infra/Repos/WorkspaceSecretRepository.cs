using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class WorkspaceSecretRepository(AppDbContext db) : Repository<WorkspaceSecret>(db), IWorkspaceSecretRepository
{
    private DbSet<SecretApplyItem> Items => DbContext.Set<SecretApplyItem>();

    public Task<WorkspaceSecret?> FindAsync(Guid workspaceId, Guid secretId, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(s => s.WorkspaceId == workspaceId && s.Id == secretId, ct);

    public Task<WorkspaceSecret?> FindByNameAsync(Guid workspaceId, Guid groupId, string name, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(s => s.WorkspaceId == workspaceId && s.GroupId == groupId && s.Name == name, ct);

    public async Task<IReadOnlyList<WorkspaceSecret>> ListAsync(Guid workspaceId, CancellationToken ct) =>
        await Set.AsNoTracking().Where(s => s.WorkspaceId == workspaceId).OrderBy(s => s.Name).ThenBy(s => s.GroupId).ThenBy(s => s.Id).ToListAsync(ct);

    public async Task<IReadOnlyList<WorkspaceSecret>> ListInGroupsAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds,
        IReadOnlyCollection<string> names, CancellationToken ct) =>
        names.Count == 0 || groupIds.Count == 0
            ? []
            : await Set.AsNoTracking()
                .Where(s => s.WorkspaceId == workspaceId && groupIds.Contains(s.GroupId) && names.Contains(s.Name)).ToListAsync(ct);

    public async Task<IReadOnlyList<WorkspaceSecret>> ListByGroupsAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, CancellationToken ct) =>
        groupIds.Count == 0
            ? []
            : await Set.AsNoTracking().Where(s => s.WorkspaceId == workspaceId && groupIds.Contains(s.GroupId))
                .OrderBy(s => s.Name).ThenBy(s => s.GroupId).ThenBy(s => s.Id).ToListAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, int>> CountByGroupAsync(Guid workspaceId, CancellationToken ct) =>
        await Set.AsNoTracking().Where(s => s.WorkspaceId == workspaceId).GroupBy(s => s.GroupId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);

    public void AddApplyItem(SecretApplyItem item) => Items.Add(item);

    public Task<SecretApplyItem?> FindApplyItemAsync(Guid workspaceId, Guid itemId, CancellationToken ct) =>
        Items.FirstOrDefaultAsync(i => i.WorkspaceId == workspaceId && i.Id == itemId, ct);

    public async Task<IReadOnlyList<Guid>> ListPendingApplyClusterIdsAsync(CancellationToken ct) =>
        await Items.AsNoTracking().Where(i => i.Status == SecretApplyStatus.Pending).Select(i => i.ClusterId).Distinct().ToListAsync(ct);

    public Task<SecretApplyItem?> FindNextPendingApplyItemAsync(Guid clusterId, CancellationToken ct) =>
        Items.Where(i => i.Status == SecretApplyStatus.Pending && i.ClusterId == clusterId)
            .OrderBy(i => i.CreatedAt).ThenBy(i => i.Order).ThenBy(i => i.Id).FirstOrDefaultAsync(ct);
}
