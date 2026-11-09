namespace TimeOps.Infra.Services.Auth;

/// <summary>
/// Serializes first-run setup inside the process so two concurrent requests cannot both create "the first" user.
/// Singleton. Enough because the Api runs as a single instance on SQLite; Postgres deployments with several replicas
/// would also need a database-level guard.
/// </summary>
public sealed class SetupLock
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
