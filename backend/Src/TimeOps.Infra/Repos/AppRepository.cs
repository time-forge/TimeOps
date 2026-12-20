using Microsoft.EntityFrameworkCore;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.EfCore.Extensions.Queries;
using TimeOps.EfCore.Extensions.Repos;
using TimeOps.Infra.Contexts;

namespace TimeOps.Infra.Repos;

public sealed class AppRepository(AppDbContext db) : Repository<App>(db), IAppRepository
{
    private DbSet<AppRun> Runs => DbContext.Set<AppRun>();
    private DbSet<AppRunLog> Logs => DbContext.Set<AppRunLog>();

    public async Task<IReadOnlyList<(Guid WorkspaceId, Guid AppId, bool Deployed)>> ListHealthTargetsAsync(CancellationToken ct) =>
        (await Set.AsNoTracking().OrderBy(a => a.Id).Select(a => new { a.WorkspaceId, a.Id, Deployed = a.InventoryCount > 0 }).ToListAsync(ct))
        .Select(a => (a.WorkspaceId, a.Id, a.Deployed)).ToList();

    public Task<App?> FindAsync(Guid workspaceId, Guid appId, CancellationToken ct) =>
        Set.FirstOrDefaultAsync(a => a.WorkspaceId == workspaceId && a.Id == appId, ct);

    public async Task<IReadOnlyList<App>> ListByNameAsync(Guid workspaceId, string name, CancellationToken ct) =>
        await Set.AsNoTracking().Where(a => a.WorkspaceId == workspaceId && a.Name == name).OrderBy(a => a.Namespace).ThenBy(a => a.Id)
            .ToListAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, string>> ListNamesAsync(Guid workspaceId, IReadOnlyCollection<Guid> appIds, CancellationToken ct) =>
        appIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await Set.AsNoTracking()
                .Where(a => a.WorkspaceId == workspaceId && appIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, a => a.Name, ct);

    public async Task<IReadOnlyList<string>> ListHelmRepoUrlsAsync(Guid workspaceId, CancellationToken ct) =>
        await Set.AsNoTracking()
            .Where(a => a.WorkspaceId == workspaceId && a.SourceType == AppSourceType.HelmRepo && a.RepoUrl != null)
            .Select(a => a.RepoUrl!)
            .ToListAsync(ct);

    public async Task<(IReadOnlyList<App> Items, int Total)> ListAsync(Guid workspaceId, AppFilter filter, int skip, int take,
        CancellationToken ct)
    {
        var query = Set.AsNoTracking().Where(a => a.WorkspaceId == workspaceId);
        if (filter.ClusterId is { } clusterId) query = query.Where(a => a.ClusterId == clusterId);
        if (filter.EnvironmentId is { } environmentId) query = query.Where(a => a.EnvironmentId == environmentId);
        // Names and namespaces are lowercase DNS labels: Contains is exact on both providers.
        if (filter.Search is { } search) query = query.Where(a => a.Name.Contains(search) || a.Namespace.Contains(search));
        var total = await query.CountAsync(ct);
        var items = await query.OrderByProperty(filter.SortBy ?? nameof(App.Name), filter.Descending).ThenBy(a => a.Id)
            .Skip(skip).Take(take).ToListAsync(ct);
        return (items, total);
    }

    public Task<bool> NameExistsAsync(Guid workspaceId, Guid clusterId, string @namespace, string name, Guid? exceptAppId, CancellationToken ct) =>
        Set.AnyAsync(a => a.WorkspaceId == workspaceId && a.ClusterId == clusterId && a.Namespace == @namespace && a.Name == name
                          && a.Id != exceptAppId, ct);

