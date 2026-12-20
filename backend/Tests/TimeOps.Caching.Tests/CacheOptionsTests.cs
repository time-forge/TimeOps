using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace TimeOps.Caching.Tests;

/// <summary>Which cache runs: memory by default, memory + Redis when the host chooses it; bad settings are named.</summary>
public sealed class CacheOptionsTests
{
    [Fact]
    public void Default_IsMemory_AndValid()
    {
        var options = new CacheOptions();

        Assert.Equal(CacheProviders.Memory, options.Provider);
        Assert.Null(options.Problem());
    }

    [Fact]
    public void Redis_WithoutConnectionString_IsAProblem()
    {
        var options = new CacheOptions { Provider = CacheProviders.Redis };

        Assert.Contains("Cache:Redis:ConnectionString", options.Problem(), StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownProvider_IsAProblem()
    {
        var options = new CacheOptions { Provider = "memcached" };

        Assert.Contains("memory", options.Problem(), StringComparison.Ordinal);
    }

    [Fact]
    public void Problem_NeverQuotesTheConnectionString()
    {
        var options = new CacheOptions { Provider = "nope", Redis = new RedisCacheSettings { ConnectionString = "redis:6379,password=s3cr3t" } };

        Assert.DoesNotContain("s3cr3t", options.Problem(), StringComparison.Ordinal);
    }

    [Fact]
    public void AddTimeOpsCaching_Memory_RegistersNoDistributedLevel()
    {
        using var provider = new ServiceCollection().AddTimeOpsCaching(new CacheOptions()).BuildServiceProvider();

        Assert.NotNull(provider.GetRequiredService<ICacheService>());
        Assert.Null(provider.GetService<IDistributedCache>());
    }

    [Fact]
    public void AddTimeOpsCaching_Redis_RegistersRedisAsTheSecondLevel()
    {
        var options = new CacheOptions { Provider = CacheProviders.Redis, Redis = new RedisCacheSettings { ConnectionString = "localhost:6379" } };
        using var provider = new ServiceCollection().AddTimeOpsCaching(options).BuildServiceProvider();

        Assert.IsAssignableFrom<RedisCache>(provider.GetRequiredService<IDistributedCache>());
        Assert.NotNull(provider.GetRequiredService<ICacheService>());
    }

    [Fact]
    public void AddTimeOpsCaching_InvalidOptions_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => new ServiceCollection().AddTimeOpsCaching(new CacheOptions { Provider = CacheProviders.Redis }));
    }
}
