namespace TimeOps.Application.Features.ApiTokens;

/// <summary>Who a valid access token acts as, and how far. <see cref="WorkspaceIds"/> is empty when <see cref="AllWorkspaces"/>.</summary>
public sealed record TokenIdentity(
    Guid UserId,
    string Email,
    IReadOnlyList<string> Roles,
    Guid TokenId,
    IReadOnlyList<string> Scopes,
    bool AllWorkspaces,
    IReadOnlyList<Guid> WorkspaceIds);

/// <summary>
/// Checks a presented access token (MCP host). Null for any refusal: malformed, unknown, revoked, expired, or a user
/// that is gone. Failed-login lockout does not count (see <c>ApiTokenAuthenticator</c>). Records the use (at most once a minute).
/// </summary>
public interface IApiTokenAuthenticator
{
    Task<TokenIdentity?> AuthenticateAsync(string token, CancellationToken ct);
}
