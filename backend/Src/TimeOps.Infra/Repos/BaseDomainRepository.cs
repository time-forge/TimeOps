using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class BaseDomainRepository(AppDbContext db) : Repository<BaseDomain>(db), IBaseDomainRepository
{
    public Task<BaseDomain?> FindAsync(Guid workspaceId, Guid id, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(b => b.WorkspaceId == workspaceId && b.Id == id, ct);

    public async Task<IReadOnlyList<BaseDomain>> ListAsync(Guid workspaceId, Guid? dockerHostId, CancellationToken ct) =>
        await Set.AsNoTracking()
            .Where(b => b.WorkspaceId == workspaceId && (dockerHostId == null || b.DockerHostId == dockerHostId))
            .OrderByDescending(b => b.IsDefault).ThenBy(b => b.Name).ThenBy(b => b.Id)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<BaseDomain>> ListForHostTrackedAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct) =>
        await Set.Where(b => b.WorkspaceId == workspaceId && b.DockerHostId == dockerHostId).ToListAsync(ct);

    public Task<BaseDomain?> FindDefaultForHostAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct) =>
        Set.AsNoTracking().Where(b => b.WorkspaceId == workspaceId && b.DockerHostId == dockerHostId && b.IsDefault)
            .OrderBy(b => b.Name).FirstOrDefaultAsync(ct);

    public Task<bool> NameExistsAsync(Guid workspaceId, Guid dockerHostId, string name, CancellationToken ct) =>
        Set.AnyAsync(b => b.WorkspaceId == workspaceId && b.DockerHostId == dockerHostId && b.Name == name, ct);

    public async Task<bool> TrySaveAsync(CancellationToken ct)
    {
        try
        {
            await DbContext.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException error) when (error is not DbUpdateConcurrencyException && !ct.IsCancellationRequested) // unique (target, name)
        {
            DbContext.ChangeTracker.Clear();
            return false;
        }
    }
}
