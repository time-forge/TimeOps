using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class RolePermissionRepository(AppDbContext db) : IRolePermissionRepository
{
    public async Task<IReadOnlySet<string>> ListAsync(Guid roleId, CancellationToken ct) =>
        await db.Set<RolePermission>().AsNoTracking().Where(p => p.RoleId == roleId).Select(p => p.Permission).ToHashSetAsync(ct);
}
