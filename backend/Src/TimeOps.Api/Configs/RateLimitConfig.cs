using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using TimeOps.Application.Features.Auth;
using TimeOps.Application.Features.Settings;

namespace TimeOps.Api.Configs;

/// <summary>
/// Rate limits (docs/security.md SEC-21). The code decides which endpoints are limited (<c>RequireRateLimiting</c>), the
/// settings decide the numbers.
/// </summary>
internal static class RateLimitConfig
{
    private const string InvalidMessage =
        LoginRateLimitOptions.SectionName + " options are invalid: PermitLimit 5–1000, WindowSeconds 10–3600.";

    public static IServiceCollection AddTimeOpsRateLimits(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<LoginRateLimitOptions>()
            .Bind(configuration.GetSection(LoginRateLimitOptions.SectionName))
            .Validate(options => options.IsValid(), InvalidMessage)
            .ValidateOnStart();
        services.AddRateLimiter(options => options.AddPolicy<LoginRateLimitKey, LoginRateLimitPolicy>(LoginRateLimitPolicy.Name));
        return services;
    }
}

/// <summary>
/// One counter per client. The numbers are part of the key, so a changed setting starts new counters at once instead of
/// waiting for the old ones to expire.
/// </summary>
internal readonly record struct LoginRateLimitKey(string Client, LoginRateLimitSettings Settings);

/// <summary>
/// Sign-in attempts per client address, right or wrong, in fixed windows. Counters are in memory, per process: a restart
/// clears them (the account lockout is in the database).
/// </summary>
internal sealed class LoginRateLimitPolicy : IRateLimiterPolicy<LoginRateLimitKey>
{
    public const string Name = "login";

    /// <summary>All requests without an address (no TCP connection) share one counter.</summary>
    private const string UnknownClient = "unknown";

    /// <summary>One customer usually holds a whole IPv6 /64: counting single addresses would limit nobody.</summary>
    private const int IPv6NetworkBytes = 8;

    public RateLimitPartition<LoginRateLimitKey> GetPartition(HttpContext httpContext)
    {
        var settings = httpContext.RequestServices.GetRequiredService<ISettingsService>().GetLoginRateLimit();
        return RateLimitPartition.GetFixedWindowLimiter(
            new LoginRateLimitKey(Client(httpContext.Connection.RemoteIpAddress), settings),
            key => new FixedWindowRateLimiterOptions { PermitLimit = key.Settings.PermitLimit, Window = key.Settings.Window });
    }

    public Func<OnRejectedContext, CancellationToken, ValueTask>? OnRejected { get; } = async (context, _) =>
    {
        var http = context.HttpContext;
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            http.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        await ApiResults.Error(http, AuthErrors.RateLimited).ExecuteAsync(http);
    };

    /// <summary>The IPv4 address, or the /64 network of an IPv6 address.</summary>
    private static string Client(IPAddress? address)
    {
        if (address is null) return UnknownClient;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily != AddressFamily.InterNetworkV6) return address.ToString();

        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, IPv6NetworkBytes, bytes.Length - IPv6NetworkBytes);
        return new IPAddress(bytes).ToString();
    }
}
