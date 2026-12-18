using System.Globalization;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;
using TimeOps.Application.Features.ApiTokens;
using TimeOps.Security.Network;

namespace TimeOps.Mcp.Authentication;

/// <summary>
/// <c>Authorization: Bearer tops_…</c> on <c>/mcp</c>. A valid token signs the request in as its user (roles included,
/// so audit names the user) plus the token's id, scopes and workspaces. Failures are a plain 401; a client over the
/// failed-attempt limit gets 429 with <c>Retry-After</c>. The token is never logged.
/// </summary>
internal sealed class ApiTokenAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> schemeOptions,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IApiTokenAuthenticator authenticator,
    FailedAuthLimiter limiter)
    : AuthenticationHandler<AuthenticationSchemeOptions>(schemeOptions, logger, encoder)
{
    public const string SchemeName = "ApiToken";
    private const string BearerScheme = "Bearer";
    private const string InvalidTokenMessage = "Invalid access token.";
    private const string BlockedMessage = "Too many failed access token attempts.";
    private const string BlockedItem = "TimeOps.Mcp.Blocked";

    /// <summary>The same client key as the security rules: IPv4-mapped addresses as IPv4, IPv6 per /64.</summary>
    private string Client => ClientAddress.Key(Context.Connection.RemoteIpAddress);

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers[HeaderNames.Authorization].ToString().Trim();
        if (!header.StartsWith(BearerScheme + " ", StringComparison.OrdinalIgnoreCase)) return AuthenticateResult.NoResult();

        if (limiter.BlockedFor(Client) is { } wait)
        {
            Context.Items[BlockedItem] = wait;
            return AuthenticateResult.Fail(BlockedMessage);
        }

        var identity = await authenticator.AuthenticateAsync(header[BearerScheme.Length..].Trim(), Context.RequestAborted);
        if (identity is null)
        {
            limiter.RecordFailure(Client);
            Logger.LogDebug("Access token refused on {Path}", Request.Path);
            return AuthenticateResult.Fail(InvalidTokenMessage);
        }

        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(ToClaims(identity)), SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        if (Context.Items[BlockedItem] is TimeSpan wait)
        {
            Response.StatusCode = StatusCodes.Status429TooManyRequests;
            Response.Headers.RetryAfter = Math.Ceiling(wait.TotalSeconds).ToString(CultureInfo.InvariantCulture);
            return Task.CompletedTask;
        }

        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = BearerScheme;
        return Task.CompletedTask;
    }

    private static ClaimsIdentity ToClaims(TokenIdentity identity)
    {
        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, identity.UserId.ToString()),
            new(ClaimTypes.Name, identity.Email),
            new(McpClaims.TokenId, identity.TokenId.ToString()),
        };
        claims.AddRange(identity.Roles.Select(r => new Claim(ClaimTypes.Role, r)));
        claims.AddRange(identity.Scopes.Select(s => new Claim(McpClaims.Scope, s)));
        if (identity.AllWorkspaces) claims.Add(new Claim(McpClaims.AllWorkspaces, bool.TrueString));
        claims.AddRange(identity.WorkspaceIds.Select(w => new Claim(McpClaims.Workspace, w.ToString())));
        return new ClaimsIdentity(claims, SchemeName);
    }
}
