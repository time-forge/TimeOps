using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class WorkspaceMemberRepository(AppDbContext db) : Repository<WorkspaceMember>(db), IWorkspaceMemberRepository
{
    public async Task<IReadOnlyDictionary<Guid, string>> ListRolesAsync(Guid userId, IReadOnlyCollection<Guid> workspaceIds, CancellationToken ct) =>
        await Set.AsNoTracking().Where(m => m.UserId == userId && workspaceIds.Contains(m.WorkspaceId))
            .ToDictionaryAsync(m => m.WorkspaceId, m => m.Role, ct);

    public async Task<IReadOnlyList<WorkspaceMember>> ListForUserAsync(Guid userId, CancellationToken ct) =>
        await Set.Where(m => m.UserId == userId).ToListAsync(ct);

    public async Task<IReadOnlyList<WorkspaceMember>> ListAllAsync(CancellationToken ct) => await Set.AsNoTracking().ToListAsync(ct);
}
