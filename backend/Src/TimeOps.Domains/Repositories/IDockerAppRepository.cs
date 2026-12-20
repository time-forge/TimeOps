using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

/// <summary>
/// Filter of the workspace's domain list. <see cref="Search"/> is lowercase (hostnames are stored lowercase);
/// <see cref="ExpiresBefore"/> keeps issued or staging certificates ending before it; <see cref="SortBy"/> is a domain
/// property (camelCase response field), default the hostname.
/// </summary>
/// <param name="RenewOverdueAt">Only issued or staging certificates whose <c>CertRenewBy</c> is at or before this.</param>
public sealed record DockerDomainFilter(string? Search, DomainCertStatus? CertStatus, DateTime? ExpiresBefore, string? SortBy = null,
    bool Descending = false, DateTime? RenewOverdueAt = null);

/// <summary>A domain with the name of its application (domain list).</summary>
public sealed record DockerDomainListItem(DockerAppDomain Domain, string AppName);

/// <summary>Docker applications list filter; <see cref="Search"/> (lowercase) matches the name. Default order: name.</summary>
public sealed record DockerAppFilter(Guid? DockerHostId, string? Search, string? SortBy = null, bool Descending = false,
    Guid? EnvironmentId = null);

/// <summary>Where a labelled Docker application runs (environment counts and rule violations).</summary>
public sealed record DockerAppPlacement(Guid AppId, Guid DockerHostId, Guid EnvironmentId);

/// <summary>Docker application runs filter. Default order: queued at, newest first.</summary>
public sealed record DockerAppRunFilter(Guid? AppId, RunStatus? Status, DockerAppRunMode? Mode, string? SortBy = null, bool Descending = true,
    Guid? DockerHostId = null);

/// <summary>Docker applications with their runs and run logs (runs are children for repository purposes).</summary>
public interface IDockerAppRepository : IRepository<DockerApp>
{
    /// <summary>Tracked; null when missing or in another workspace.</summary>
    Task<DockerApp?> FindAsync(Guid workspaceId, Guid appId, CancellationToken ct);

    /// <summary>(workspace id, app id, deployed) of every Docker application, all workspaces: the health worker.</summary>
    Task<IReadOnlyList<(Guid WorkspaceId, Guid AppId, bool Deployed)>> ListHealthTargetsAsync(CancellationToken ct);

    /// <summary>In <see cref="DockerAppFilter.SortBy"/> order (then id): the page after <paramref name="skip"/> and the total.</summary>
    Task<(IReadOnlyList<DockerApp> Items, int Total)> ListAsync(Guid workspaceId, DockerAppFilter filter, int skip, int take, CancellationToken ct);

    Task<bool> NameExistsAsync(Guid workspaceId, Guid dockerHostId, string name, CancellationToken ct);

