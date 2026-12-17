using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using TimeOps.Api.Configs;
using TimeOps.Application.Features.Auth;
using TimeOps.Application.Features.Terminal;
using TimeOps.Contracts.Auth;

namespace TimeOps.Api.Endpoints;

/// <summary>Setup, sign-in and current user. The services check credentials; this class only owns the cookie.</summary>
public sealed class AuthEndpoints : IEndpoint
{
    public const string Group = "/auth";
    public const string Tag = "Auth";
    public const string Setup = "/setup";
    public const string Login = "/login";
    public const string Logout = "/logout";
    public const string Me = "/me";
    public const string Password = "/password";
    public const string TwoFactor = "/two-factor";
    public const string TwoFactorSetup = TwoFactor + "/setup";
    public const string TwoFactorEnable = TwoFactor + "/enable";
    public const string TwoFactorRecoveryCodes = TwoFactor + "/recovery-codes";
    public const string TwoFactorDisable = TwoFactor + "/disable";

    public static class Operations
    {
        public const string GetSetupStatus = "GetSetupStatus";
        public const string CompleteSetup = "CompleteSetup";
        public const string Login = "Login";
        public const string Logout = "Logout";
        public const string GetCurrentUser = "GetCurrentUser";
        public const string ChangePassword = "ChangePassword";
        public const string GetTwoFactor = "GetTwoFactor";
        public const string BeginTwoFactorSetup = "BeginTwoFactorSetup";
        public const string EnableTwoFactor = "EnableTwoFactor";
        public const string ReplaceRecoveryCodes = "ReplaceRecoveryCodes";
        public const string DisableTwoFactor = "DisableTwoFactor";
    }

    public void Map(RouteGroupBuilder group)
    {
        // Who must set up two-factor first still reaches these (the token endpoints below /auth are not among them).
        var auth = group.MapGroup(Group).WithTags(Tag).AllowWithoutTwoFactor();

        auth.MapGet(Setup, async (HttpContext http, ISetupService service, CancellationToken ct) =>
                ApiResults.Ok(http, await service.GetStatusAsync(ct)))
            .AllowAnonymous()
            .WithName(Operations.GetSetupStatus)
            .Produces<ApiResponse<SetupStatusResponse>>();

        auth.MapPost(Setup, async (SetupRequest request, HttpContext http, ISetupService service, CancellationToken ct) =>
                await SignInAsync(http, await service.CompleteAsync(request, ct)))
            .AllowAnonymous()
            .WithName(Operations.CompleteSetup)
            .Produces<ApiResponse<CurrentUserResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        auth.MapPost(Login, async (LoginRequest request, HttpContext http, IAuthService service, CancellationToken ct) =>
                await SignInAsync(http, await service.LoginAsync(request, ct)))
            .AllowAnonymous()
            .WithName(Operations.Login)
            .Produces<ApiResponse<CurrentUserResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status429TooManyRequests);

