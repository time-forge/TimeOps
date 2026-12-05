using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class AppHealthRepository(AppDbContext db) : Repository<AppHealthRecord>(db), IAppHealthRepository
{
    public Task<AppHealthRecord?> FindAsync(Guid workspaceId, AppHealthKind kind, Guid appId, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(h => h.WorkspaceId == workspaceId && h.Kind == kind && h.AppId == appId, ct);

    public async Task<IReadOnlyList<AppHealthRecord>> ListAsync(Guid workspaceId, AppHealthKind? kind, IReadOnlyCollection<Guid>? appIds,
        CancellationToken ct)
    {
        var query = Set.AsNoTracking().Where(h => h.WorkspaceId == workspaceId);
        if (kind is { } k) query = query.Where(h => h.Kind == k);
        if (appIds is { Count: > 0 }) query = query.Where(h => appIds.Contains(h.AppId));
        return await query.OrderBy(h => h.AppId).ThenBy(h => h.Kind).ToListAsync(ct);
    }

    public async Task<bool> TryAddAsync(AppHealthRecord record, CancellationToken ct)
    {
        await Set.AddAsync(record, ct);
        try
        {
            await DbContext.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException) // unique (workspace_id, kind, app_id): another check added it first
        {
            DbContext.Entry(record).State = EntityState.Detached;
            return false;
        }
    }

    public Task DeleteAsync(Guid workspaceId, AppHealthKind kind, Guid appId, CancellationToken ct) =>
        Set.Where(h => h.WorkspaceId == workspaceId && h.Kind == kind && h.AppId == appId).ExecuteDeleteAsync(ct);

    public async Task<IReadOnlyList<(Guid Id, Guid WorkspaceId, Guid AppId)>> ListKeysAsync(AppHealthKind kind, CancellationToken ct) =>
        (await Set.AsNoTracking().Where(h => h.Kind == kind).Select(h => new { h.Id, h.WorkspaceId, h.AppId }).ToListAsync(ct))
        .Select(h => (h.Id, h.WorkspaceId, h.AppId)).ToList();

    public Task DeleteByIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken ct) =>
        ids.Count == 0 ? Task.CompletedTask : Set.Where(h => ids.Contains(h.Id)).ExecuteDeleteAsync(ct);
}
