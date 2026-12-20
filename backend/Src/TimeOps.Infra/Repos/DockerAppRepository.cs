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

    public async Task<IReadOnlyList<DockerAppPlacement>> ListPlacementsAsync(Guid workspaceId, CancellationToken ct) =>
        await Set.AsNoTracking().Where(a => a.WorkspaceId == workspaceId && a.EnvironmentId != null)
            .Select(a => new DockerAppPlacement(a.Id, a.DockerHostId, a.EnvironmentId!.Value)).ToListAsync(ct);

    public async Task<(IReadOnlyList<DockerApp> Items, int Total)> ListAsync(Guid workspaceId, DockerAppFilter filter, int skip, int take,
        CancellationToken ct)
    {
        // TimeOps itself is shown in Settings → Instance domain, not among the applications.
        var query = Set.AsNoTracking().Where(a => a.WorkspaceId == workspaceId && a.Role != DockerAppRole.Instance);
        if (filter.DockerHostId is { } hostId) query = query.Where(a => a.DockerHostId == hostId);
        if (filter.EnvironmentId is { } environmentId) query = query.Where(a => a.EnvironmentId == environmentId);
        // Names are lowercase DNS labels: Contains is exact on both providers.
        if (filter.Search is { } search) query = query.Where(a => a.Name.Contains(search));
        var total = await query.CountAsync(ct);
        var items = await query.OrderByProperty(filter.SortBy ?? nameof(DockerApp.Name), filter.Descending).ThenBy(a => a.Id)
            .Skip(skip).Take(take).ToListAsync(ct);
        return (items, total);
    }

    public Task<bool> NameExistsAsync(Guid workspaceId, Guid dockerHostId, string name, CancellationToken ct) =>
        Set.AnyAsync(a => a.WorkspaceId == workspaceId && a.DockerHostId == dockerHostId && a.Name == name, ct);

    public async Task<IReadOnlyList<DockerApp>> ListOnHostAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct) =>
        await Set.AsNoTracking().Where(a => a.WorkspaceId == workspaceId && a.DockerHostId == dockerHostId).OrderBy(a => a.Name).ToListAsync(ct);

    public async Task<IReadOnlyDictionary<Guid, int>> CountByHostAsync(Guid workspaceId, CancellationToken ct) =>
        await Set.AsNoTracking().Where(a => a.WorkspaceId == workspaceId).GroupBy(a => a.DockerHostId)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, ct);

    public Task<int> CountDeployedAsync(Guid workspaceId, CancellationToken ct) =>
        Set.CountAsync(a => a.WorkspaceId == workspaceId && a.Role != DockerAppRole.Instance && a.Deployed, ct);

    public Task<bool> HasAppsOnHostAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct) =>
        Set.AnyAsync(a => a.WorkspaceId == workspaceId && a.DockerHostId == dockerHostId, ct);

    public async Task<IReadOnlyList<DockerApp>> ListAttachingGroupAsync(Guid workspaceId, Guid groupId, CancellationToken ct) =>
        await Set.AsNoTracking()
            .Where(a => a.WorkspaceId == workspaceId && a.VariableGroups.Any(l => l.GroupId == groupId))
            .OrderBy(a => a.Name).ThenBy(a => a.Id).ToListAsync(ct);

    public async Task<IReadOnlyList<DockerApp>> ListUsingSecretAsync(Guid workspaceId, string name, CancellationToken ct)
    {
        // Names are UPPER_SNAKE_CASE and stored quoted in a JSON list: the quoted name matches exactly one entry.
        var quoted = $"\"{name}\"";
        return await Set.AsNoTracking().Where(a => a.WorkspaceId == workspaceId && a.SecretRefsJson.Contains(quoted))
            .OrderBy(a => a.Name).ThenBy(a => a.Id).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<DockerApp>> ListUsingVariableAsync(Guid workspaceId, string name, CancellationToken ct)
    {
        var quoted = $"\"{name}\"";   // as ListUsingSecretAsync
        return await Set.AsNoTracking().Where(a => a.WorkspaceId == workspaceId && a.VariableRefsJson.Contains(quoted))
            .OrderBy(a => a.Name).ThenBy(a => a.Id).ToListAsync(ct);
    }

    public Task<DockerAppRun?> FindLastSuccessfulApplyAsync(Guid workspaceId, Guid appId, CancellationToken ct) =>
        Runs.AsNoTracking()
            .Where(r => r.WorkspaceId == workspaceId && r.AppId == appId && r.Mode == DockerAppRunMode.Apply && r.Status == RunStatus.Succeeded)
            .OrderByDescending(r => r.FinishedAt).ThenByDescending(r => r.Id).FirstOrDefaultAsync(ct);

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

    public Task<RunStatus?> FindRunStatusAsync(Guid workspaceId, Guid runId, CancellationToken ct) =>
        Runs.AsNoTracking().Where(r => r.WorkspaceId == workspaceId && r.Id == runId).Select(r => (RunStatus?)r.Status).FirstOrDefaultAsync(ct);

    public Task<DockerApp?> FindFreshAsync(Guid workspaceId, Guid appId, CancellationToken ct)
    {
        DbContext.ChangeTracker.Clear();
        return FindAsync(workspaceId, appId, ct);
    }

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

    public async Task<(DockerAppRunMode Mode, Guid? EnvironmentId)?> FindRunTargetAsync(Guid workspaceId, Guid runId, CancellationToken ct)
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

    private DbSet<DockerAppDomain> Domains => DbContext.Set<DockerAppDomain>();

    public async Task<(IReadOnlyList<DockerDomainListItem> Items, int Total)> ListDomainsAsync(Guid workspaceId, DockerDomainFilter filter,
        int skip, int take, CancellationToken ct)
    {
        var query = Domains.AsNoTracking().Where(d => d.WorkspaceId == workspaceId);
        // Hostnames are stored lowercase: Contains is exact on both providers.
        if (filter.Search is { } search) query = query.Where(d => d.Hostname.Contains(search));
        if (filter.CertStatus is { } status) query = query.Where(d => d.CertStatus == status);
        if (filter.ExpiresBefore is { } before)
            query = query.Where(d => (d.CertStatus == DomainCertStatus.Issued || d.CertStatus == DomainCertStatus.Staging)
                                     && d.CertNotAfter != null && d.CertNotAfter < before);
        if (filter.RenewOverdueAt is { } at)
            query = query.Where(d => (d.CertStatus == DomainCertStatus.Issued || d.CertStatus == DomainCertStatus.Staging)
                                     && d.CertRenewBy != null && d.CertRenewBy <= at);
        var total = await query.CountAsync(ct);
        var page = await query.OrderByProperty(filter.SortBy ?? nameof(DockerAppDomain.Hostname), filter.Descending).ThenBy(d => d.Id)
            .Skip(skip).Take(take).ToListAsync(ct);
        var appIds = page.Select(d => d.DockerAppId).Distinct().ToList();
        var names = await Set.AsNoTracking().Where(a => a.WorkspaceId == workspaceId && appIds.Contains(a.Id))
            .Select(a => new { a.Id, a.Name }).ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        return (page.Select(d => new DockerDomainListItem(d, names.GetValueOrDefault(d.DockerAppId, string.Empty))).ToList(), total);
    }

    public Task<DockerApp?> FindInstanceAsync(Guid workspaceId, CancellationToken ct) =>
        // Newest first: during a move the new one exists for a moment next to the old one.
        Set.Where(a => a.WorkspaceId == workspaceId && a.Role == DockerAppRole.Instance).OrderByDescending(a => a.CreatedAt)
            .FirstOrDefaultAsync(ct);

    public Task<DockerApp?> FindProxyAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct) =>
        Set.AsNoTracking().FirstOrDefaultAsync(a => a.WorkspaceId == workspaceId && a.DockerHostId == dockerHostId && a.Role == DockerAppRole.Proxy, ct);

    public async Task<IReadOnlyList<DockerApp>> ListWithDomainsOnHostAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct) =>
        await Set.Where(a => a.WorkspaceId == workspaceId && a.DockerHostId == dockerHostId && a.Domains.Any())
            .OrderBy(a => a.Name).ToListAsync(ct);

    public Task<bool> HostHasDomainsAsync(Guid workspaceId, Guid dockerHostId, Guid? exceptAppId, CancellationToken ct) =>
        Domains.AnyAsync(d => d.WorkspaceId == workspaceId && d.DockerHostId == dockerHostId && d.DockerAppId != exceptAppId, ct);

    public Task<int> CountDomainsOnHostAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct) =>
        Domains.CountAsync(d => d.WorkspaceId == workspaceId && d.DockerHostId == dockerHostId, ct);

    public Task<string?> FindDomainOwnerAsync(Guid workspaceId, Guid dockerHostId, string hostname, string path, Guid? exceptDomainId,
        CancellationToken ct) =>
        Domains.AsNoTracking()
            .Where(d => d.WorkspaceId == workspaceId && d.DockerHostId == dockerHostId && d.Hostname == hostname && d.Path == path && d.Id != exceptDomainId)
            .Join(Set, d => d.DockerAppId, a => a.Id, (d, a) => a.Name)
            .FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<string>> ListHostnameUsersElsewhereAsync(Guid workspaceId, Guid dockerHostId, string hostname, CancellationToken ct) =>
        await Domains.AsNoTracking()
            .Where(d => d.WorkspaceId == workspaceId && d.Hostname == hostname && d.DockerHostId != dockerHostId)
            .Join(Set, d => d.DockerAppId, a => a.Id, (d, a) => a.Name)
            .Distinct().OrderBy(n => n).ToListAsync(ct);

    public Task<int> MarkHostDomainsPendingAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct) =>
        Domains.Where(d => d.WorkspaceId == workspaceId && d.DockerHostId == dockerHostId
                           && Set.Any(a => a.WorkspaceId == workspaceId && a.Id == d.DockerAppId && a.Deployed))
            .ExecuteUpdateAsync(u => u
                .SetProperty(d => d.RouteStatus, DomainRouteStatus.Pending)
                .SetProperty(d => d.RouteError, (string?)null)
                .SetProperty(d => d.ChangeToken, Guid.NewGuid()), ct);

    public Task<int> MarkAppDomainsAsync(Guid workspaceId, Guid appId, DomainRouteStatus status, CancellationToken ct) =>
        Domains.Where(d => d.WorkspaceId == workspaceId && d.DockerAppId == appId)
            .ExecuteUpdateAsync(u => u
                .SetProperty(d => d.RouteStatus, status)
                .SetProperty(d => d.RouteError, (string?)null)
                .SetProperty(d => d.ChangeToken, Guid.NewGuid()), ct);

    public async Task<bool> TrySaveDomainsAsync(CancellationToken ct)
    {
        try
        {
            await DbContext.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateException error) when (error is not DbUpdateConcurrencyException && !ct.IsCancellationRequested) // unique (docker_host_id, hostname, path)
        {
            DbContext.ChangeTracker.Clear();
            return false;
        }
    }

    public async Task<bool> TrySaveRouteResultsAsync(CancellationToken ct)
    {
        try
        {
            await DbContext.SaveChangesAsync(ct);
            return true;
        }
        catch (DbUpdateConcurrencyException) when (!ct.IsCancellationRequested) // change_token: a user changed a domain
        {
            DbContext.ChangeTracker.Clear();
            return false;
        }
    }

    public async Task<IReadOnlyList<(Guid WorkspaceId, Guid HostId)>> ListHostsWithPendingRoutesAsync(CancellationToken ct) =>
        (await Domains.AsNoTracking().Where(d => d.RouteStatus == DomainRouteStatus.Pending)
            .Select(d => new { d.WorkspaceId, d.DockerHostId }).Distinct().ToListAsync(ct))
        .Select(d => (d.WorkspaceId, d.DockerHostId)).ToList();

    public async Task<IReadOnlyList<(Guid WorkspaceId, Guid HostId)>> ListHostsWithDueCertificatesAsync(DateTime retryBefore, DateTime recheckBefore,
        CancellationToken ct) =>
        (await Domains.AsNoTracking()
            .Where(d => d.Https && d.RouteStatus == DomainRouteStatus.Active
                        && (d.CertStatus == DomainCertStatus.Pending
                            || d.CertCheckedAt == null
                            || (d.CertStatus == DomainCertStatus.NotChecked && d.CertCheckedAt < retryBefore)
                            || d.CertCheckedAt < recheckBefore))
            .Select(d => new { d.WorkspaceId, d.DockerHostId }).Distinct().ToListAsync(ct))
        .Select(d => (d.WorkspaceId, d.DockerHostId)).ToList();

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

    /// <summary>
    /// Queued → running only while the host has no running run and no older queued run (runs start in the order they were
    /// queued), and its server no queued or running provisioning run (spec 2026-12-14-docker-run-queue-design). Two claims
    /// of one host at once: the running-run index refuses the second.
    /// </summary>
    public async Task<bool> TryClaimRunAsync(Guid runId, string ownerId, DateTime leaseUntil, DateTime now, CancellationToken ct)
    {
        try
        {
            return await Runs.Where(r => r.Id == runId && r.Status == RunStatus.Queued
                                         && !Runs.Any(o => o.DockerHostId == r.DockerHostId
                                                           && (o.Status == RunStatus.Running
                                                               || (o.Status == RunStatus.Queued && o.QueuedAt < r.QueuedAt)))
                                         && !DbContext.Set<ProvisionRun>().Any(p =>
                                             (p.Status == RunStatus.Queued || p.Status == RunStatus.Running)
                                             && DbContext.Set<DockerHost>().Any(h => h.Id == r.DockerHostId && h.ServerId == p.ServerId)))
                .ExecuteUpdateAsync(u => u
                    .SetProperty(r => r.Status, RunStatus.Running)
                    .SetProperty(r => r.OwnerId, ownerId)
                    .SetProperty(r => r.LeaseExpiresAt, leaseUntil)
                    .SetProperty(r => r.StartedAt, now), ct) == 1;
        }
        catch (DbUpdateException) // ux_docker_application_runs_active_host: another run of this host was claimed meanwhile
        {
            return false;
        }
    }

    public async Task<bool> RenewRunLeaseAsync(Guid runId, string ownerId, DateTime leaseUntil, CancellationToken ct) =>
        await Runs.Where(r => r.Id == runId && r.OwnerId == ownerId && r.Status == RunStatus.Running)
            .ExecuteUpdateAsync(u => u.SetProperty(r => r.LeaseExpiresAt, leaseUntil), ct) == 1;

    public Task<DockerAppRun?> FindRunForExecutionAsync(Guid runId, CancellationToken ct) =>
        Runs.FirstOrDefaultAsync(r => r.Id == runId, ct);
}
