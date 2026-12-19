using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Auth;

namespace TimeOps.Api.Configs;

/// <summary>
/// Named authorization policies. Role → policy mapping lives only in <see cref="AuthConfig"/>. Access inside a workspace is
/// declared per endpoint (<see cref="WorkspaceAuthorization"/>).
/// </summary>
public static class Policies
{
    public const string SystemAdmin = "SystemAdmin";
}

/// <summary>
/// Cookie authentication over Identity. Every endpoint requires a signed-in user unless it opts out with
/// <c>AllowAnonymous()</c> (fallback policy). The Api never redirects: 401/403 get the error envelope.
/// </summary>
public static class AuthConfig
{
    /// <summary>Over HTTPS the browser sees it with <see cref="SessionCookieManager.HostPrefix"/>.</summary>
    public const string CookieName = "timeops.auth";
    public static readonly TimeSpan PersistentCookieLifetime = TimeSpan.FromDays(14);
    public static readonly TimeSpan SecurityStampInterval = TimeSpan.FromMinutes(5);

    public static IServiceCollection AddTimeOpsAuth(this IServiceCollection services, IdentityBuilder identity)
    {
        identity.AddSignInManager();

        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = CookieName;
            options.Cookie.Path = "/"; // the __Host- prefix requires it
            options.CookieManager = new SessionCookieManager();
            options.Cookie.HttpOnly = true;
            // Same-origin SPA: Strict blocks cross-site requests from carrying the cookie (CSRF protection).
            options.Cookie.SameSite = SameSiteMode.Strict;
            // Development and first access by IP address run on http; production behind TLS gets a Secure cookie.
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.ExpireTimeSpan = PersistentCookieLifetime;
            options.SlidingExpiration = true;
            // Keep Identity's OnValidatePrincipal (security stamp); only replace the redirects.
            // The stamp is checked every few minutes; a locked or deleted user is out at the next request.
            var validateStamp = options.Events.OnValidatePrincipal;
            options.Events.OnValidatePrincipal = async context =>
            {
                await validateStamp(context);
                await RejectInactiveUserAsync(context);
            };
            options.Events.OnRedirectToLogin = context => WriteStatus(context, StatusCodes.Status401Unauthorized);
            options.Events.OnRedirectToAccessDenied = context => WriteStatus(context, StatusCodes.Status403Forbidden);
        });
        services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = SecurityStampInterval);

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .Build())
            .AddPolicy(Policies.SystemAdmin, policy => policy.RequireAuthenticatedUser().AddRequirements(new SystemAdminRequirement()));
        services.AddScoped<IAuthorizationHandler, SystemAdminHandler>();
        services.AddScoped<IAuthorizationHandler, WorkspaceAccessHandler>();
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, WorkspaceAccessResultHandler>();
        services.AddHostedService<EndpointAccessCheck>();

        // Who acts (audit trail): the request's user instead of Infra's default "no actor".
        services.AddHttpContextAccessor();
        services.Replace(ServiceDescriptor.Scoped<ICurrentActor, HttpCurrentActor>());

        return services;
    }

    private static async Task RejectInactiveUserAsync(CookieValidatePrincipalContext context)
    {
        if (context.Principal is not { } principal) return; // the stamp check already ended the session
        var auth = context.HttpContext.RequestServices.GetRequiredService<IAuthService>();
        if (Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            && await auth.IsActiveAsync(userId, context.HttpContext.RequestAborted)) return;
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
    }

    /// <summary>Status only: the status-code middleware writes the error envelope.</summary>
    private static Task WriteStatus(RedirectContext<CookieAuthenticationOptions> context, int status)
    {
        context.Response.StatusCode = status;
        return Task.CompletedTask;
    }
}
