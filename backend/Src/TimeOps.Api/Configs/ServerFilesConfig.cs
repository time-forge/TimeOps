using TimeOps.Application.Features.ServerFiles;

namespace TimeOps.Api.Configs;

internal static class ServerFilesConfig
{
    private const string InvalidMessage =
        "ServerFiles options are invalid: IdleTimeoutSeconds 30–3600, IdleCheckSeconds 5–600, MaxSessions 1–500, MaxTransfers 1–100, " +
        "MaxUploadMegabytes 1–102400, MaxEntries 100–50000.";

    /// <summary>Settings of the Files page (section <c>ServerFiles</c>); services and sessions are registered by Infra.</summary>
    public static IServiceCollection AddTimeOpsServerFiles(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ServerFilesOptions>()
            .Bind(configuration.GetSection(ServerFilesOptions.Section))
            .Validate(options => options.IsValid(), InvalidMessage)
            .ValidateOnStart();
        return services;
    }
}
