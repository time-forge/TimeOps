using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class RoleRepository(AppDbContext db) : IRoleRepository
{
    public async Task<IReadOnlyList<Role>> ListAsync(CancellationToken ct) =>
        await db.Roles.AsNoTracking().OrderBy(r => r.NormalizedName).ToListAsync(ct);

    public Task<Role?> FindAsync(Guid roleId, CancellationToken ct) => db.Roles.FirstOrDefaultAsync(r => r.Id == roleId, ct);

    public async Task<IReadOnlyDictionary<Guid, int>> CountUsersAsync(CancellationToken ct)
    {
        var members = await db.Set<WorkspaceMember>().AsNoTracking().GroupBy(m => m.RoleId)
            .Select(g => new { g.Key, Users = g.Select(m => m.UserId).Distinct().Count() }).ToListAsync(ct);
        var installation = await db.UserRoles.AsNoTracking().GroupBy(g => g.RoleId)
            .Select(g => new { g.Key, Users = g.Count() }).ToListAsync(ct);
        // A role is either installation-wide or a workspace role, never both.
        return members.Concat(installation).ToDictionary(x => x.Key, x => x.Users);
    }

    public async Task<IReadOnlyList<Guid>> ListMemberIdsAsync(Guid roleId, CancellationToken ct) =>
        await db.Set<WorkspaceMember>().AsNoTracking().Where(m => m.RoleId == roleId).Select(m => m.UserId).Distinct().ToListAsync(ct);

    public Task<bool> TryAddAsync(Role role, CancellationToken ct)
    {
        db.Roles.Add(role);
        return TrySaveAsync(() => NameTakenAsync(role, ct), ct);
    }

    public Task<bool> TryRenameAsync(Role role, string name, CancellationToken ct)
    {
        role.Rename(name);
        return TrySaveAsync(() => NameTakenAsync(role, ct), ct);
    }

    public Task<bool> TryDeleteAsync(Role role, CancellationToken ct)
    {
        db.Roles.Remove(role);
        // fk_workspace_members_roles_role_id (restrict)
        return TrySaveAsync(() => db.Set<WorkspaceMember>().AnyAsync(m => m.RoleId == role.Id, ct), ct);
    }

    /// <summary>The unique <c>normalized_name</c>.</summary>
    private Task<bool> NameTakenAsync(Role role, CancellationToken ct) =>
        db.Roles.AnyAsync(r => r.NormalizedName == role.NormalizedName && r.Id != role.Id, ct);

    /// <summary>False when <paramref name="refused"/> explains the failed save; any other failure is thrown.</summary>
    private async Task<bool> TrySaveAsync(Func<Task<bool>> refused, CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException error) when (error is not DbUpdateConcurrencyException && !ct.IsCancellationRequested)
        {
            db.ChangeTracker.Clear();
            if (await refused()) return false;
            throw;
        }
    }
}
