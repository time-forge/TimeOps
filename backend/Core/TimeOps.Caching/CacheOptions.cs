namespace TimeOps.Caching;

/// <summary>The cache kinds a host may choose (<c>Cache:Provider</c>).</summary>
public static class CacheProviders
{
    /// <summary>In-process only (default): nothing to install.</summary>
    public const string Memory = "memory";

    /// <summary>In-process first, then a shared Redis: replicas share what one of them read.</summary>
    public const string Redis = "redis";
}

/// <summary>
/// Host configuration of the cache (section <see cref="Section"/>). The Redis connection string may hold a password:
/// set it from the environment or a secret, never in a committed file; it is never logged or quoted in an error.
/// </summary>
public sealed class CacheOptions
{
    public const string Section = "Cache";

    public string Provider { get; set; } = CacheProviders.Memory;

    public RedisCacheSettings Redis { get; set; } = new();

    /// <summary>What is wrong with the settings, for the start error; null when valid.</summary>
    public string? Problem() => Provider switch
    {
        CacheProviders.Memory => null,
        CacheProviders.Redis when string.IsNullOrWhiteSpace(Redis.ConnectionString) =>
            $"{Section}:{nameof(Provider)} is '{CacheProviders.Redis}' but {Section}:{nameof(Redis)}:{nameof(RedisCacheSettings.ConnectionString)} is empty (environment variable {Section}__{nameof(Redis)}__{nameof(RedisCacheSettings.ConnectionString)}).",
        CacheProviders.Redis => null,
        _ => $"{Section}:{nameof(Provider)} must be '{CacheProviders.Memory}' (default) or '{CacheProviders.Redis}'.",
    };
}

public sealed class RedisCacheSettings
{
    /// <summary>StackExchange.Redis configuration string, e.g. <c>redis:6379,password=…</c>.</summary>
    public string? ConnectionString { get; set; }

    /// <summary>Prefix of every key, so several installations can share one Redis.</summary>
    public string InstanceName { get; set; } = "timeops:";
}
