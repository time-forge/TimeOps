using TimeOps.Application.Services;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.ApiTokens;

/// <summary>Audit entries of access tokens (installation-level). Details name the token; never its value or hash.</summary>
public static class ApiTokenAudit
{
    public const string TargetType = "ApiToken";
    public const string UserTargetType = "User";

    /// <summary>Detail keys (stable: stored and filtered on).</summary>
    public static class Details
    {
        public const string Prefix = "prefix";
        public const string Scopes = "scopes";
        public const string AllWorkspaces = "allWorkspaces";
        public const string WorkspaceIds = "workspaceIds";
        public const string ExpiresAt = "expiresAt";
        public const string OwnerId = "ownerId";
        public const string Count = "count";
    }

    public static AuditEntry Created(ApiToken token) =>
        Entry(token, AuditActions.ApiTokenCreate, new Dictionary<string, object?>
        {
            [Details.Prefix] = token.DisplayPrefix,
            [Details.Scopes] = token.Scopes,
            [Details.AllWorkspaces] = token.AllWorkspaces,
            [Details.WorkspaceIds] = token.Workspaces.Select(w => w.WorkspaceId).ToList(),
            [Details.ExpiresAt] = token.ExpiresAt,
        });

    public static AuditEntry Revoked(ApiToken token) =>
        Entry(token, AuditActions.ApiTokenRevoke, new Dictionary<string, object?>
        {
            [Details.Prefix] = token.DisplayPrefix,
            [Details.OwnerId] = token.UserId,
        });

    /// <summary>Every token of a user revoked at once (password reset).</summary>
    public static AuditEntry RevokedAll(User user, int count) =>
        new(null, AuditCategory.Auth, AuditActions.ApiTokenRevokeAll, AuditOutcome.Succeeded, UserTargetType, user.Id.ToString(),
            user.Email ?? user.Id.ToString(), null, new Dictionary<string, object?> { [Details.Count] = count });

    private static AuditEntry Entry(ApiToken token, string action, IReadOnlyDictionary<string, object?> details) =>
        new(null, AuditCategory.Auth, action, AuditOutcome.Succeeded, TargetType, token.Id.ToString(), token.Name, null, details);
}