        auth.MapPost(Logout, async (HttpContext http, ITerminalService terminals) =>
            {
                // Open terminals are shells on servers: they end with the sign-in, not with the browser tab.
                if (http.User.Identity?.IsAuthenticated == true) await terminals.CloseAllForUserAsync(UserId(http.User));
                await http.SignOutAsync(IdentityConstants.ApplicationScheme);
                return Results.NoContent();
            })
            // Signing out never needs a valid session (an expired one must still be able to leave).
            .AllowAnonymous()
            .WithName(Operations.Logout)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status401Unauthorized);

        auth.MapGet(Me, async (ClaimsPrincipal user, HttpContext http, IAuthService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetCurrentUserAsync(UserId(user), ct)))
            .WithName(Operations.GetCurrentUser)
            .Produces<ApiResponse<CurrentUserResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status401Unauthorized);

        auth.MapPut(Password, async (
                ChangePasswordRequest request, HttpContext http, IAuthService service, ITerminalService terminals, CancellationToken ct) =>
            {
                var userId = UserId(http.User);
                var result = await service.ChangePasswordAsync(userId, request, await IsPersistentAsync(http), ct);
                // Other sessions end at their next stamp check; a shell one of them left open must not outlive that.
                if (result.IsSuccess) await terminals.CloseAllForUserAsync(userId);
                return await SignInAsync(http, result);
            })
            .WithName(Operations.ChangePassword)
            .Produces<ApiResponse<CurrentUserResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden);

        MapTwoFactor(auth);
    }

    /// <summary>The signed-in user's two-factor authentication (docs/api/auth.md "Two-factor authentication").</summary>
    private static void MapTwoFactor(RouteGroupBuilder auth)
    {
        auth.MapGet(TwoFactor, async (HttpContext http, ITwoFactorService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetStatusAsync(UserId(http.User), ct)))
            .WithName(Operations.GetTwoFactor)
            .Produces<ApiResponse<TwoFactorStatusResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status401Unauthorized);

        auth.MapPost(TwoFactorSetup, async (ConfirmTwoFactorRequest request, HttpContext http, ITwoFactorService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.BeginSetupAsync(UserId(http.User), request, ct)))
            .WithName(Operations.BeginTwoFactorSetup)
            .Produces<ApiResponse<TwoFactorSetupResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden);

        auth.MapPost(TwoFactorEnable, async (
                EnableTwoFactorRequest request, HttpContext http, ITwoFactorService service, ITerminalService terminals, CancellationToken ct) =>
            {
                var userId = UserId(http.User);
                var result = await service.EnableAsync(userId, request, await IsPersistentAsync(http), ct);
                if (result.IsFailed) return ApiResults.FromResult(http, result);
                // Like a password change: the other sessions end, and so do the shells they left open.
                await terminals.CloseAllForUserAsync(userId);
                await IssueCookieAsync(http, result.Value.Grant);
                return ApiResults.Ok(http, result.Value.Codes);
            })
            .WithName(Operations.EnableTwoFactor)
            .Produces<ApiResponse<RecoveryCodesResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        auth.MapPost(TwoFactorRecoveryCodes, async (
                ConfirmTwoFactorRequest request, HttpContext http, ITwoFactorService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ReplaceRecoveryCodesAsync(UserId(http.User), request, ct)))
            .WithName(Operations.ReplaceRecoveryCodes)
            .Produces<ApiResponse<RecoveryCodesResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        auth.MapPost(TwoFactorDisable, async (
                ConfirmTwoFactorRequest request, HttpContext http, ITwoFactorService service, ITerminalService terminals, CancellationToken ct) =>
            {
                var userId = UserId(http.User);
                var result = await service.DisableAsync(userId, request, await IsPersistentAsync(http), ct);
                if (result.IsFailed) return ApiResults.FromResult(http, result);
                await terminals.CloseAllForUserAsync(userId);
                await IssueCookieAsync(http, result.Value);
                return Results.NoContent();
            })
            .WithName(Operations.DisableTwoFactor)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status401Unauthorized)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);
    }

    /// <summary>Issues the cookie for a successful grant; failures map to the error envelope.</summary>
    private static async Task<IResult> SignInAsync(HttpContext http, FluentResults.Result<SignInGrant> result)
    {
        if (result.IsFailed) return ApiResults.FromResult(http, result);

        await IssueCookieAsync(http, result.Value);
        return ApiResults.Ok(http, result.Value.User);
    }

    private static Task IssueCookieAsync(HttpContext http, SignInGrant grant) =>
        http.SignInAsync(
            IdentityConstants.ApplicationScheme,
            grant.Principal,
            new AuthenticationProperties { IsPersistent = grant.IsPersistent });

    /// <summary>A renewed cookie keeps "remember me" as it was.</summary>
    private static async Task<bool> IsPersistentAsync(HttpContext http) =>
        (await http.AuthenticateAsync(IdentityConstants.ApplicationScheme)).Properties?.IsPersistent ?? false;

    /// <summary>Identity puts the user id in <see cref="ClaimTypes.NameIdentifier"/> (authenticated callers only).</summary>
    private static Guid UserId(ClaimsPrincipal user) =>
        Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)
                   ?? throw new InvalidOperationException("Authenticated principal without a user id."));
}
