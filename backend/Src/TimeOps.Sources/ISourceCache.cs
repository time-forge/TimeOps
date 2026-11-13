namespace TimeOps.Sources;

/// <summary>Cleanup of the cache and of work directories. Locked entries are skipped, never waited for, by prune.</summary>
public interface ISourceCache
{
    /// <summary>
    /// Deletes work directories whose owner is inactive (asked through <paramref name="isOwnerActive"/>), older than
    /// <see cref="SourcesOptions.MaxWorkAgeHours"/> or without a readable owner; evicts cache entries unused for
    /// <see cref="SourcesOptions.CacheMaxAgeDays"/>, then the least recently used while over <see cref="SourcesOptions.CacheMaxBytes"/>;
    /// runs <c>git gc</c> at most once a day per kept entry.
    /// </summary>
    Task<PruneResult> PruneAsync(Func<WorkOwner, CancellationToken, Task<bool>> isOwnerActive, CancellationToken ct);

    /// <summary>Deletes the cache entry of one repository (the repository was deleted); waits for its lock.</summary>
    Task RemoveAsync(SourceLocation source, CancellationToken ct);

    /// <summary>Deletes every cache entry of a scope (the workspace was deleted); waits for each lock.</summary>
    Task RemoveScopeAsync(string cacheScope, CancellationToken ct);
}

public sealed record PruneResult(int WorkDirsDeleted, int ReposEvicted, int ReposSkippedLocked, long BytesFreed);
