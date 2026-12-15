using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class UserRepository(AppDbContext db) : IUserRepository
{
    public Task<bool> AnyAsync(CancellationToken ct) => db.Users.AsNoTracking().AnyAsync(ct);

    public Task<bool> HasRoleAsync(Guid userId, string role, CancellationToken ct) =>
        db.UserRoles.AsNoTracking().AnyAsync(g => g.UserId == userId && db.Roles.Any(r => r.Id == g.RoleId && r.Name == role), ct);

    public async Task<IReadOnlyDictionary<Guid, string?>> ListEmailsAsync(IReadOnlyCollection<Guid> userIds, CancellationToken ct) =>
        await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Email, ct);
}
