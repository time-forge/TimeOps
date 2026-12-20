using Microsoft.Extensions.Caching.Hybrid;

namespace TimeOps.Caching;

/// <summary>
/// <see cref="ICacheService"/> on HybridCache: an in-process level always, plus Redis as the second level when the host
/// chose it (HybridCache uses the registered <c>IDistributedCache</c>). Stampede protection and tags come from HybridCache.
/// The only class that knows the library.
/// </summary>
internal sealed class HybridCacheService(HybridCache cache) : ICacheService
{
    public ValueTask<T> GetOrCreateAsync<T>(string key, Func<CancellationToken, ValueTask<T>> factory, CacheEntry entry, CancellationToken ct) =>
        cache.GetOrCreateAsync(key, factory, static (f, token) => f(token),
            new HybridCacheEntryOptions { Expiration = entry.Expiration, LocalCacheExpiration = entry.LocalExpiration ?? entry.Expiration },
            entry.Tags, ct);

    public ValueTask RemoveAsync(string key, CancellationToken ct) => cache.RemoveAsync(key, ct);

    public ValueTask RemoveByTagAsync(string tag, CancellationToken ct) => cache.RemoveByTagAsync(tag, ct);
}
