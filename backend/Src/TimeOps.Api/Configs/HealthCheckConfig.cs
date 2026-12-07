using TimeOps.Application.Features.Settings;

namespace TimeOps.Api.Configs;

internal static class HealthCheckConfig
{
    private const string InvalidMessage = "HealthCheck options are invalid: IntervalSeconds ≥ 60, MaxParallelism 1–16, AppTimeoutSeconds 5–300.";
    private const string DockerInvalidMessage =
        "DockerHealthCheck options are invalid: IntervalSeconds ≥ 60, MaxParallelism 1–16, AppTimeoutSeconds 5–300.";

    private const string DomainsInvalidMessage =
        "Domains options are invalid: Resolvers are IP addresses, DnsTimeoutSeconds 1–30, RouteSyncIntervalSeconds 5–3600, CertificateCheckIntervalSeconds 5–3600, CertificateIssueTimeoutMinutes 1–1440, " +
        "CertificateRecheckHours 1–168, CertificateRetryMinutes 1–1440, CertificateWarningDays 1–60, CertificateProbeTimeoutSeconds 1–60, CertificateRenewalGraceDays 1–20.";

    private const string OutboxInvalidMessage =
        "Outbox options are invalid: PollIntervalSeconds 1–3600, LeaseSeconds 15–3600, RetryBaseSeconds 1–3600, RetryMaxSeconds RetryBaseSeconds–86400, " +
        "RetentionHours 1–720, BatchSize 1–500.";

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
        services.AddOptions<OutboxOptions>()
            .Bind(configuration.GetSection(OutboxOptions.SectionName))
            .Validate(options => options.IsValid(), OutboxInvalidMessage)
            .ValidateOnStart();
        return services;
    }
}
