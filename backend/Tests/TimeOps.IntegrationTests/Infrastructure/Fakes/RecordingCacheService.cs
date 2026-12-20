using System.Collections.Concurrent;
using TimeOps.Caching;

namespace TimeOps.IntegrationTests.Infrastructure.Fakes;

/// <summary>
/// Records every <see cref="ICacheService.GetOrCreateAsync{T}"/> (key and entry), then hands it to the Api's real cache, so
/// tests check what is cached and for how long without a clock, and caching itself still runs for real.
/// </summary>
public sealed class RecordingCacheService : ICacheService
{
    private ICacheService? _inner;

    public ConcurrentQueue<(string Key, CacheEntry Entry)> Reads { get; } = new();

    /// <summary>Set once by the factory when the Api builds its services.</summary>
    public ICacheService Wrap(ICacheService inner)
    {
        _inner = inner;
        return this;
    }

    private ICacheService Inner => _inner ?? throw new InvalidOperationException("The Api has not built its cache yet.");

    public ValueTask<T> GetOrCreateAsync<T>(string key, Func<CancellationToken, ValueTask<T>> factory, CacheEntry entry, CancellationToken ct)
    {
        Reads.Enqueue((key, entry));
        return Inner.GetOrCreateAsync(key, factory, entry, ct);
    }

    public ValueTask RemoveAsync(string key, CancellationToken ct) => Inner.RemoveAsync(key, ct);

    public ValueTask RemoveByTagAsync(string tag, CancellationToken ct) => Inner.RemoveByTagAsync(tag, ct);
}
