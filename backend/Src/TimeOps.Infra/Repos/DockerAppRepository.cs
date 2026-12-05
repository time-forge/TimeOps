using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Queries;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class DockerAppRepository(AppDbContext db) : Repository<DockerApp>(db), IDockerAppRepository
{
    private DbSet<DockerAppRun> Runs => DbContext.Set<DockerAppRun>();
    private DbSet<DockerAppRunLog> Logs => DbContext.Set<DockerAppRunLog>();

    public Task<DockerApp?> FindAsync(Guid workspaceId, Guid appId, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(a => a.WorkspaceId == workspaceId && a.Id == appId, ct);

    public async Task<(IReadOnlyList<DockerApp> Items, int Total)> ListAsync(Guid workspaceId, DockerAppFilter filter, int skip, int take,
        CancellationToken ct)
    {
        var query = Set.AsNoTracking().Where(a => a.WorkspaceId == workspaceId);
        if (filter.DockerHostId is { } hostId) query = query.Where(a => a.DockerHostId == hostId);
        // Names are lowercase DNS labels: Contains is exact on both providers.
        if (filter.Search is { } search) query = query.Where(a => a.Name.Contains(search));
        var total = await query.CountAsync(ct);
        var items = await query.OrderByProperty(filter.SortBy ?? nameof(DockerApp.Name), filter.Descending).ThenBy(a => a.Id)
            .Skip(skip).Take(take).ToListAsync(ct);
        return (items, total);
    }

    public Task<bool> NameExistsAsync(Guid workspaceId, Guid dockerHostId, string name, CancellationToken ct) =>
        Set.AnyAsync(a => a.WorkspaceId == workspaceId && a.DockerHostId == dockerHostId && a.Name == name, ct);

    public async Task<IReadOnlyDictionary<Guid, int>> CountByHostAsync(Guid workspaceId, CancellationToken ct) =>
        await Set.AsNoTracking().Where(a => a.WorkspaceId == workspaceId).GroupBy(a => a.DockerHostId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);

    public Task<bool> HasAppsOnHostAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct) =>
        Set.AnyAsync(a => a.WorkspaceId == workspaceId && a.DockerHostId == dockerHostId, ct);

    public async Task<IReadOnlyList<DockerApp>> ListAttachingGroupAsync(Guid workspaceId, Guid groupId, CancellationToken ct) =>
        await Set.AsNoTracking()
            .Where(a => a.WorkspaceId == workspaceId && a.SecretGroups.Any(l => l.GroupId == groupId))
            .OrderBy(a => a.Name).ThenBy(a => a.Id).ToListAsync(ct);

    public async Task<IReadOnlyList<DockerApp>> ListUsingSecretAsync(Guid workspaceId, string name, CancellationToken ct)
    {
        // Names are UPPER_SNAKE_CASE and stored quoted in a JSON list: the quoted name matches exactly one entry.
        var quoted = $"\"{name}\"";
        return await Set.AsNoTracking().Where(a => a.WorkspaceId == workspaceId && a.SecretRefsJson.Contains(quoted))
            .OrderBy(a => a.Name).ThenBy(a => a.Id).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<(Guid WorkspaceId, Guid AppId, bool Deployed)>> ListHealthTargetsAsync(CancellationToken ct) =>
        (await Set.AsNoTracking().OrderBy(a => a.Id).Select(a => new { a.WorkspaceId, a.Id, a.Deployed }).ToListAsync(ct))
        .Select(a => (a.WorkspaceId, a.Id, a.Deployed)).ToList();

    public async Task<bool> TryAddRunAsync(DockerAppRun run, CancellationToken ct)
    {
        await Runs.AddAsync(run, ct);
        try
        {
            await DbContext.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException) // ux_docker_application_runs_active_host: another active run on this host
        {
            DbContext.ChangeTracker.Clear();
            return false;
        }
    }

    public Task<DockerAppRun?> FindRunAsync(Guid workspaceId, Guid runId, CancellationToken ct) =>
        Runs.FirstOrDefaultAsync(r => r.WorkspaceId == workspaceId && r.Id == runId, ct);

    public async Task<(IReadOnlyList<DockerAppRun> Items, int Total)> ListRunsAsync(Guid workspaceId, DockerAppRunFilter filter, int skip, int take,
        CancellationToken ct)
    {
        var query = Runs.AsNoTracking().Where(r => r.WorkspaceId == workspaceId);
        if (filter.AppId is { } appId) query = query.Where(r => r.AppId == appId);
        if (filter.DockerHostId is { } hostId) query = query.Where(r => r.DockerHostId == hostId);
        if (filter.Status is { } status) query = query.Where(r => r.Status == status);
        if (filter.Mode is { } mode) query = query.Where(r => r.Mode == mode);
        var total = await query.CountAsync(ct);
        var items = await query.OrderByProperty(filter.SortBy ?? nameof(DockerAppRun.QueuedAt), filter.Descending).ThenBy(r => r.Id)
            .Skip(skip).Take(take).ToListAsync(ct);
        return (items, total);
    }

    public async Task<IReadOnlyList<DockerAppRun>> ListRunsByIdsAsync(Guid workspaceId, IReadOnlyCollection<Guid> runIds, CancellationToken ct) =>
        runIds.Count == 0 ? [] : await Runs.AsNoTracking().Where(r => r.WorkspaceId == workspaceId && runIds.Contains(r.Id)).ToListAsync(ct);

    public Task<DockerAppRun?> FindActiveRunOnHostAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct) =>
        Runs.AsNoTracking().FirstOrDefaultAsync(r => r.WorkspaceId == workspaceId && r.DockerHostId == dockerHostId
                                                     && (r.Status == RunStatus.Queued || r.Status == RunStatus.Running), ct);

    public Task<bool> HasActiveRunAsync(Guid workspaceId, Guid appId, CancellationToken ct) =>
        Runs.AnyAsync(r => r.WorkspaceId == workspaceId && r.AppId == appId
                           && (r.Status == RunStatus.Queued || r.Status == RunStatus.Running), ct);

    public Task<bool> HasActiveRunForServerAsync(Guid workspaceId, Guid serverId, CancellationToken ct) =>
        Runs.AnyAsync(r => r.WorkspaceId == workspaceId && (r.Status == RunStatus.Queued || r.Status == RunStatus.Running)
                           && DbContext.Set<DockerHost>().Any(h => h.WorkspaceId == workspaceId && h.Id == r.DockerHostId && h.ServerId == serverId), ct);

    public async Task<IReadOnlyList<DockerAppRunLog>> ListRunLogsAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct) =>
        await Logs.AsNoTracking().Where(l => l.WorkspaceId == workspaceId && l.RunId == runId && l.SeqTo > afterSeq)
            .OrderBy(l => l.SeqFrom).ToListAsync(ct);

    public async ValueTask AddRunLogAsync(DockerAppRunLog chunk, CancellationToken ct) => await Logs.AddAsync(chunk, ct);

    public async Task<bool> TryCancelQueuedRunAsync(Guid workspaceId, Guid runId, DateTime now, CancellationToken ct) =>
        await Runs.Where(r => r.WorkspaceId == workspaceId && r.Id == runId && r.Status == RunStatus.Queued)
            .ExecuteUpdateAsync(u => u
                .SetProperty(r => r.Status, RunStatus.Cancelled)
                .SetProperty(r => r.FinishedAt, now), ct) == 1;

    public async Task<IReadOnlyList<Guid>> ListQueuedRunIdsAsync(CancellationToken ct) =>
        await Runs.AsNoTracking().Where(r => r.Status == RunStatus.Queued).OrderBy(r => r.QueuedAt).Select(r => r.Id).ToListAsync(ct);

    public async Task<int> InterruptExpiredRunsAsync(DateTime now, CancellationToken ct) =>
        await Runs.Where(r => r.Status == RunStatus.Running && r.LeaseExpiresAt < now)
            .ExecuteUpdateAsync(u => u
                .SetProperty(r => r.Status, RunStatus.Interrupted)
                .SetProperty(r => r.ErrorMessage, RunRepository.InterruptedMessage)
                .SetProperty(r => r.FinishedAt, now)
                .SetProperty(r => r.OwnerId, (string?)null)
                .SetProperty(r => r.LeaseExpiresAt, (DateTime?)null), ct);

    public async Task<bool> TryClaimRunAsync(Guid runId, string ownerId, DateTime leaseUntil, DateTime now, CancellationToken ct) =>
        await Runs.Where(r => r.Id == runId && r.Status == RunStatus.Queued)
            .ExecuteUpdateAsync(u => u
                .SetProperty(r => r.Status, RunStatus.Running)
                .SetProperty(r => r.OwnerId, ownerId)
                .SetProperty(r => r.LeaseExpiresAt, leaseUntil)
                .SetProperty(r => r.StartedAt, now), ct) == 1;

    public async Task<bool> RenewRunLeaseAsync(Guid runId, string ownerId, DateTime leaseUntil, CancellationToken ct) =>
        await Runs.Where(r => r.Id == runId && r.OwnerId == ownerId && r.Status == RunStatus.Running)
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.LeaseExpiresAt, leaseUntil), ct) == 1;

    public Task<DockerAppRun?> FindRunForExecutionAsync(Guid runId, CancellationToken ct) =>
        Runs.FirstOrDefaultAsync(r => r.Id == runId, ct);
}
