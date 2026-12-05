using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

/// <summary>Docker applications list filter; <see cref="Search"/> (lowercase) matches the name. Default order: name.</summary>
public sealed record DockerAppFilter(Guid? DockerHostId, string? Search, string? SortBy = null, bool Descending = false);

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

    /// <summary>Number of applications per Docker host of the workspace (hosts without any are left out).</summary>
    Task<IReadOnlyDictionary<Guid, int>> CountByHostAsync(Guid workspaceId, CancellationToken ct);

    /// <summary>The host has applications (host delete check).</summary>
    Task<bool> HasAppsOnHostAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);

    /// <summary>Docker applications attaching the secret group, ordered by name; no tracking.</summary>
    Task<IReadOnlyList<DockerApp>> ListAttachingGroupAsync(Guid workspaceId, Guid groupId, CancellationToken ct);

    /// <summary>Docker applications whose compose file references the secret <paramref name="name"/>; no tracking.</summary>
    Task<IReadOnlyList<DockerApp>> ListUsingSecretAsync(Guid workspaceId, string name, CancellationToken ct);

    /// <summary>Adds and saves; false when another active run on the same host won the race (unique index).</summary>
    Task<bool> TryAddRunAsync(DockerAppRun run, CancellationToken ct);

    /// <summary>Tracked; null when missing or in another workspace.</summary>
    Task<DockerAppRun?> FindRunAsync(Guid workspaceId, Guid runId, CancellationToken ct);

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

    /// <summary>Compare-and-swap queued → cancelled. False when the worker already claimed it (or it ended).</summary>
    Task<bool> TryCancelQueuedRunAsync(Guid workspaceId, Guid runId, DateTime now, CancellationToken ct);

    // Worker (all workspaces; ids only, documented exception to workspace scoping):

    Task<IReadOnlyList<Guid>> ListQueuedRunIdsAsync(CancellationToken ct);

    /// <summary>Running runs whose lease expired become interrupted. Returns how many.</summary>
    Task<int> InterruptExpiredRunsAsync(DateTime now, CancellationToken ct);

    Task<bool> TryClaimRunAsync(Guid runId, string ownerId, DateTime leaseUntil, DateTime now, CancellationToken ct);

    Task<bool> RenewRunLeaseAsync(Guid runId, string ownerId, DateTime leaseUntil, CancellationToken ct);

    /// <summary>The run to execute (after a claim), tracked.</summary>
    Task<DockerAppRun?> FindRunForExecutionAsync(Guid runId, CancellationToken ct);
}
