using Microsoft.Extensions.DependencyInjection;

namespace TimeOps.Caching;

public static class CachingSetup
{
    /// <summary>
    /// Registers <see cref="ICacheService"/> for the chosen provider (memory by default). Invalid options throw: the host
    /// validates them at start too (<c>ValidateOnStart</c>), so a bad setting never starts.
    /// </summary>
    public static IServiceCollection AddTimeOpsCaching(this IServiceCollection services, CacheOptions options)
    {
        if (options.Problem() is { } problem) throw new InvalidOperationException(problem);
        if (options.Provider == CacheProviders.Redis)
            services.AddStackExchangeRedisCache(redis =>
            {
                redis.Configuration = options.Redis.ConnectionString;
                redis.InstanceName = options.Redis.InstanceName;
            });
        services.AddHybridCache();
        services.AddSingleton<ICacheService, HybridCacheService>();
        return services;
    }
}
