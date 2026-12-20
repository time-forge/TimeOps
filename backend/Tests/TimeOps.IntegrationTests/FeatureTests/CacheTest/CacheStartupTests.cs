using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Caching;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.CacheTest;

/// <summary>The host's cache setting: memory unless chosen otherwise, and a bad choice stops the start with what to set.</summary>
public sealed class CacheStartupTests(TimeOpsApiFactory api) : IClassFixture<TimeOpsApiFactory>
{
    private const string ProviderSetting = $"{CacheOptions.Section}:{nameof(CacheOptions.Provider)}";

    [Fact]
    public void Start_WithoutCacheSettings_UsesMemoryOnly()
    {
        Assert.NotNull(api.Services.GetRequiredService<ICacheService>());
        Assert.Null(api.Services.GetService<Microsoft.Extensions.Caching.Distributed.IDistributedCache>());
    }

    [Fact]
    public async Task Start_RedisWithoutConnectionString_Fails()
    {
        await using var redis = new SettingApiFactory(ProviderSetting, CacheProviders.Redis);

        var error = Assert.ThrowsAny<Exception>(() => redis.CreateClient());

        Assert.Contains("Cache:Redis:ConnectionString", error.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Start_UnknownProvider_Fails()
    {
        await using var unknown = new SettingApiFactory(ProviderSetting, "disk");

        var error = Assert.ThrowsAny<Exception>(() => unknown.CreateClient());

        Assert.Contains(ProviderSetting, error.ToString(), StringComparison.Ordinal);
    }

    private sealed class SettingApiFactory(string key, string value) : TimeOpsApiFactory
    {
        protected override bool DropsDatabaseOnDispose => false;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting(key, value);
        }
    }
}