    /// <summary>The applications labelled with an environment (no tracking): environment counts and rule violations.</summary>
    Task<IReadOnlyList<DockerAppPlacement>> ListPlacementsAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>The applications of a Docker host (no tracking): who owns its containers, images and volumes.</summary>
    Task<IReadOnlyList<DockerApp>> ListOnHostAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);

    /// <summary>Number of applications per Docker host of the workspace (hosts without any are left out).</summary>
    Task<IReadOnlyDictionary<Guid, int>> CountByHostAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>Deployed applications of the workspace, TimeOps itself (role instance) excluded like in the list (Overview).</summary>
    Task<int> CountDeployedAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>The host has applications (host delete check).</summary>
    Task<bool> HasAppsOnHostAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);

    /// <summary>Docker applications attaching the variable group, ordered by name; no tracking.</summary>
    Task<IReadOnlyList<DockerApp>> ListAttachingGroupAsync(Guid workspaceId, Guid groupId, CancellationToken ct);

    /// <summary>Docker applications whose compose file references the secret <paramref name="name"/>; no tracking.</summary>
    Task<IReadOnlyList<DockerApp>> ListUsingSecretAsync(Guid workspaceId, string name, CancellationToken ct);

    /// <summary>Docker applications whose compose file references the variable <paramref name="name"/>; no tracking.</summary>
    Task<IReadOnlyList<DockerApp>> ListUsingVariableAsync(Guid workspaceId, string name, CancellationToken ct);

    /// <summary>The application's last apply run that succeeded (newest first), if any; no tracking.</summary>
    Task<DockerAppRun?> FindLastSuccessfulApplyAsync(Guid workspaceId, Guid appId, CancellationToken ct);

    /// <summary>Adds and saves (a run is always queued: a busy host makes it wait for the claim); false on a save conflict.</summary>
    Task<bool> TryAddRunAsync(DockerAppRun run, CancellationToken ct);

    /// <summary>Tracked; null when missing or in another workspace.</summary>
    Task<DockerAppRun?> FindRunAsync(Guid workspaceId, Guid runId, CancellationToken ct);

    /// <summary>A run's status read from the database now (not tracked: another process updates it); null when it does not exist.</summary>
    Task<RunStatus?> FindRunStatusAsync(Guid workspaceId, Guid runId, CancellationToken ct);

    /// <summary>The application read from the database again: forgets every tracked entity first (another process changed it).</summary>
    Task<DockerApp?> FindFreshAsync(Guid workspaceId, Guid appId, CancellationToken ct);

    /// <summary>The runs with these ids (no tracking): the last run of each application in a list.</summary>
    Task<IReadOnlyList<DockerAppRun>> ListRunsByIdsAsync(Guid workspaceId, IReadOnlyCollection<Guid> runIds, CancellationToken ct);

    Task<(IReadOnlyList<DockerAppRun> Items, int Total)> ListRunsAsync(Guid workspaceId, DockerAppRunFilter filter, int skip, int take, CancellationToken ct);

    /// <summary>The queued or running run on the host, if any (no tracking).</summary>
    Task<DockerAppRun?> FindActiveRunOnHostAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);

    /// <summary>The application has a queued or running run.</summary>
    Task<bool> HasActiveRunAsync(Guid workspaceId, Guid appId, CancellationToken ct);

    /// <summary>A Docker application run is active on a host built on the server (provisioning lock).</summary>
    Task<bool> HasActiveRunForServerAsync(Guid workspaceId, Guid serverId, CancellationToken ct);

    /// <summary>Stored log chunks containing lines after <paramref name="afterSeq"/>, in order.</summary>
    Task<IReadOnlyList<DockerAppRunLog>> ListRunLogsAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct);

    ValueTask AddRunLogAsync(DockerAppRunLog chunk, CancellationToken ct);

    /// <summary>What a run does and the environment its application is in now, untracked; null when missing.</summary>
    Task<(DockerAppRunMode Mode, Guid? EnvironmentId)?> FindRunTargetAsync(Guid workspaceId, Guid runId, CancellationToken ct);

    /// <summary>Compare-and-swap queued → cancelled. False when the worker already claimed it (or it ended).</summary>
    Task<bool> TryCancelQueuedRunAsync(Guid workspaceId, Guid runId, DateTime now, CancellationToken ct);

    /// <summary>The workspace's instance application (<c>role = instance</c>: TimeOps itself), tracked, with its domains; null when none.</summary>
    Task<DockerApp?> FindInstanceAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>The host's proxy application (<c>role = proxy</c>), no tracking; null when none.</summary>
    Task<DockerApp?> FindProxyAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);

    /// <summary>Applications of the host that have domains, tracked (route sync).</summary>
    Task<IReadOnlyList<DockerApp>> ListWithDomainsOnHostAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);

    /// <summary>An application of the host other than <paramref name="exceptAppId"/> has domains (proxy delete check).</summary>
    Task<bool> HostHasDomainsAsync(Guid workspaceId, Guid dockerHostId, Guid? exceptAppId, CancellationToken ct);

    Task<int> CountDomainsOnHostAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);

    /// <summary>The application already routing hostname + path on the host (another domain than <paramref name="exceptDomainId"/>); null when free.</summary>
    Task<string?> FindDomainOwnerAsync(Guid workspaceId, Guid dockerHostId, string hostname, string path, Guid? exceptDomainId, CancellationToken ct);

    /// <summary>Names of the applications on other Docker hosts of the workspace using the hostname (a warning, not an error).</summary>
    Task<IReadOnlyList<string>> ListHostnameUsersElsewhereAsync(Guid workspaceId, Guid dockerHostId, string hostname, CancellationToken ct);

    /// <summary>Domains of every Docker application of the workspace (one page, no tracking) and the total.</summary>
    Task<(IReadOnlyList<DockerDomainListItem> Items, int Total)> ListDomainsAsync(Guid workspaceId, DockerDomainFilter filter, int skip, int take,
        CancellationToken ct);

    /// <summary>Every domain of the host's deployed applications → pending (after the proxy was applied or uninstalled).</summary>
    Task<int> MarkHostDomainsPendingAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);

    /// <summary>Every domain of the application → <paramref name="status"/> (after its apply or uninstall run).</summary>
    Task<int> MarkAppDomainsAsync(Guid workspaceId, Guid appId, DomainRouteStatus status, CancellationToken ct);

    /// <summary>
    /// A user's domain save; false when the hostname + path unique index refused it (a concurrent save won). A changed
    /// <c>change_token</c> (another save of the same domain) is not caught: the Api answers it as a concurrency conflict.
    /// </summary>
    Task<bool> TrySaveDomainsAsync(CancellationToken ct);

    /// <summary>The route sync's results; false when a user changed a domain meanwhile (the next round picks it up).</summary>
    Task<bool> TrySaveRouteResultsAsync(CancellationToken ct);

    // Worker (all workspaces; ids only, documented exception to workspace scoping):

    /// <summary>(workspace id, host id) of every Docker host with a pending domain: the route sync worker.</summary>
    Task<IReadOnlyList<(Guid WorkspaceId, Guid HostId)>> ListHostsWithPendingRoutesAsync(CancellationToken ct);

    /// <summary>
    /// (workspace id, host id) of every Docker host with a routed HTTPS domain whose certificate is due a probe: pending (every
    /// round), never probed, checked before <paramref name="retryBefore"/> while not checkable, or before
    /// <paramref name="recheckBefore"/> otherwise. The certificate worker.
    /// </summary>
    Task<IReadOnlyList<(Guid WorkspaceId, Guid HostId)>> ListHostsWithDueCertificatesAsync(DateTime retryBefore, DateTime recheckBefore,
        CancellationToken ct);

    Task<IReadOnlyList<Guid>> ListQueuedRunIdsAsync(CancellationToken ct);

    /// <summary>Running runs whose lease expired become interrupted. Returns how many.</summary>
    Task<int> InterruptExpiredRunsAsync(DateTime now, CancellationToken ct);

    /// <summary>
    /// Queued → running, only while the host has no running run nor an older queued run, and its server no queued or running
    /// provisioning run.
    /// </summary>
    Task<bool> TryClaimRunAsync(Guid runId, string ownerId, DateTime leaseUntil, DateTime now, CancellationToken ct);

    Task<bool> RenewRunLeaseAsync(Guid runId, string ownerId, DateTime leaseUntil, CancellationToken ct);

    /// <summary>The run to execute (after a claim), tracked.</summary>
    Task<DockerAppRun?> FindRunForExecutionAsync(Guid runId, CancellationToken ct);
}
