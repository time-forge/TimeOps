using System.Text.Json;
using System.Text.Json.Serialization;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Runs;
using TimeOps.Api.Hubs;

namespace TimeOps.Api.Configs;

internal static class ProvisioningConfig
{
    private const string InvalidMessage =
        "Provisioning options are invalid: MaxConcurrentRuns 1–32, LeaseSeconds ≥ 3 × LeaseRenewSeconds (≥ 5), DefaultStepTimeoutSeconds ≥ 10, LogFlushMilliseconds 100–10000, LogChunkCharacters 1024–131072, MaxLogBytes ≥ 1 MiB.";

    public static IServiceCollection AddTimeOpsProvisioningRuns(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ProvisioningOptions>()
            .Bind(configuration.GetSection(ProvisioningOptions.SectionName))
            .Validate(options => options.IsValid(), InvalidMessage)
            .ValidateOnStart();

        services.AddSignalR().AddJsonProtocol(options =>
            options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower)));
        services.AddSingleton<IRunEvents, SignalRRunEvents>();
        return services;
    }
}
