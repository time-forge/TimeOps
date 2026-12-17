using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class UserRepository(AppDbContext db) : IUserRepository
{
    public Task<bool> AnyAsync(CancellationToken ct) => db.Users.AsNoTracking().AnyAsync(ct);

    public Task<bool> IsActiveAsync(Guid userId, CancellationToken ct) =>
        db.Users.AsNoTracking().AnyAsync(u => u.Id == userId && u.LockedAt == null, ct);

    public Task<bool> HasTwoFactorAsync(Guid userId, CancellationToken ct) =>
        db.Users.AsNoTracking().AnyAsync(u => u.Id == userId && u.TwoFactorEnabled, ct);

    public async Task<bool> TryLockAsync(Guid userId, DateTime now, CancellationToken ct)
    {
        var securityStamp = NewStamp();
        var concurrencyStamp = NewStamp();
        return await db.Users.Where(u => u.Id == userId && u.LockedAt == null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(u => u.LockedAt, now)
                .SetProperty(u => u.SecurityStamp, securityStamp)
                .SetProperty(u => u.ConcurrencyStamp, concurrencyStamp), ct) > 0;
    }

    public async Task<bool> TryUnlockAsync(Guid userId, CancellationToken ct)
    {
        var concurrencyStamp = NewStamp();
        return await db.Users.Where(u => u.Id == userId && u.LockedAt != null)
            .ExecuteUpdateAsync(s => s
                .SetProperty(u => u.LockedAt, (DateTime?)null)
                .SetProperty(u => u.ConcurrencyStamp, concurrencyStamp), ct) > 0;
    }

    /// <summary>Roles and tokens go with the user: their foreign keys cascade.</summary>
    public async Task<bool> TryDeleteAsync(Guid userId, CancellationToken ct) =>
        await db.Users.Where(u => u.Id == userId).ExecuteDeleteAsync(ct) > 0;

    private static string NewStamp() => Guid.NewGuid().ToString();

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