    public async Task<IReadOnlyList<App>> ListUsingSecretAsync(Guid workspaceId, string name, CancellationToken ct)
    {
        // Names are UPPER_SNAKE_CASE and stored quoted in a JSON list: the quoted name matches exactly one entry.
        var quoted = $"\"{name}\"";
        return await Set.AsNoTracking().Where(a => a.WorkspaceId == workspaceId
                && (a.SecretRefsJson.Contains(quoted) || a.RenderedSecretRefsJson.Contains(quoted)))
            .OrderBy(a => a.Name).ThenBy(a => a.Id).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<App>> ListUsingVariableAsync(Guid workspaceId, string name, CancellationToken ct)
    {
        var quoted = $"\"{name}\"";   // as ListUsingSecretAsync
        return await Set.AsNoTracking().Where(a => a.WorkspaceId == workspaceId
                && (a.VariableRefsJson.Contains(quoted) || a.RenderedVariableRefsJson.Contains(quoted)))
            .OrderBy(a => a.Name).ThenBy(a => a.Id).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<AppPlacement>> ListPlacementsAsync(Guid workspaceId, CancellationToken ct) =>
        await Set.AsNoTracking().Where(a => a.WorkspaceId == workspaceId)
            .Select(a => new AppPlacement(a.Id, a.ClusterId, a.Namespace, a.EnvironmentId)).ToListAsync(ct);

    public async Task<IReadOnlyList<App>> ListAttachingGroupAsync(Guid workspaceId, Guid groupId, CancellationToken ct) =>
        await Set.AsNoTracking()
            .Where(a => a.WorkspaceId == workspaceId && a.VariableGroups.Any(l => l.GroupId == groupId))
            .OrderBy(a => a.Name).ThenBy(a => a.Id).ToListAsync(ct);

    public Task<AppRun?> FindLastSuccessfulApplyAsync(Guid workspaceId, Guid appId, CancellationToken ct) =>
        Runs.AsNoTracking()
            .Where(r => r.WorkspaceId == workspaceId && r.AppId == appId && r.Mode == AppRunMode.Apply && r.Status == RunStatus.Succeeded)
            .OrderByDescending(r => r.FinishedAt).ThenByDescending(r => r.Id).FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<string>> ListRecentVariableValuesAsync(Guid workspaceId, Guid appId, Guid exceptRunId, int limit, CancellationToken ct) =>
        await Runs.AsNoTracking()
            .Where(r => r.WorkspaceId == workspaceId && r.AppId == appId && r.Id != exceptRunId && r.Mode == AppRunMode.Apply && r.VariableValuesJson != null)
            .OrderByDescending(r => r.QueuedAt).ThenByDescending(r => r.Id).Take(limit).Select(r => r.VariableValuesJson!).ToListAsync(ct);

    public async Task<bool> TryAddRunAsync(AppRun run, CancellationToken ct)
    {
        await Runs.AddAsync(run, ct);
        try
        {
            await DbContext.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException) // ux_application_runs_active_cluster: another active run on this cluster
        {
            DbContext.ChangeTracker.Clear();
            return false;
        }
    }

    public Task<AppRun?> FindRunAsync(Guid workspaceId, Guid runId, CancellationToken ct) =>
        Runs.FirstOrDefaultAsync(r => r.WorkspaceId == workspaceId && r.Id == runId, ct);

    public async Task<(IReadOnlyList<AppRun> Items, int Total)> ListRunsAsync(Guid workspaceId, AppRunFilter filter, int skip, int take,
        CancellationToken ct)
    {
        var query = Runs.AsNoTracking().Where(r => r.WorkspaceId == workspaceId);
        if (filter.AppId is { } appId) query = query.Where(r => r.AppId == appId);
        if (filter.Status is { } status) query = query.Where(r => r.Status == status);
        if (filter.Mode is { } mode) query = query.Where(r => r.Mode == mode);
        if (filter.Search is { } search) query = query.Where(r => r.AppName.Contains(search) || r.Namespace.Contains(search));
        var total = await query.CountAsync(ct);
        var items = await query.OrderByProperty(filter.SortBy ?? nameof(AppRun.QueuedAt), filter.Descending).ThenBy(r => r.Id)
            .Skip(skip).Take(take).ToListAsync(ct);
        return (items, total);
    }

    public Task<AppRun?> FindActiveRunOnClusterAsync(Guid workspaceId, Guid clusterId, CancellationToken ct) =>
        Runs.AsNoTracking().FirstOrDefaultAsync(r => r.WorkspaceId == workspaceId && r.ClusterId == clusterId
                                                     && (r.Status == RunStatus.Queued || r.Status == RunStatus.Running), ct);

    public async Task<IReadOnlyList<string>> ListNamesUsingSourceRepositoryAsync(Guid workspaceId, Guid repositoryId, CancellationToken ct) =>
        await Set.AsNoTracking()
            .Where(a => a.WorkspaceId == workspaceId && a.SourceRepositoryId == repositoryId)
            .OrderBy(a => a.Name).Select(a => a.Name).ToListAsync(ct);

    public Task<bool> IsRunActiveAsync(Guid runId, CancellationToken ct) =>
        Runs.AnyAsync(r => r.Id == runId && (r.Status == RunStatus.Queued || r.Status == RunStatus.Running), ct);

    public Task<bool> HasActiveRunAsync(Guid workspaceId, Guid appId, CancellationToken ct) =>
        Runs.AnyAsync(r => r.WorkspaceId == workspaceId && r.AppId == appId
                           && (r.Status == RunStatus.Queued || r.Status == RunStatus.Running), ct);

    public Task<bool> HasActiveRunForServerAsync(Guid workspaceId, Guid serverId, CancellationToken ct) =>
        Runs.AnyAsync(r => r.WorkspaceId == workspaceId && (r.Status == RunStatus.Queued || r.Status == RunStatus.Running)
                           && DbContext.Set<ClusterNode>().Any(n => n.WorkspaceId == workspaceId && n.ClusterId == r.ClusterId && n.ServerId == serverId), ct);

    public async Task<IReadOnlyList<AppRunLog>> ListRunLogsAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct) =>
        await Logs.AsNoTracking().Where(l => l.WorkspaceId == workspaceId && l.RunId == runId && l.SeqTo > afterSeq)
            .OrderBy(l => l.SeqFrom).ToListAsync(ct);

    public async ValueTask AddRunLogAsync(AppRunLog chunk, CancellationToken ct) => await Logs.AddAsync(chunk, ct);

    public async Task<(AppRunMode Mode, Guid? EnvironmentId)?> FindRunTargetAsync(Guid workspaceId, Guid runId, CancellationToken ct)
    {
        var target = await Runs.AsNoTracking().Where(r => r.WorkspaceId == workspaceId && r.Id == runId)
            .Join(Set.Where(a => a.WorkspaceId == workspaceId), r => r.AppId, a => a.Id, (r, a) => new { r.Mode, a.EnvironmentId })
            .FirstOrDefaultAsync(ct);
        return target is null ? null : (target.Mode, target.EnvironmentId);
    }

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

    public Task<AppRun?> FindRunForExecutionAsync(Guid runId, CancellationToken ct) =>
        Runs.FirstOrDefaultAsync(r => r.Id == runId, ct);

}
