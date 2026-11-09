namespace TimeOps.Infra.Services.Auth;

/// <summary>
/// A process-wide mutex (singleton). Enough because the Api runs as a single instance on SQLite; several replicas on
/// Postgres would also need a database-level guard (docs/database.md "Users").
/// </summary>
public abstract class ProcessLock
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    public async Task<IDisposable> AcquireAsync(CancellationToken ct)
    {
        await _semaphore.WaitAsync(ct);
        return new Releaser(_semaphore);
    }

    private sealed class Releaser(SemaphoreSlim semaphore) : IDisposable
    {
        public void Dispose() => semaphore.Release();
    }
}

/// <summary>Two concurrent setup requests cannot both create "the first" user.</summary>
public sealed class SetupLock : ProcessLock;

/// <summary>
/// Serializes password checks: concurrent wrong attempts would otherwise race on Identity's concurrency stamp and lose
/// failure increments, so a burst of guesses could bypass the lockout. Also caps sign-in throughput (one hash at a
/// time), which slows down password guessing.
/// </summary>
public sealed class LoginLock : ProcessLock;
