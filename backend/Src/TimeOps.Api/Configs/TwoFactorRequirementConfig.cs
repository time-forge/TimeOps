using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using TimeOps.Application.Features.Auth;

namespace TimeOps.Api.Configs;

/// <summary>
/// Open to a signed-in user who still has to set up two-factor authentication: what they need for that, and nothing else.
/// Declared on the endpoint and not by path: <c>/auth/tokens</c> would give them an access token, which needs no code.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class AllowWithoutTwoFactorAttribute : Attribute;

/// <summary>
/// docs/security.md SEC-22: while two-factor authentication is required for a user who has none, every endpoint and hub
/// answers 403 <c>AUTH_TWO_FACTOR_SETUP_REQUIRED</c>, except those marked <see cref="AllowWithoutTwoFactorAttribute"/> and the
/// anonymous ones. Only cookie sessions: access tokens are authenticated later, by their own policy. Calls on a connection that
/// is open already: <see cref="Hubs.HubAccessFilter"/>.
/// </summary>
internal static class TwoFactorRequirementConfig
{
    public static TBuilder AllowWithoutTwoFactor<TBuilder>(this TBuilder builder) where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(new AllowWithoutTwoFactorAttribute());

    /// <summary>After authentication (it needs the user), before authorization.</summary>
    public static WebApplication UseTwoFactorRequirement(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            if (context.GetEndpoint()?.Metadata is { } metadata
                && metadata.GetMetadata<IAllowAnonymous>() is null
                && metadata.GetMetadata<AllowWithoutTwoFactorAttribute>() is null
                && Guid.TryParse(context.User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
                && await context.RequestServices.GetRequiredService<ITwoFactorRequirementService>()
                    .IsSetupMissingAsync(userId, context.RequestAborted))
            {
                await ApiResults.Error(context, AuthErrors.TwoFactorSetupRequired).ExecuteAsync(context);
                return;
            }
            await next(context);
        });
        return app;
    }
}
