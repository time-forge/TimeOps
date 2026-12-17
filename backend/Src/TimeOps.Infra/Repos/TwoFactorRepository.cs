using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class TwoFactorRepository(AppDbContext db) : ITwoFactorRepository
{
    private DbSet<UserTwoFactor> Keys => db.Set<UserTwoFactor>();

    private DbSet<UserRecoveryCode> Codes => db.Set<UserRecoveryCode>();

    public Task<UserTwoFactor?> FindAsync(Guid userId, CancellationToken ct) =>
        Keys.FirstOrDefaultAsync(t => t.UserId == userId, ct);

    public async Task AddAsync(UserTwoFactor twoFactor, CancellationToken ct) => await Keys.AddAsync(twoFactor, ct);

    public async Task<bool> TryUseStepAsync(Guid userId, long step, CancellationToken ct) =>
        await Keys.Where(t => t.UserId == userId && (t.LastUsedStep == null || t.LastUsedStep < step))
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.LastUsedStep, step), ct) > 0;

    public async Task<bool> TryUseRecoveryCodeAsync(Guid userId, string codeHash, DateTime now, CancellationToken ct) =>
        await Codes.Where(c => c.UserId == userId && c.CodeHash == codeHash && c.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.UsedAt, now), ct) > 0;

    public Task<int> CountUnusedRecoveryCodesAsync(Guid userId, CancellationToken ct) =>
        Codes.AsNoTracking().CountAsync(c => c.UserId == userId && c.UsedAt == null, ct);

    public async Task ReplaceRecoveryCodesAsync(Guid userId, IReadOnlyCollection<string> codeHashes, CancellationToken ct)
    {
        Codes.RemoveRange(await Codes.Where(c => c.UserId == userId).ToListAsync(ct));
        await Codes.AddRangeAsync(codeHashes.Select(hash => new UserRecoveryCode(userId, hash)), ct);
    }

    public async Task RemoveAsync(Guid userId, CancellationToken ct)
    {
        Keys.RemoveRange(await Keys.Where(t => t.UserId == userId).ToListAsync(ct));
        Codes.RemoveRange(await Codes.Where(c => c.UserId == userId).ToListAsync(ct));
    }

    public Task SaveChangesAsync(CancellationToken ct) => db.SaveChangesAsync(ct);
}
