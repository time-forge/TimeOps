using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class EnvironmentRepository(AppDbContext db) : Repository<AppEnvironment>(db), IEnvironmentRepository
{
    public Task<AppEnvironment?> FindAsync(Guid workspaceId, Guid environmentId, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(e => e.WorkspaceId == workspaceId && e.Id == environmentId, ct);

    public async Task<IReadOnlyList<AppEnvironment>> ListTrackedAsync(Guid workspaceId, CancellationToken ct) =>
        await Set.Where(e => e.WorkspaceId == workspaceId).OrderBy(e => e.SortOrder).ThenBy(e => e.Id).ToListAsync(ct);

    public async Task<IReadOnlyList<AppEnvironment>> ListAsync(Guid workspaceId, CancellationToken ct) =>
        await Set.AsNoTracking().Where(e => e.WorkspaceId == workspaceId).OrderBy(e => e.SortOrder).ThenBy(e => e.Id).ToListAsync(ct);

    public Task<bool> NameExistsAsync(Guid workspaceId, string normalizedName, Guid? exceptEnvironmentId, CancellationToken ct) =>
        Set.AnyAsync(e => e.WorkspaceId == workspaceId && e.NormalizedName == normalizedName && e.Id != exceptEnvironmentId, ct);

    public Task<int> CountAsync(Guid workspaceId, CancellationToken ct) => Set.CountAsync(e => e.WorkspaceId == workspaceId, ct);

    public async Task<int> MaxSortOrderAsync(Guid workspaceId, CancellationToken ct) =>
        await Set.Where(e => e.WorkspaceId == workspaceId).Select(e => (int?)e.SortOrder).MaxAsync(ct) ?? -1;
}
