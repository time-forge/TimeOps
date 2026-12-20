using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class WorkspaceVariableRepository(AppDbContext db) : Repository<WorkspaceVariable>(db), IWorkspaceVariableRepository
{
    public Task<WorkspaceVariable?> FindAsync(Guid workspaceId, Guid variableId, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(v => v.WorkspaceId == workspaceId && v.Id == variableId, ct);

    public Task<WorkspaceVariable?> FindByNameAsync(Guid workspaceId, Guid groupId, string name, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(v => v.WorkspaceId == workspaceId && v.GroupId == groupId && v.Name == name, ct);

    public async Task<IReadOnlyList<WorkspaceVariable>> ListAsync(Guid workspaceId, CancellationToken ct) =>
        await Set.AsNoTracking().Where(v => v.WorkspaceId == workspaceId).OrderBy(v => v.Name).ThenBy(v => v.GroupId).ThenBy(v => v.Id).ToListAsync(ct);

    public async Task<IReadOnlyList<WorkspaceVariable>> ListInGroupsAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds,
        IReadOnlyCollection<string> names, CancellationToken ct) =>
        names.Count == 0 || groupIds.Count == 0
            ? []
            : await Set.AsNoTracking()
                .Where(v => v.WorkspaceId == workspaceId && groupIds.Contains(v.GroupId) && names.Contains(v.Name)).ToListAsync(ct);

    public async Task<IReadOnlyList<WorkspaceVariable>> ListByGroupsAsync(Guid workspaceId, IReadOnlyCollection<Guid> groupIds, CancellationToken ct) =>
        groupIds.Count == 0
            ? []
            : await Set.AsNoTracking().Where(v => v.WorkspaceId == workspaceId && groupIds.Contains(v.GroupId))
                .OrderBy(v => v.Name).ThenBy(v => v.GroupId).ThenBy(v => v.Id).ToListAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, int>> CountByGroupAsync(Guid workspaceId, CancellationToken ct) =>
        await Set.AsNoTracking().Where(v => v.WorkspaceId == workspaceId).GroupBy(v => v.GroupId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);
}
