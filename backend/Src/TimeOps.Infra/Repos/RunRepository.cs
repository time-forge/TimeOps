using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Queries;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class RunRepository(AppDbContext db) : Repository<ProvisionRun>(db), IRunRepository
{
    /// <summary>Recorded on runs (and their open step) whose owner stopped renewing the lease.</summary>
    public const string InterruptedMessage = "The process running this stopped (lease expired). Check the server, then start the run again.";

    private DbSet<ProvisionRunStep> Steps => DbContext.Set<ProvisionRunStep>();
    private DbSet<ProvisionRunLog> Logs => DbContext.Set<ProvisionRunLog>();

    public Task<ProvisionRun?> FindAsync(Guid workspaceId, Guid runId, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(r => r.WorkspaceId == workspaceId && r.Id == runId, ct);

    public async Task<(IReadOnlyList<ProvisionRun> Items, int Total)> ListAsync(Guid workspaceId, RunFilter filter, int skip, int take,
        CancellationToken ct)
    {
        var query = Set.AsNoTracking().Where(r => r.WorkspaceId == workspaceId);
        if (filter.Status is { } status) query = query.Where(r => r.Status == status);
        if (filter.CheckMode is { } checkMode) query = query.Where(r => r.CheckMode == checkMode);
        // A free-text filter, not a lookup: lower() on both providers (ASCII-only on SQLite) is enough.
        if (filter.Search is { } search)
            query = query.Where(r => r.Profile.ToLower().Contains(search) || r.ServerName.ToLower().Contains(search));
        var total = await query.CountAsync(ct);
        var items = await query.OrderByProperty(filter.SortBy ?? nameof(ProvisionRun.QueuedAt), filter.Descending).ThenBy(r => r.Id).Skip(skip).Take(take).ToListAsync(ct);
        return (items, total);
    }

    public Task<bool> HasActiveRunAsync(Guid workspaceId, Guid serverId, CancellationToken ct) =>
        Set.AnyAsync(r => r.WorkspaceId == workspaceId && r.ServerId == serverId
                          && (r.Status == RunStatus.Queued || r.Status == RunStatus.Running), ct);

    public Task<bool> HasActiveRunOnServersAsync(Guid workspaceId, IReadOnlyCollection<Guid> serverIds, CancellationToken ct) =>
        Set.AnyAsync(r => r.WorkspaceId == workspaceId && serverIds.Contains(r.ServerId)
                          && (r.Status == RunStatus.Queued || r.Status == RunStatus.Running), ct);

    public async Task<bool> TryAddAsync(ProvisionRun run, CancellationToken ct)
    {
        await Set.AddAsync(run, ct);
        try
        {
            await DbContext.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException) // ux_provision_runs_active_server: another active run of this server
        {
            DbContext.ChangeTracker.Clear();
            return false;
        }
    }

    public async Task<IReadOnlyList<ProvisionRunStep>> ListStepsAsync(Guid workspaceId, Guid runId, CancellationToken ct) =>
        await Steps.AsNoTracking().Where(s => s.WorkspaceId == workspaceId && s.RunId == runId)
            .OrderBy(s => s.Sequence).ToListAsync(ct);

    public async Task<IReadOnlyList<ProvisionRunLog>> ListLogsAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct) =>
        await Logs.AsNoTracking().Where(l => l.WorkspaceId == workspaceId && l.RunId == runId && l.SeqTo > afterSeq)
            .OrderBy(l => l.SeqFrom).ToListAsync(ct);

    public async ValueTask AddStepAsync(ProvisionRunStep step, CancellationToken ct) => await Steps.AddAsync(step, ct);

    public async ValueTask AddLogAsync(ProvisionRunLog chunk, CancellationToken ct) => await Logs.AddAsync(chunk, ct);

    public async Task<IReadOnlyList<Guid>> ListQueuedIdsAsync(CancellationToken ct) =>
        await Set.AsNoTracking().Where(r => r.Status == RunStatus.Queued).OrderBy(r => r.QueuedAt).Select(r => r.Id).ToListAsync(ct);

    public async Task<int> InterruptExpiredAsync(DateTime now, CancellationToken ct)
    {
        var expired = await Set.AsNoTracking().Where(r => r.Status == RunStatus.Running && r.LeaseExpiresAt < now)
            .Select(r => r.Id).ToListAsync(ct);
        if (expired.Count == 0) return 0;

        // One transaction: a reader never sees the run interrupted while its open step still shows running. Through the
        // execution strategy (Postgres retries on failure); both updates are filtered, so a retry repeats them safely.
        var strategy = DbContext.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await DbContext.Database.BeginTransactionAsync(ct);
            var interrupted = await Set.Where(r => expired.Contains(r.Id) && r.Status == RunStatus.Running && r.LeaseExpiresAt < now)
                .ExecuteUpdateAsync(u => u
                    .SetProperty(r => r.Status, RunStatus.Interrupted)
                    .SetProperty(r => r.ErrorMessage, InterruptedMessage)
                    .SetProperty(r => r.FinishedAt, now)
                    .SetProperty(r => r.OwnerId, (string?)null)
                    .SetProperty(r => r.LeaseExpiresAt, (DateTime?)null), ct);
            // Only steps of runs this sweep interrupted: an owner that renewed its lease meanwhile keeps its step.
            await Steps.Where(s => expired.Contains(s.RunId) && s.Status == StepStatuses.Running
                    && Set.Any(r => r.Id == s.RunId && r.Status == RunStatus.Interrupted))
                .ExecuteUpdateAsync(u => u
                    .SetProperty(s => s.Status, StepStatuses.Failed)
                    .SetProperty(s => s.Message, InterruptedMessage)
                    .SetProperty(s => s.FinishedAt, now), ct);
            await transaction.CommitAsync(ct);
            return interrupted;
        });
    }

    public async Task<bool> TryCancelQueuedAsync(Guid workspaceId, Guid runId, DateTime now, CancellationToken ct) =>
        await Set.Where(r => r.WorkspaceId == workspaceId && r.Id == runId && r.Status == RunStatus.Queued)
            .ExecuteUpdateAsync(u => u
                .SetProperty(r => r.Status, RunStatus.Cancelled)
                .SetProperty(r => r.FinishedAt, now), ct) == 1;

    public async Task<bool> TryClaimAsync(Guid runId, string ownerId, DateTime leaseUntil, DateTime now, CancellationToken ct) =>
        await Set.Where(r => r.Id == runId && r.Status == RunStatus.Queued)
            .ExecuteUpdateAsync(u => u
                .SetProperty(r => r.Status, RunStatus.Running)
                .SetProperty(r => r.OwnerId, ownerId)
                .SetProperty(r => r.LeaseExpiresAt, leaseUntil)
                .SetProperty(r => r.StartedAt, now), ct) == 1;

    public async Task<bool> RenewLeaseAsync(Guid runId, string ownerId, DateTime leaseUntil, CancellationToken ct) =>
        await Set.Where(r => r.Id == runId && r.OwnerId == ownerId && r.Status == RunStatus.Running)
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.LeaseExpiresAt, leaseUntil), ct) == 1;

    public Task<ProvisionRun?> FindForExecutionAsync(Guid runId, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(r => r.Id == runId, ct);

}
