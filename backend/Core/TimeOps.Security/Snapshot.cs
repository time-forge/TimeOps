namespace TimeOps.Security;

/// <summary>
/// A value kept in memory so a request never waits for a database: <see cref="Value"/> is the last one loaded. The
/// application reloads it at start, after a change and from time to time (other processes may change it too).
/// </summary>
/// <remarks>To read from a shared cache instead, change only <paramref name="load"/>; readers keep using <see cref="Value"/>.</remarks>
/// <param name="initial">Used until the first load succeeds.</param>
public sealed class Snapshot<T>(T initial, Func<CancellationToken, Task<T>> load) where T : class
{
    /// <summary>
    /// One load at a time: a slow, older read that ends last would otherwise replace the value of a newer one. It orders
    /// this process's reads only; it decides nothing about who does what.
    /// </summary>
    private readonly SemaphoreSlim _loading = new(1, 1);

    private volatile T _value = initial;

    public T Value => _value;

    /// <summary>Loads the value. When it fails, the last value stays and the caller gets the exception.</summary>
    public async Task ReloadAsync(CancellationToken ct)
    {
        await _loading.WaitAsync(ct);
        try
        {
            _value = await load(ct);
        }
        finally
        {
            _loading.Release();
        }
    }
}
