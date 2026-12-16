using Microsoft.AspNetCore.SignalR;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Terminal;
using TimeOps.Api.Hubs;

namespace TimeOps.Api.Configs;

internal static class TerminalConfig
{
    private const string InvalidMessage =
        "Terminal options are invalid: IdleTimeoutMinutes 1–1440, MaxSessionsPerConnection 1–16, MaxSessions 1–500, IdleCheckSeconds 5–3600.";

    /// <summary>Options and SignalR events of the terminal hub (SignalR itself is added by the runs config).</summary>
    public static IServiceCollection AddTimeOpsTerminal(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<TerminalOptions>()
            .Bind(configuration.GetSection(TerminalOptions.SectionName))
            .Validate(options => options.IsValid(), InvalidMessage)
            .ValidateOnStart();
        services.AddSingleton<ITerminalEvents, SignalRTerminalEvents>();
        services.AddSignalR(hubs =>
            {
                hubs.AddFilter<HubActorFilter>(); // the current user inside hub methods
                hubs.AddFilter<HubAccessFilter>(); // then what that user may call
            })
            .AddHubOptions<TerminalHub>(hub => hub.MaximumReceiveMessageSize = TerminalHub.MaxReceiveMessageBytes);
        return services;
    }
}
