using TimeOps.Application.Features.Settings;

namespace TimeOps.Api.Configs;

internal static class HealthCheckConfig
{
    private const string InvalidMessage = "HealthCheck options are invalid: IntervalSeconds ≥ 60, MaxParallelism 1–16, AppTimeoutSeconds 5–300.";
    private const string DockerInvalidMessage =
        "DockerHealthCheck options are invalid: IntervalSeconds ≥ 60, MaxParallelism 1–16, AppTimeoutSeconds 5–300.";

    private const string DomainsInvalidMessage =
        "Domains options are invalid: Resolvers are IP addresses, DnsTimeoutSeconds 1–30, RouteSyncIntervalSeconds 5–3600.";

    public static IServiceCollection AddTimeOpsHealthCheck(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<HealthCheckOptions>()
            .Bind(configuration.GetSection(HealthCheckOptions.SectionName))
            .Validate(options => options.IsValid(), InvalidMessage)
            .ValidateOnStart();
        services.AddOptions<DockerHealthCheckOptions>()
            .Bind(configuration.GetSection(DockerHealthCheckOptions.SectionName))
            .Validate(options => options.IsValid(), DockerInvalidMessage)
            .ValidateOnStart();
        services.AddOptions<DomainsOptions>()
            .Bind(configuration.GetSection(DomainsOptions.SectionName))
            .Validate(options => options.IsValid(), DomainsInvalidMessage)
            .ValidateOnStart();
        return services;
    }
}
