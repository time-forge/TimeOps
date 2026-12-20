using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class PipelineRunRepository(AppDbContext db) : Repository<PipelineRun>(db), IPipelineRunRepository
{
    private DbSet<PipelineRunStep> Steps => DbContext.Set<PipelineRunStep>();

    public async Task<bool> TryAddAsync(PipelineRun run, IReadOnlyList<PipelineRunStep> steps, CancellationToken ct)
    {
        await Set.AddAsync(run, ct);
        await Steps.AddRangeAsync(steps, ct);
        try
        {
            await DbContext.SaveChangesAsync(ct);
            return true;
        }
        // ux_pipeline_runs_active, the run number's unique index, or the pipeline deleted meanwhile
        catch (DbUpdateException)
        {
            DbContext.ChangeTracker.Clear();
            return false;
        }
    }

    public Task<PipelineRun?> FindAsync(Guid workspaceId, Guid runId, CancellationToken ct) =>
        Set.AsNoTracking().FirstOrDefaultAsync(r => r.WorkspaceId == workspaceId && r.Id == runId, ct);

    public async Task<IReadOnlyList<PipelineRunStep>> ListStepsAsync(Guid workspaceId, Guid runId, CancellationToken ct) =>
        await Steps.AsNoTracking().Where(s => s.WorkspaceId == workspaceId && s.RunId == runId).OrderBy(s => s.Sequence).ToListAsync(ct);

    public async Task<(IReadOnlyList<PipelineRun> Items, int Total)> ListAsync(Guid workspaceId, Guid pipelineId, int skip, int take,
        CancellationToken ct)
    {
        var query = Set.AsNoTracking().Where(r => r.WorkspaceId == workspaceId && r.PipelineId == pipelineId);
        var total = await query.CountAsync(ct);
        return (await query.OrderByDescending(r => r.Number).Skip(skip).Take(take).ToListAsync(ct), total);
    }

    public async Task<IReadOnlyList<PipelineRun>> ListLastAsync(Guid workspaceId, CancellationToken ct) =>
        await DbContext.Set<Pipeline>().Where(p => p.WorkspaceId == workspaceId)
            .Join(Set, p => new { p.WorkspaceId, PipelineId = p.Id, Number = p.LastRunNumber },
                r => new { r.WorkspaceId, r.PipelineId, r.Number }, (_, r) => r)
            .AsNoTracking().ToListAsync(ct);

    public Task<PipelineRun?> FindActiveAsync(Guid workspaceId, Guid pipelineId, CancellationToken ct) =>
        Set.AsNoTracking().FirstOrDefaultAsync(r => r.WorkspaceId == workspaceId && r.PipelineId == pipelineId
                                                    && (r.Status == RunStatus.Queued || r.Status == RunStatus.Running), ct);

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

    public async Task<(PipelineRun Run, IReadOnlyList<PipelineRunStep> Steps)?> FindForExecutionAsync(Guid runId, CancellationToken ct)
    {
        if (await Set.FirstOrDefaultAsync(r => r.Id == runId, ct) is not { } run) return null;
        return (run, await Steps.Where(s => s.WorkspaceId == run.WorkspaceId && s.RunId == runId).OrderBy(s => s.Sequence).ToListAsync(ct));
    }
}
