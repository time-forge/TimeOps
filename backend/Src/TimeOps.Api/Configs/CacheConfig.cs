using TimeOps.Caching;

namespace TimeOps.Api.Configs;

/// <summary>
/// The application cache (<c>Cache:Provider</c> = <c>memory</c> (default) | <c>redis</c>, <c>Cache:Redis:ConnectionString</c>):
/// read once at start; an invalid setting stops the start with what to set. Host configuration, not a runtime setting.
/// </summary>
internal static class CacheConfig
{
    public static IServiceCollection AddTimeOpsCache(this IServiceCollection services, IConfiguration configuration) =>
        services.AddTimeOpsCaching(configuration.GetSection(CacheOptions.Section).Get<CacheOptions>() ?? new CacheOptions());
}
