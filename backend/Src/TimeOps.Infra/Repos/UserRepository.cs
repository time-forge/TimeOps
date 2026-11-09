using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class UserRepository(AppDbContext db) : IUserRepository
{
    public Task<bool> AnyAsync(CancellationToken ct) => db.Users.AsNoTracking().AnyAsync(ct);
}
