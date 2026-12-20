using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace TimeOps.Caching.Tests;

/// <summary><see cref="ICacheService"/> on the real HybridCache (memory level): hits, single flight, remove, tags.</summary>
public sealed class HybridCacheServiceTests : IDisposable
{
    private static readonly CacheEntry Minute = new(TimeSpan.FromMinutes(1));
    private readonly ServiceProvider _provider = new ServiceCollection().AddTimeOpsCaching(new CacheOptions()).BuildServiceProvider();
    private ICacheService Cache => _provider.GetRequiredService<ICacheService>();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetOrCreate_SecondCall_ReturnsTheCachedValue()
    {
        var calls = 0;
        ValueTask<string> Factory(CancellationToken _) => ValueTask.FromResult($"value-{++calls}");

        var first = await Cache.GetOrCreateAsync("k", Factory, Minute, Ct);
        var second = await Cache.GetOrCreateAsync("k", Factory, Minute, Ct);

        Assert.Equal("value-1", first);
        Assert.Equal("value-1", second);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task GetOrCreate_ConcurrentMisses_RunTheFactoryOnce()
    {
        var calls = 0;
        var gate = new TaskCompletionSource();
        async ValueTask<int> Factory(CancellationToken _)
        {
            Interlocked.Increment(ref calls);
            await gate.Task;
            return 7;
        }

        var reads = Enumerable.Range(0, 5).Select(_ => Cache.GetOrCreateAsync("same", Factory, Minute, Ct).AsTask()).ToList();
        gate.SetResult();

        Assert.All(await Task.WhenAll(reads), v => Assert.Equal(7, v));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task GetOrCreate_FactoryThrows_PassesTheErrorOn_AndCachesNothing()
    {
        await Assert.ThrowsAsync<IOException>(() =>
            Cache.GetOrCreateAsync<string>("fails", _ => throw new IOException("host down"), Minute, Ct).AsTask());

        Assert.Equal("ok", await Cache.GetOrCreateAsync("fails", _ => ValueTask.FromResult("ok"), Minute, Ct));
    }

    [Fact]
    public async Task Remove_ForgetsTheKey()
    {
        await Cache.GetOrCreateAsync("k", _ => ValueTask.FromResult(1), Minute, Ct);

        await Cache.RemoveAsync("k", Ct);

        Assert.Equal(2, await Cache.GetOrCreateAsync("k", _ => ValueTask.FromResult(2), Minute, Ct));
    }

    [Fact]
    public async Task RemoveByTag_ForgetsEveryEntryOfTheTag_Only()
    {
        var tagged = Minute with { Tags = ["host-1"] };
        await Cache.GetOrCreateAsync("a", _ => ValueTask.FromResult(1), tagged, Ct);
        await Cache.GetOrCreateAsync("b", _ => ValueTask.FromResult(1), tagged, Ct);
        await Cache.GetOrCreateAsync("c", _ => ValueTask.FromResult(1), Minute, Ct);

        await Cache.RemoveByTagAsync("host-1", Ct);

        Assert.Equal(2, await Cache.GetOrCreateAsync("a", _ => ValueTask.FromResult(2), Minute, Ct));
        Assert.Equal(2, await Cache.GetOrCreateAsync("b", _ => ValueTask.FromResult(2), Minute, Ct));
        Assert.Equal(1, await Cache.GetOrCreateAsync("c", _ => ValueTask.FromResult(2), Minute, Ct));
    }

    public void Dispose() => _provider.Dispose();
}
