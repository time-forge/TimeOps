using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace TimeOps.Api.Configs;

/// <summary>
/// Request size for the whole Api (SEC-57): Kestrel's default is 30 MB for every request, anonymous ones included. The
/// largest text a request carries is 64 000 bytes; the file upload raises the limit for itself (ServerFiles:MaxUploadBytes).
/// JSON nesting keeps System.Text.Json's default depth (64).
/// </summary>
public static class RequestLimitsConfig
{
    public const long MaxRequestBodyBytes = 1024 * 1024;

    public static IServiceCollection AddTimeOpsRequestLimits(this IServiceCollection services) =>
        services.Configure<KestrelServerOptions>(options => options.Limits.MaxRequestBodySize = MaxRequestBodyBytes);
}
