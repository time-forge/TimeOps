using TimeOps.Application.Features.Servers;

namespace TimeOps.Api.Configs;

internal static class MonitoringConfig
{
    private const string InvalidMessage =
        "Monitoring options are invalid: SampleIntervalSeconds ≥ 10, RetentionMinutes ≥ 5, MaxParallelism 1–16, ConnectTimeoutSeconds 3–60, CommandTimeoutSeconds ≥ ConnectTimeoutSeconds.";

    public static IServiceCollection AddTimeOpsMonitoring(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<MonitoringOptions>()
            .Bind(configuration.GetSection(MonitoringOptions.SectionName))
            .Validate(options => options.IsValid(), InvalidMessage)
            .ValidateOnStart();
        return services;
    }
}
