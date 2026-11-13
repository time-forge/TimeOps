using System.Collections.Concurrent;

namespace TimeOps.Sources.Cache;

/// <summary>
/// Exclusive access to one cache entry: a process-wide semaphore per lock file (threads) plus an exclusive file lock
/// (other processes, e.g. two CLI commands sharing the cache). The lock file is never deleted.
/// </summary>
internal sealed class RepositoryLock : IAsyncDisposable
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Semaphores = new(StringComparer.Ordinal);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(200);
    private const string BusyMessage = "The repository cache is busy; try again.";

    private readonly SemaphoreSlim _semaphore;
    private FileStream? _file;

    private RepositoryLock(SemaphoreSlim semaphore, FileStream file)
    {
        _semaphore = semaphore;
        _file = file;
    }

    public static async Task<RepositoryLock> AcquireAsync(string lockFile, TimeSpan wait, CancellationToken ct)
    {
        var semaphore = Semaphores.GetOrAdd(lockFile, _ => new SemaphoreSlim(1, 1));
        var waited = System.Diagnostics.Stopwatch.StartNew();
        if (!await semaphore.WaitAsync(wait, ct)) throw Busy();
        try
        {
            while (true)
            {
                var file = TryOpen(lockFile);
                if (file is not null) return new RepositoryLock(semaphore, file);
                if (waited.Elapsed >= wait) throw Busy();
                await Task.Delay(RetryDelay, ct);
            }
        }
        catch
        {
            semaphore.Release();
            throw;
        }
    }

    /// <summary>Null when someone holds the lock (prune skips such entries).</summary>
    public static RepositoryLock? TryAcquire(string lockFile)
    {
        var semaphore = Semaphores.GetOrAdd(lockFile, _ => new SemaphoreSlim(1, 1));
        if (!semaphore.Wait(0)) return null;
        var file = TryOpen(lockFile);
        if (file is not null) return new RepositoryLock(semaphore, file);
        semaphore.Release();
        return null;
    }

    public ValueTask DisposeAsync()
    {
        var file = Interlocked.Exchange(ref _file, null);
        if (file is null) return ValueTask.CompletedTask;
        file.Dispose();
        _semaphore.Release();
        return ValueTask.CompletedTask;
    }

    private static FileStream? TryOpen(string lockFile)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(lockFile)!);
            return new FileStream(lockFile, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static SourceException Busy() => new(SourceErrorKind.TimedOut, BusyMessage);
}
