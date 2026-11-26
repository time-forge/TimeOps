namespace TimeOps.Contracts.ApiTokens;

public enum ApiTokenStatus
{
    Active,
    Expired,
    Revoked,
}

/// <summary>
/// A new personal access token. <see cref="Scopes"/>: <c>mcp:read</c>, <c>mcp:logs</c>. Either
/// <see cref="AllWorkspaces"/> or at least one id in <see cref="WorkspaceIds"/>. <see cref="ExpiresInDays"/>: 7, 30, 90,
/// 180 or 365.
/// </summary>
public sealed record CreateApiTokenRequest(
    string Name,
    IReadOnlyList<string> Scopes,
    bool AllWorkspaces,
    IReadOnlyList<Guid> WorkspaceIds,
    int ExpiresInDays);

public sealed record ApiTokenWorkspaceResponse(Guid Id, string Name);

/// <summary>A token without its value (never returned after creation). <see cref="OwnerEmail"/>: admin list only.</summary>
public sealed record ApiTokenResponse(
    Guid Id,
    string Name,
    string DisplayPrefix,
    IReadOnlyList<string> Scopes,
    bool AllWorkspaces,
    IReadOnlyList<ApiTokenWorkspaceResponse> Workspaces,
    ApiTokenStatus Status,
    DateTime CreatedAt,
    DateTime ExpiresAt,
    DateTime? LastUsedAt,
    DateTime? RevokedAt,
    string? OwnerEmail);

/// <summary>The created token and its value: the only time the value is returned.</summary>
public sealed record CreatedApiTokenResponse(ApiTokenResponse Token, string Value);
