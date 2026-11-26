using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace TimeOps.Mcp.Authentication;

/// <summary>
/// Accepts <c>Authorization: Bearer &lt;Mcp:ApiKey&gt;</c>. The key is compared in constant time (SHA-256 of both
/// sides, then <see cref="CryptographicOperations.FixedTimeEquals"/>, so the length does not leak either). The
/// principal names no user: audit entries of MCP calls have no actor until personal access tokens replace the key.
/// </summary>
internal sealed class McpApiKeyHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> schemeOptions,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<McpOptions> mcpOptions)
    : AuthenticationHandler<AuthenticationSchemeOptions>(schemeOptions, logger, encoder)
{
    public const string SchemeName = "McpApiKey";
    public const string PrincipalName = "mcp-api-key";
    private const string BearerScheme = "Bearer";
    private const string BearerPrefix = BearerScheme + " ";
    private const string InvalidKeyMessage = "Invalid MCP API key.";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers[HeaderNames.Authorization].ToString();
        if (!header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(AuthenticateResult.NoResult());

        var expected = mcpOptions.Value.ApiKey;
        var presented = header[BearerPrefix.Length..].Trim();
        if (string.IsNullOrEmpty(expected) || !KeyEquals(presented, expected))
            return Task.FromResult(AuthenticateResult.Fail(InvalidKeyMessage));

        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, PrincipalName)], SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        Response.Headers.WWWAuthenticate = BearerScheme;
        return Task.CompletedTask;
    }

    private static bool KeyEquals(string presented, string expected) =>
        CryptographicOperations.FixedTimeEquals(
            SHA256.HashData(Encoding.UTF8.GetBytes(presented)),
            SHA256.HashData(Encoding.UTF8.GetBytes(expected)));
}
