using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

/// <summary>
/// Every state change is one <c>ExecuteUpdate</c> whose WHERE checks the expected status (and the claim token), so the
/// database decides between two workers; nothing is decided in process memory (`.claude/rules/jobs.md` "Coordination").
/// </summary>
public sealed class OutboxMessageRepository(AppDbContext db) : Repository<OutboxMessage>(db), IOutboxMessageRepository
{
    public Task<bool> HasOpenAsync(Guid workspaceId, string type, Guid aggregateId, CancellationToken ct) =>
        Set.AnyAsync(m => m.WorkspaceId == workspaceId && m.Type == type && m.AggregateId == aggregateId
                          && (m.Status == OutboxStatus.Pending || m.Status == OutboxStatus.Processing), ct);

    public async Task<IReadOnlyList<OutboxGroup>> ListDueAsync(DateTime now, int take, CancellationToken ct) =>
        (await Due(now)
            .GroupBy(m => new { m.WorkspaceId, m.Type, m.AggregateId })
            .Select(g => new { g.Key.WorkspaceId, g.Key.Type, g.Key.AggregateId, First = g.Min(m => m.OccurredAt) })
            .OrderBy(g => g.First).Take(take)
            .ToListAsync(ct))
        .Select(g => new OutboxGroup(g.WorkspaceId, g.Type, g.AggregateId)).ToList();

    public Task<int> TryClaimAsync(OutboxGroup group, string token, DateTime now, DateTime lockedUntil, CancellationToken ct) =>
        Due(now).Where(m => m.Type == group.Type && m.AggregateId == group.AggregateId)
            .ExecuteUpdateAsync(u => u
                .SetProperty(m => m.Status, OutboxStatus.Processing)
                .SetProperty(m => m.LockedBy, token)
                .SetProperty(m => m.LockedUntil, lockedUntil)
                .SetProperty(m => m.Attempts, m => m.Attempts + 1), ct);

    public async Task<int> GetAttemptAsync(string token, CancellationToken ct) =>
        await Claimed(token).MaxAsync(m => (int?)m.Attempts, ct) ?? 0;

    public async Task<bool> RenewAsync(string token, DateTime lockedUntil, CancellationToken ct) =>
        await Claimed(token).ExecuteUpdateAsync(u => u.SetProperty(m => m.LockedUntil, lockedUntil), ct) > 0;

    public Task CompleteAsync(string token, DateTime now, CancellationToken ct) =>
        Claimed(token).ExecuteUpdateAsync(u => u
            .SetProperty(m => m.Status, OutboxStatus.Processed)
            .SetProperty(m => m.ProcessedAt, now)
            .SetProperty(m => m.LockedBy, (string?)null)
            .SetProperty(m => m.LockedUntil, (DateTime?)null), ct);

    public async Task ReleaseAsync(string token, DateTime nextAttemptAt, string? error, int maxAttempts, bool countAttempt, CancellationToken ct)
    {
        var trimmed = error is null ? null : OutboxMessage.Trim(error);
        if (!countAttempt)
        {
            await Claimed(token).ExecuteUpdateAsync(u => u
                .SetProperty(m => m.Status, OutboxStatus.Pending)
                .SetProperty(m => m.Attempts, m => m.Attempts - 1)
                .SetProperty(m => m.NextAttemptAt, nextAttemptAt)
                .SetProperty(m => m.Error, trimmed)
                .SetProperty(m => m.LockedBy, (string?)null)
                .SetProperty(m => m.LockedUntil, (DateTime?)null), ct);
            return;
        }
        await Claimed(token).ExecuteUpdateAsync(u => u
            .SetProperty(m => m.Status, m => m.Attempts >= maxAttempts ? OutboxStatus.Failed : OutboxStatus.Pending)
            .SetProperty(m => m.NextAttemptAt, nextAttemptAt)
            .SetProperty(m => m.Error, trimmed)
            .SetProperty(m => m.LockedBy, (string?)null)
            .SetProperty(m => m.LockedUntil, (DateTime?)null), ct);
    }

    public Task<int> ReleaseExpiredAsync(DateTime now, string error, CancellationToken ct) =>
        Set.Where(m => m.Status == OutboxStatus.Processing && m.LockedUntil < now)
            .ExecuteUpdateAsync(u => u
                .SetProperty(m => m.Status, OutboxStatus.Pending)
                .SetProperty(m => m.NextAttemptAt, now)
                .SetProperty(m => m.Error, OutboxMessage.Trim(error))
                .SetProperty(m => m.LockedBy, (string?)null)
                .SetProperty(m => m.LockedUntil, (DateTime?)null), ct);

    public Task FailGroupAsync(OutboxGroup group, string error, DateTime now, CancellationToken ct) =>
        Due(now).Where(m => m.Type == group.Type && m.AggregateId == group.AggregateId)
            .ExecuteUpdateAsync(u => u
                .SetProperty(m => m.Status, OutboxStatus.Failed)
                .SetProperty(m => m.Error, OutboxMessage.Trim(error)), ct);

    public Task<int> FailExhaustedAsync(OutboxGroup group, int maxAttempts, string error, DateTime now, CancellationToken ct) =>
        Due(now).Where(m => m.Type == group.Type && m.AggregateId == group.AggregateId && m.Attempts >= maxAttempts)
            .ExecuteUpdateAsync(u => u
                .SetProperty(m => m.Status, OutboxStatus.Failed)
                .SetProperty(m => m.Error, m => m.Error ?? OutboxMessage.Trim(error)), ct);

    public Task<int> DeleteProcessedAsync(DateTime before, CancellationToken ct) =>
        Set.Where(m => m.Status == OutboxStatus.Processed && m.ProcessedAt < before).ExecuteDeleteAsync(ct);

    /// <summary>
    /// Pending and due, in a group no worker holds a live claim on. Best effort across processes: the NOT EXISTS is not
    /// atomic with a concurrent claim of other rows of the group, so handlers needing exclusivity take a lease of their own.
    /// </summary>
    private IQueryable<OutboxMessage> Due(DateTime now) =>
        Set.Where(m => m.Status == OutboxStatus.Pending && m.NextAttemptAt <= now
                       && !Set.Any(o => o.Type == m.Type && o.AggregateId == m.AggregateId
                                        && o.Status == OutboxStatus.Processing && o.LockedUntil >= now));

    private IQueryable<OutboxMessage> Claimed(string token) =>
        Set.Where(m => m.Status == OutboxStatus.Processing && m.LockedBy == token);
}
