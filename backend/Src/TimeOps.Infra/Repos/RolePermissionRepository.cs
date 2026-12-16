using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class RolePermissionRepository(AppDbContext db) : IRolePermissionRepository
{
    public async Task<IReadOnlySet<string>> ListAsync(Guid roleId, CancellationToken ct) =>
        await db.Set<RolePermission>().AsNoTracking().Where(p => p.RoleId == roleId).Select(p => p.Permission).ToHashSetAsync(ct);

    public async Task<bool> TryChangeAsync(Guid roleId, IReadOnlyCollection<string> granted, IReadOnlyCollection<string> removed, CancellationToken ct)
    {
        var rows = await db.Set<RolePermission>().Where(p => p.RoleId == roleId && removed.Contains(p.Permission)).ToListAsync(ct);
        if (rows.Count != removed.Count) return false;
        db.RemoveRange(rows);
        db.AddRange(granted.Select(p => new RolePermission(roleId, p)));
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException) when (!ct.IsCancellationRequested) // PK (granted meanwhile) or 0 rows deleted (removed meanwhile)
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }
}
