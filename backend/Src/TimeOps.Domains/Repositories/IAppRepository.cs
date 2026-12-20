using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

/// <summary>
/// Applications list filter and order; null = any. <see cref="Search"/> is lowercase and matches the name or namespace.
/// <see cref="SortBy"/> is a property name (first letter case-insensitive); null = <see cref="App.Name"/>.
/// </summary>
/// <summary>Where an application is installed and which environment labels it (environment rules and counts).</summary>
public sealed record AppPlacement(Guid AppId, Guid ClusterId, string Namespace, Guid? EnvironmentId);

public sealed record AppFilter(Guid? ClusterId, string? Search, string? SortBy = null, bool Descending = false, Guid? EnvironmentId = null);

/// <summary>Application runs filter; <see cref="Search"/> (lowercase) matches the application name. Default order: queued at, newest first.</summary>
public sealed record AppRunFilter(Guid? AppId, RunStatus? Status, AppRunMode? Mode, string? Search, string? SortBy = null, bool Descending = true);

/// <summary>Applications with their runs and run logs (runs are children for repository purposes).</summary>
public interface IAppRepository : IRepository<App>
{
    /// <summary>
    /// (workspace id, app id, deployed = has an inventory) of every application, all workspaces: the health worker checks
    /// the deployed ones and keeps the records of all (a "not deployed" record from a page check stays).
    /// </summary>
    Task<IReadOnlyList<(Guid WorkspaceId, Guid AppId, bool Deployed)>> ListHealthTargetsAsync(CancellationToken ct);

    /// <summary>Tracked; null when missing or in another workspace.</summary>
    Task<App?> FindAsync(Guid workspaceId, Guid appId, CancellationToken ct);

    /// <summary>In <see cref="AppFilter.SortBy"/> order (then id): the page after <paramref name="skip"/> and the total.</summary>
    Task<(IReadOnlyList<App> Items, int Total)> ListAsync(Guid workspaceId, AppFilter filter, int skip, int take, CancellationToken ct);

    /// <summary>Every application of the workspace named exactly <paramref name="name"/> (one per cluster + namespace).</summary>
    Task<IReadOnlyList<App>> ListByNameAsync(Guid workspaceId, string name, CancellationToken ct);

    Task<bool> NameExistsAsync(Guid workspaceId, Guid clusterId, string @namespace, string name, Guid? exceptAppId, CancellationToken ct);

    /// <summary>Names of the workspace's applications among <paramref name="appIds"/> (missing ids are left out); no tracking.</summary>
    Task<IReadOnlyDictionary<Guid, string>> ListNamesAsync(Guid workspaceId, IReadOnlyCollection<Guid> appIds, CancellationToken ct);

    /// <summary>The repository URL of every Helm-repository application of the workspace (one entry per application).</summary>
    Task<IReadOnlyList<string>> ListHelmRepoUrlsAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>Adds and saves; false when another active run on the same cluster won the race (unique index).</summary>
    Task<bool> TryAddRunAsync(AppRun run, CancellationToken ct);

    /// <summary>Tracked; null when missing or in another workspace.</summary>
    Task<AppRun?> FindRunAsync(Guid workspaceId, Guid runId, CancellationToken ct);

    Task<(IReadOnlyList<AppRun> Items, int Total)> ListRunsAsync(Guid workspaceId, AppRunFilter filter, int skip, int take, CancellationToken ct);

    /// <summary>The queued or running application run on the cluster, if any (no tracking).</summary>
    Task<AppRun?> FindActiveRunOnClusterAsync(Guid workspaceId, Guid clusterId, CancellationToken ct);

    /// <summary>Applications whose source, managed Secret or last applied render references the secret <paramref name="name"/>; no tracking.</summary>
    Task<IReadOnlyList<App>> ListUsingSecretAsync(Guid workspaceId, string name, CancellationToken ct);

    /// <summary>Applications whose source or last applied render references the variable <paramref name="name"/>; no tracking.</summary>
    Task<IReadOnlyList<App>> ListUsingVariableAsync(Guid workspaceId, string name, CancellationToken ct);

    /// <summary>Applications attaching the variable group, ordered by name; no tracking.</summary>
    Task<IReadOnlyList<App>> ListAttachingGroupAsync(Guid workspaceId, Guid groupId, CancellationToken ct);

    /// <summary>Every application's place and environment (one query for the environments page).</summary>
    Task<IReadOnlyList<AppPlacement>> ListPlacementsAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>Names of the applications whose Git source is the repository (delete check), by name.</summary>
    Task<IReadOnlyList<string>> ListNamesUsingSourceRepositoryAsync(Guid workspaceId, Guid repositoryId, CancellationToken ct);

    /// <summary>
    /// Worker-side (no workspace id): the run is queued or running. The source cache asks it before deleting a run's
    /// work directory.
    /// </summary>
    Task<bool> IsRunActiveAsync(Guid runId, CancellationToken ct);

    /// <summary>The application's last apply run that succeeded (newest first), if any; no tracking.</summary>
    Task<AppRun?> FindLastSuccessfulApplyAsync(Guid workspaceId, Guid appId, CancellationToken ct);

    /// <summary>
    /// <c>variable_values_json</c> of the application's last <paramref name="limit"/> apply runs that recorded one, whatever
    /// their result (newest first), without <paramref name="exceptRunId"/>.
    /// </summary>
    Task<IReadOnlyList<string>> ListRecentVariableValuesAsync(Guid workspaceId, Guid appId, Guid exceptRunId, int limit, CancellationToken ct);

    /// <summary>The application has a queued or running run.</summary>
    Task<bool> HasActiveRunAsync(Guid workspaceId, Guid appId, CancellationToken ct);

    /// <summary>An application run is active on a cluster the server is a node of.</summary>
    Task<bool> HasActiveRunForServerAsync(Guid workspaceId, Guid serverId, CancellationToken ct);

    /// <summary>Stored log chunks containing lines after <paramref name="afterSeq"/>, in order.</summary>
    Task<IReadOnlyList<AppRunLog>> ListRunLogsAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct);

    ValueTask AddRunLogAsync(AppRunLog chunk, CancellationToken ct);

    /// <summary>What a run does and the environment its application is in now, untracked; null when missing.</summary>
    Task<(AppRunMode Mode, Guid? EnvironmentId)?> FindRunTargetAsync(Guid workspaceId, Guid runId, CancellationToken ct);

    /// <summary>Compare-and-swap queued → cancelled. False when the worker already claimed it (or it ended).</summary>
    Task<bool> TryCancelQueuedRunAsync(Guid workspaceId, Guid runId, DateTime now, CancellationToken ct);

    // Worker (all workspaces; ids only, documented exception to workspace scoping):

    Task<IReadOnlyList<Guid>> ListQueuedRunIdsAsync(CancellationToken ct);

    /// <summary>Running runs whose lease expired become interrupted. Returns how many.</summary>
    Task<int> InterruptExpiredRunsAsync(DateTime now, CancellationToken ct);

    Task<bool> TryClaimRunAsync(Guid runId, string ownerId, DateTime leaseUntil, DateTime now, CancellationToken ct);

    Task<bool> RenewRunLeaseAsync(Guid runId, string ownerId, DateTime leaseUntil, CancellationToken ct);

    /// <summary>The run to execute (after a claim), tracked.</summary>
    Task<AppRun?> FindRunForExecutionAsync(Guid runId, CancellationToken ct);

}
