using TimeOps.Domains.Entities;
using TimeOps.EfCore.Extensions.Repos.Abstractions;

namespace TimeOps.Domains.Repositories;

/// <summary>Builds list filter. Default order: queued at, newest first.</summary>
public sealed record BuildRunFilter(Guid? RepositoryId, Guid? DockerHostId, RunStatus? Status, string? SortBy = null, bool Descending = true);

/// <summary>Builds and their log chunks (logs are children of the build).</summary>
public interface IBuildRunRepository : IRepository<BuildRun>
{
    /// <summary>Saves at once; false when another build is active on the same Docker host (filtered unique index).</summary>
    Task<bool> TryAddAsync(BuildRun run, CancellationToken ct);

    /// <summary>Tracked; null when missing or in another workspace.</summary>
    Task<BuildRun?> FindAsync(Guid workspaceId, Guid runId, CancellationToken ct);

    Task<(IReadOnlyList<BuildRun> Items, int Total)> ListAsync(Guid workspaceId, BuildRunFilter filter, int skip, int take, CancellationToken ct);

    /// <summary>The queued or running build on a Docker host, if any (untracked).</summary>
    Task<BuildRun?> FindActiveOnHostAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct);

    /// <summary>
    /// The tags successful builds of <paramref name="imageName"/> gave on a Docker host (distinct): the only tags the image
    /// cleanup may remove (a tag a person added is never one).
    /// </summary>
    Task<IReadOnlyList<string>> ListBuiltTagsAsync(Guid workspaceId, Guid dockerHostId, string imageName, CancellationToken ct);

    Task<IReadOnlyList<BuildRunLog>> ListLogsAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct);

    ValueTask AddLogAsync(BuildRunLog chunk, CancellationToken ct);

    /// <summary>A queued build becomes cancelled (compare-and-swap); false when it is no longer queued.</summary>
    Task<bool> TryCancelQueuedAsync(Guid workspaceId, Guid runId, DateTime now, CancellationToken ct);

    // Worker methods (no workspace id: by run id after a claim, or across workspaces returning ids only).

    Task<IReadOnlyList<Guid>> ListQueuedIdsAsync(CancellationToken ct);

    /// <summary>Running builds whose lease expired become interrupted. Returns how many.</summary>
    Task<int> InterruptExpiredAsync(DateTime now, CancellationToken ct);

    Task<bool> TryClaimAsync(Guid runId, string ownerId, DateTime leaseUntil, DateTime now, CancellationToken ct);

    Task<bool> RenewLeaseAsync(Guid runId, string ownerId, DateTime leaseUntil, CancellationToken ct);

    /// <summary>Tracked, by id only (after a claim).</summary>
    Task<BuildRun?> FindForExecutionAsync(Guid runId, CancellationToken ct);

    /// <summary>The source cache's owner check: true while the build is queued or running.</summary>
    Task<bool> IsActiveAsync(Guid runId, CancellationToken ct);
}
