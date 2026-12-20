namespace TimeOps.Caching;

/// <summary>
/// The application cache. Callers depend on this, never on the cache library (HybridCache today: memory, or memory +
/// Redis), so the library can change without touching them. Cached values must be immutable records that serialize with
/// System.Text.Json: with Redis they leave the process.
/// </summary>
public interface ICacheService
{
    /// <summary>
    /// The cached value for <paramref name="key"/>, or the factory's result. Concurrent misses for one key run the factory
    /// once; a factory that throws passes its error on to every caller and caches nothing.
    /// </summary>
    ValueTask<T> GetOrCreateAsync<T>(string key, Func<CancellationToken, ValueTask<T>> factory, CacheEntry entry, CancellationToken ct);

    ValueTask RemoveAsync(string key, CancellationToken ct);

    /// <summary>Removes every entry created with <paramref name="tag"/>.</summary>
    ValueTask RemoveByTagAsync(string tag, CancellationToken ct);
}

/// <param name="Expiration">Overall lifetime (every level).</param>
/// <param name="LocalExpiration">In-process lifetime; defaults to <paramref name="Expiration"/>.</param>
/// <param name="Tags">Tags for <see cref="ICacheService.RemoveByTagAsync"/>.</param>
public sealed record CacheEntry(TimeSpan Expiration, TimeSpan? LocalExpiration = null, IReadOnlyCollection<string>? Tags = null);
