using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Queries;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class BuildRunRepository(AppDbContext db) : Repository<BuildRun>(db), IBuildRunRepository
{
    private DbSet<BuildRunLog> Logs => DbContext.Set<BuildRunLog>();

    public async Task<bool> TryAddAsync(BuildRun run, CancellationToken ct)
    {
        await Set.AddAsync(run, ct);
        try
        {
            await DbContext.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException) // ux_build_runs_active_host: another active build on this host
        {
            DbContext.ChangeTracker.Clear();
            return false;
        }
    }

    public Task<BuildRun?> FindAsync(Guid workspaceId, Guid runId, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(r => r.WorkspaceId == workspaceId && r.Id == runId, ct);

    public async Task<(IReadOnlyList<BuildRun> Items, int Total)> ListAsync(Guid workspaceId, BuildRunFilter filter, int skip, int take,
        CancellationToken ct)
    {
        var query = Set.AsNoTracking().Where(r => r.WorkspaceId == workspaceId);
        if (filter.RepositoryId is { } repositoryId) query = query.Where(r => r.RepositoryId == repositoryId);
        if (filter.DockerHostId is { } hostId) query = query.Where(r => r.DockerHostId == hostId);
        if (filter.Status is { } status) query = query.Where(r => r.Status == status);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByProperty(filter.SortBy ?? nameof(BuildRun.QueuedAt), filter.Descending).ThenBy(r => r.Id)
            .Skip(skip).Take(take).ToListAsync(ct);
        return (items, total);
    }

    public Task<BuildRun?> FindActiveOnHostAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct) =>
        Set.AsNoTracking().FirstOrDefaultAsync(r => r.WorkspaceId == workspaceId && r.DockerHostId == dockerHostId
                                                    && (r.Status == RunStatus.Queued || r.Status == RunStatus.Running), ct);

    public async Task<IReadOnlyList<string>> ListBuiltTagsAsync(Guid workspaceId, Guid dockerHostId, string imageName, CancellationToken ct) =>
        await Set.AsNoTracking()
            .Where(r => r.WorkspaceId == workspaceId && r.DockerHostId == dockerHostId && r.ImageName == imageName && r.Status == RunStatus.Succeeded
                        && r.BuiltTag != null)
            .Select(r => r.BuiltTag!).Distinct().ToListAsync(ct);

    public async Task<IReadOnlyList<BuildRunLog>> ListLogsAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct) =>
        await Logs.AsNoTracking().Where(l => l.WorkspaceId == workspaceId && l.RunId == runId && l.SeqTo > afterSeq)
            .OrderBy(l => l.SeqFrom).ToListAsync(ct);

    public async ValueTask AddLogAsync(BuildRunLog chunk, CancellationToken ct) => await Logs.AddAsync(chunk, ct);

    public async Task<bool> TryCancelQueuedAsync(Guid workspaceId, Guid runId, DateTime now, CancellationToken ct) =>
        await Set.Where(r => r.WorkspaceId == workspaceId && r.Id == runId && r.Status == RunStatus.Queued)
            .ExecuteUpdateAsync(u => u
                .SetProperty(r => r.Status, RunStatus.Cancelled)
                .SetProperty(r => r.FinishedAt, now), ct) == 1;

    public async Task<IReadOnlyList<Guid>> ListQueuedIdsAsync(CancellationToken ct) =>
        await Set.AsNoTracking().Where(r => r.Status == RunStatus.Queued).OrderBy(r => r.QueuedAt).Select(r => r.Id).ToListAsync(ct);

    public async Task<int> InterruptExpiredAsync(DateTime now, CancellationToken ct) =>
        await Set.Where(r => r.Status == RunStatus.Running && r.LeaseExpiresAt < now)
            .ExecuteUpdateAsync(u => u
                .SetProperty(r => r.Status, RunStatus.Interrupted)
                .SetProperty(r => r.ErrorMessage, RunRepository.InterruptedMessage)
                .SetProperty(r => r.FinishedAt, now)
                .SetProperty(r => r.OwnerId, (string?)null)
                .SetProperty(r => r.LeaseExpiresAt, (DateTime?)null), ct);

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

    public Task<BuildRun?> FindForExecutionAsync(Guid runId, CancellationToken ct) => Set.FirstOrDefaultAsync(r => r.Id == runId, ct);

    public Task<bool> IsActiveAsync(Guid runId, CancellationToken ct) =>
        Set.AnyAsync(r => r.Id == runId && (r.Status == RunStatus.Queued || r.Status == RunStatus.Running), ct);
}
