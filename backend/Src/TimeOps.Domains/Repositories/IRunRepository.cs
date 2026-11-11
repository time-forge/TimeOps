using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

/// <summary>
/// Runs list filter and order; null = any. <see cref="Search"/> is lowercase and matches the profile or server name.
/// <see cref="SortBy"/> is a property name (first letter case-insensitive); null = <see cref="ProvisionRun.QueuedAt"/>.
/// </summary>
public sealed record RunFilter(RunStatus? Status, bool? CheckMode, string? Search, string? SortBy = null, bool Descending = true);

public interface IRunRepository : IRepository<ProvisionRun>
{
    /// <summary>Tracked; null when missing or in another workspace.</summary>
    Task<ProvisionRun?> FindAsync(Guid workspaceId, Guid runId, CancellationToken ct);

    /// <summary>In <see cref="RunFilter.SortBy"/> order (then id): the runs matching <paramref name="filter"/> after <paramref name="skip"/>, and how many match in all.</summary>
    Task<(IReadOnlyList<ProvisionRun> Items, int Total)> ListAsync(Guid workspaceId, RunFilter filter, int skip, int take,
        CancellationToken ct);

    Task<bool> HasActiveRunAsync(Guid workspaceId, Guid serverId, CancellationToken ct);

    /// <summary>A provisioning run is queued or running on one of the servers (e.g. the nodes of a cluster).</summary>
    Task<bool> HasActiveRunOnServersAsync(Guid workspaceId, IReadOnlyCollection<Guid> serverIds, CancellationToken ct);

    /// <summary>Adds and saves; false when another active run of the server won the race (unique index).</summary>
    Task<bool> TryAddAsync(ProvisionRun run, CancellationToken ct);

    Task<IReadOnlyList<ProvisionRunStep>> ListStepsAsync(Guid workspaceId, Guid runId, CancellationToken ct);

    /// <summary>Stored log chunks containing lines after <paramref name="afterSeq"/>, in order.</summary>
    Task<IReadOnlyList<ProvisionRunLog>> ListLogsAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct);

    ValueTask AddStepAsync(ProvisionRunStep step, CancellationToken ct);

    /// <summary>Compare-and-swap queued → cancelled. False when the worker already claimed it (or it ended).</summary>
    Task<bool> TryCancelQueuedAsync(Guid workspaceId, Guid runId, DateTime now, CancellationToken ct);

    ValueTask AddLogAsync(ProvisionRunLog chunk, CancellationToken ct);

    // Worker (all workspaces; ids only, documented exception to workspace scoping):

    /// <summary>Queued runs, oldest first (re-enqueued on start).</summary>
    Task<IReadOnlyList<Guid>> ListQueuedIdsAsync(CancellationToken ct);

    /// <summary>
    /// Running runs whose lease expired become interrupted, and their still-running steps failed. Returns how many runs.
    /// </summary>
    Task<int> InterruptExpiredAsync(DateTime now, CancellationToken ct);

    /// <summary>Compare-and-swap queued → running for this owner. False when another process took it or it was cancelled.</summary>
    Task<bool> TryClaimAsync(Guid runId, string ownerId, DateTime leaseUntil, DateTime now, CancellationToken ct);

    /// <summary>Extends the lease while this owner still holds the run.</summary>
    Task<bool> RenewLeaseAsync(Guid runId, string ownerId, DateTime leaseUntil, CancellationToken ct);

    /// <summary>The run to execute (after a claim), tracked.</summary>
    Task<ProvisionRun?> FindForExecutionAsync(Guid runId, CancellationToken ct);
}
