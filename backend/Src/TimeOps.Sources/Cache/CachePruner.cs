using TimeOps.Sources.Git;
using TimeOps.Sources.Snapshots;

namespace TimeOps.Sources.Cache;

/// <summary>The three cleanup levels after per-snapshot dispose: abandoned work directories, old entries, size cap (LRU).</summary>
internal sealed class CachePruner(SourcesOptions options, GitRunner git, TimeProvider time)
{
    private static readonly TimeSpan GcInterval = TimeSpan.FromDays(1);
    private const string GitDir = "--git-dir";
    private const string Gc = "gc";
    private const string PruneNow = "--prune=now";
    private const string Quiet = "--quiet";

    private sealed record Entry(string Key, string Dir, long Size, DateTime LastUsedAt, CacheEntryInfo? Info);

    public async Task<PruneResult> PruneAsync(Func<WorkOwner, CancellationToken, Task<bool>> isOwnerActive, CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        var workDeleted = await PruneWorkAsync(isOwnerActive, now, ct);

        var evicted = 0;
        var skipped = 0;
        long freed = 0;
        var kept = new List<Entry>();
        foreach (var entry in ListEntries())
        {
            if (now - entry.LastUsedAt <= TimeSpan.FromDays(options.CacheMaxAgeDays))
            {
                kept.Add(entry);
                continue;
            }
            if (TryDelete(entry))
            {
                evicted++;
                freed += entry.Size;
            }
            else
            {
                skipped++;
                kept.Add(entry);
            }
        }

        var total = kept.Sum(e => e.Size);
        foreach (var entry in kept.OrderBy(e => e.LastUsedAt).ToList())
        {
            if (total <= options.CacheMaxBytes) break;
            if (!TryDelete(entry))
            {
                skipped++;
                continue;
            }
            evicted++;
            freed += entry.Size;
            total -= entry.Size;
            kept.Remove(entry);
        }

        foreach (var entry in kept.Where(e => e.Info is not null && (e.Info.LastGcAt is null || now - e.Info.LastGcAt > GcInterval)))
            await GcAsync(entry, now, ct);

        return new PruneResult(workDeleted, evicted, skipped, freed);
    }

    public async Task RemoveAsync(string key, CancellationToken ct)
    {
        var dir = CacheLayout.RepoDir(options, key);
        if (!Directory.Exists(dir)) return;
        await using var held = await RepositoryLock.AcquireAsync(CacheLayout.LockFile(options, key), LockWait, ct);
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
    }

    public async Task RemoveScopeAsync(string scope, CancellationToken ct)
    {
        foreach (var entry in ListEntries().Where(e => e.Info?.Scope == scope))
            await RemoveAsync(entry.Key, ct);
    }

    private TimeSpan LockWait => TimeSpan.FromSeconds(options.CommandTimeoutSeconds * 2);

    private async Task<int> PruneWorkAsync(Func<WorkOwner, CancellationToken, Task<bool>> isOwnerActive, DateTime now, CancellationToken ct)
    {
        var root = CacheLayout.WorkRoot(options);
        if (!Directory.Exists(root)) return 0;
        var deleted = 0;
        foreach (var dir in Directory.GetDirectories(root))
        {
            var owner = await OwnerFile.TryReadAsync(dir, ct);
            var abandoned = owner is null
                || now - owner.Value.CreatedAt > TimeSpan.FromHours(options.MaxWorkAgeHours)
                || !await isOwnerActive(owner.Value.Owner, ct);
            if (!abandoned) continue;
            try
            {
                Directory.Delete(dir, recursive: true);
                deleted++;
            }
            catch (DirectoryNotFoundException)
            {
                // Disposed meanwhile.
            }
        }
        return deleted;
    }

    private List<Entry> ListEntries()
    {
        var root = CacheLayout.ReposDir(options);
        if (!Directory.Exists(root)) return [];
        return [.. Directory.GetDirectories(root).Select(dir =>
        {
            var info = CacheEntryInfo.TryRead(dir);
            var size = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length);
            // No info: never finished a fetch (or broken); oldest possible, unless its lock is held.
            return new Entry(Path.GetFileName(dir), dir, size, info?.LastUsedAt ?? DateTime.MinValue, info);
        })];
    }

    private bool TryDelete(Entry entry)
    {
        var held = RepositoryLock.TryAcquire(CacheLayout.LockFile(options, entry.Key));
        if (held is null) return false;
        try
        {
            Directory.Delete(entry.Dir, recursive: true);
            return true;
        }
        finally
        {
            held.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private async Task GcAsync(Entry entry, DateTime now, CancellationToken ct)
    {
        var held = RepositoryLock.TryAcquire(CacheLayout.LockFile(options, entry.Key));
        if (held is null) return;
        await using (held)
        {
            await git.RunAsync([GitDir, entry.Dir, Gc, PruneNow, Quiet], new GitCall(null, null, SourceCredentials.None), ct);
            (entry.Info! with { LastGcAt = now }).Write(entry.Dir);
        }
    }
}
