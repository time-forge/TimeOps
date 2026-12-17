using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class SecurityRuleRepository(AppDbContext db) : Repository<SecurityRule>(db), ISecurityRuleRepository
{
    public async Task<IReadOnlyList<SecurityRule>> ListAsync(CancellationToken ct) =>
        await Set.AsNoTracking().OrderBy(r => r.Position).ThenBy(r => r.Id).ToListAsync(ct);

    public async Task<IReadOnlyList<SecurityRule>> ListEnabledUserRulesAsync(CancellationToken ct) =>
        await Set.Where(r => r.SystemKey == null && r.Enabled).OrderBy(r => r.Position).ThenBy(r => r.Id).ToListAsync(ct);

    public Task<SecurityRule?> FindAsync(Guid ruleId, CancellationToken ct) => Set.FirstOrDefaultAsync(r => r.Id == ruleId, ct);

    public Task<bool> SystemKeyExistsAsync(string systemKey, CancellationToken ct) => Set.AnyAsync(r => r.SystemKey == systemKey, ct);

    /// <summary>The last guard: a system rule stays, whoever calls.</summary>
    public override void Delete(SecurityRule entity)
    {
        if (entity.IsSystem) throw new InvalidOperationException($"System rule '{entity.SystemKey}' cannot be deleted.");
        base.Delete(entity);
    }

    public async Task<bool> TrySaveAsync(SecurityRule rule, CancellationToken ct)
    {
        try
        {
            await DbContext.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException error) when (error is not DbUpdateConcurrencyException && !ct.IsCancellationRequested)
        {
            DbContext.ChangeTracker.Clear();
            // Only the unique indexes explain it; anything else is a real failure.
            if (await Set.AnyAsync(r => r.Id != rule.Id && (r.NormalizedName == rule.NormalizedName
                    || (rule.SystemKey != null && r.SystemKey == rule.SystemKey)), ct)) return false;
            throw;
        }
    }
}
