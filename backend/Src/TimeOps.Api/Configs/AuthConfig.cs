using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TimeOps.Application.Abstractions;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Configs;

/// <summary>Named authorization policies. Role → policy mapping lives only in <see cref="AuthConfig"/>.</summary>
public static class Policies
{
    public const string SystemAdmin = "SystemAdmin";

    /// <summary>Workspace administration: <c>admin</c> or <c>system admin</c>.</summary>
    public const string Admin = "Admin";
}

/// <summary>
/// Cookie authentication over Identity. Every endpoint requires a signed-in user unless it opts out with
/// <c>AllowAnonymous()</c> (fallback policy). The Api never redirects: 401/403 get the error envelope.
/// </summary>
public static class AuthConfig
{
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
            options.Cookie.HttpOnly = true;
            // Same-origin SPA: Strict blocks cross-site requests from carrying the cookie (CSRF protection).
            options.Cookie.SameSite = SameSiteMode.Strict;
            // Desktop and development run on http; production behind TLS gets a Secure cookie.
            options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            options.ExpireTimeSpan = PersistentCookieLifetime;
            options.SlidingExpiration = true;
            // Keep Identity's OnValidatePrincipal (security stamp); only replace the redirects.
            options.Events.OnRedirectToLogin = context => WriteStatus(context, StatusCodes.Status401Unauthorized);
            options.Events.OnRedirectToAccessDenied = context => WriteStatus(context, StatusCodes.Status403Forbidden);
        });
        services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = SecurityStampInterval);

        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .Build())
            .AddPolicy(Policies.SystemAdmin, policy => policy.RequireRole(Roles.SystemAdmin))
            .AddPolicy(Policies.Admin, policy => policy.RequireRole(Roles.Admin, Roles.SystemAdmin));

        // Who acts (audit trail): the request's user instead of Infra's default "no actor".
        services.AddHttpContextAccessor();
        services.Replace(ServiceDescriptor.Scoped<ICurrentActor, HttpCurrentActor>());

        return services;
    }

    /// <summary>Status only: the status-code middleware writes the error envelope.</summary>
    private static Task WriteStatus(RedirectContext<CookieAuthenticationOptions> context, int status)
    {
        context.Response.StatusCode = status;
        return Task.CompletedTask;
    }
}
