using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class SettingRepository(AppDbContext db) : Repository<Setting>(db), ISettingRepository
{
    public Task<Setting?> FindAsync(Guid? workspaceId, string key, CancellationToken ct) =>
        workspaceId is { } id
            ? Set.FirstOrDefaultAsync(s => s.WorkspaceId == id && s.Key == key, ct)
            : Set.FirstOrDefaultAsync(s => s.WorkspaceId == null && s.Key == key, ct);

    public async Task<bool> TrySaveAsync(CancellationToken ct)
    {
        try
        {
            await DbContext.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException error) when (error is not DbUpdateConcurrencyException && !ct.IsCancellationRequested) // unique key
        {
            DbContext.ChangeTracker.Clear();
            return false;
        }
    }
}
