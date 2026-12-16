using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class WorkspaceMemberRepository(AppDbContext db) : Repository<WorkspaceMember>(db), IWorkspaceMemberRepository
{
    public async Task<IReadOnlyDictionary<Guid, Role>> ListRolesAsync(Guid userId, IReadOnlyCollection<Guid> workspaceIds, CancellationToken ct) =>
        await Set.AsNoTracking().Where(m => m.UserId == userId && workspaceIds.Contains(m.WorkspaceId))
            .Join(DbContext.Set<Role>(), m => m.RoleId, r => r.Id, (m, r) => new { m.WorkspaceId, Role = r })
            .ToDictionaryAsync(x => x.WorkspaceId, x => x.Role, ct);

    public async Task<IReadOnlyList<WorkspaceMember>> ListForUserAsync(Guid userId, CancellationToken ct) =>
        await Set.Where(m => m.UserId == userId).ToListAsync(ct);

    public async Task<IReadOnlyList<WorkspaceMember>> ListAllAsync(CancellationToken ct) => await Set.AsNoTracking().ToListAsync(ct);
}
