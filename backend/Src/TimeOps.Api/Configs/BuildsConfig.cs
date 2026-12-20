using TimeOps.Api.Hubs;
using TimeOps.Application.Features.Builds;
using TimeOps.Application.Features.Pipelines;

namespace TimeOps.Api.Configs;

internal static class BuildsConfig
{
    private const string InvalidMessage =
        "Builds options are invalid: every PathRoots entry must be an absolute directory path, ImagesToKeep 0–100.";

    /// <summary>Host config of the Builds feature (section <c>Builds</c>), its live events and those of pipelines; services and ports are registered by Infra.</summary>
    public static IServiceCollection AddTimeOpsBuilds(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<BuildsOptions>()
            .Bind(configuration.GetSection(BuildsOptions.Section))
            .Validate(options => options.IsValid(), InvalidMessage)
            .ValidateOnStart();
        services.AddSingleton<IBuildEvents, SignalRBuildEvents>();
        services.AddSingleton<IPipelineEvents, SignalRPipelineEvents>();
        return services;
    }
}
