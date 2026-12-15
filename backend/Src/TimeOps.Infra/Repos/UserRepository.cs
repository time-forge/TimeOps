using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class UserRepository(AppDbContext db) : IUserRepository
{
    public Task<bool> AnyAsync(CancellationToken ct) => db.Users.AsNoTracking().AnyAsync(ct);

    public async Task<IReadOnlyList<User>> ListAsync(CancellationToken ct) =>
        await db.Users.AsNoTracking().OrderBy(u => u.NormalizedEmail).ToListAsync(ct);

    public async Task<IReadOnlySet<Guid>> ListIdsWithRoleAsync(string role, CancellationToken ct) =>
        await db.UserRoles.AsNoTracking().Where(g => db.Roles.Any(r => r.Id == g.RoleId && r.Name == role))
            .Select(g => g.UserId).ToHashSetAsync(ct);

    public async Task AddToRoleAsync(Guid userId, string role, CancellationToken ct)
    {
        var roleId = await db.Roles.Where(r => r.Name == role).Select(r => r.Id).SingleAsync(ct);
        db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = userId, RoleId = roleId });
    }

    public async Task RemoveFromRoleAsync(Guid userId, string role, CancellationToken ct) =>
        db.UserRoles.RemoveRange(await db.UserRoles
            .Where(g => g.UserId == userId && db.Roles.Any(r => r.Id == g.RoleId && r.Name == role)).ToListAsync(ct));

    public Task<bool> HasRoleAsync(Guid userId, string role, CancellationToken ct) =>
        db.UserRoles.AsNoTracking().AnyAsync(g => g.UserId == userId && db.Roles.Any(r => r.Id == g.RoleId && r.Name == role), ct);

    public async Task<IReadOnlyDictionary<Guid, string?>> ListEmailsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct) =>
        await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Email, ct);
}
