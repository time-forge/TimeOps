using TimeOps.Api.Extensions;
using TimeOps.Application.Features.SecurityRules;
using TimeOps.Security.AspNetCore.Rules;

namespace TimeOps.Api.Configs;

/// <summary>
/// The rules for requests to TimeOps itself (docs/security.md SEC-40, SEC-42, SEC-45): the library does the work, this gives it the
/// system rules to start with, the paths it must leave alone and the error body.
/// </summary>
internal static class SecurityRulesConfig
{
    public static IServiceCollection AddTimeOpsSecurityRules(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<SecurityOptions>()
            .Bind(configuration.GetSection(SecurityOptions.SectionName))
            .ValidateOnStart();
        // Loads the rules at start: registered after DatabaseInitializer, which creates the table.
        return services.AddSecurityRules(options =>
        {
            options.InitialRules = SystemSecurityRules.Definitions;
            options.ExemptPaths.Add(ApiRoutes.Liveness);
            options.ExemptPaths.Add(ApiRoutes.Readiness);
            options.OnBlocked = WriteBlockedAsync;
            options.OnRefused = http => ApiResults.Error(http, SecurityRuleErrors.RateLimited).ExecuteAsync(http);
        });
    }

    /// <summary>A page request gets a sentence to read, everything else the error envelope.</summary>
    private static Task WriteBlockedAsync(HttpContext http) => WebUi.IsUiRequest(http)
        ? Results.Text(SecurityRuleErrors.Blocked.Message, statusCode: StatusCodes.Status403Forbidden).ExecuteAsync(http)
        : ApiResults.Error(http, SecurityRuleErrors.Blocked).ExecuteAsync(http);
}
