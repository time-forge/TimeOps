using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class ApiTokenRepository(AppDbContext db) : Repository<ApiToken>(db), IApiTokenRepository
{
    public Task<ApiToken?> FindByHashAsync(string tokenHash, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(t => t.TokenHash == tokenHash, ct);

    public Task<ApiToken?> FindAsync(Guid tokenId, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(t => t.Id == tokenId, ct);

    public Task<ApiToken?> FindForUserAsync(Guid userId, Guid tokenId, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(t => t.UserId == userId && t.Id == tokenId, ct);

    public async Task<IReadOnlyList<ApiToken>> ListForUserAsync(Guid userId, CancellationToken ct) =>
        await Set.AsNoTracking().Where(t => t.UserId == userId).OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id).ToListAsync(ct);

    public async Task<IReadOnlyList<ApiToken>> ListAllAsync(CancellationToken ct) =>
        await Set.AsNoTracking().OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id).ToListAsync(ct);

    public async Task<IReadOnlyList<ApiToken>> ListUnrevokedForUserAsync(Guid userId, CancellationToken ct) =>
        await Set.Where(t => t.UserId == userId && t.RevokedAt == null).ToListAsync(ct);

    public Task<int> CountActiveForUserAsync(Guid userId, DateTime now, CancellationToken ct) =>
        Set.AsNoTracking().CountAsync(t => t.UserId == userId && t.RevokedAt == null && t.ExpiresAt > now, ct);

    public Task<bool> NameExistsAsync(Guid userId, string name, DateTime now, CancellationToken ct)
    {
        var trimmed = name.Trim(); // stored trimmed by the entity
        return Set.AsNoTracking().AnyAsync(t => t.UserId == userId && t.Name == trimmed && t.RevokedAt == null && t.ExpiresAt > now, ct);
    }
}
