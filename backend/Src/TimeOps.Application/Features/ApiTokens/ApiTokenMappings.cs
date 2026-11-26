using TimeOps.Contracts.ApiTokens;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.ApiTokens;

public static class ApiTokenMappings
{
    /// <summary><paramref name="workspaceNames"/>: id → name; a missing id (deleted meanwhile) is left out.</summary>
    public static ApiTokenResponse ToResponse(this ApiToken token, IReadOnlyDictionary<Guid, string> workspaceNames, DateTime now,
        string? ownerEmail = null) =>
        new(token.Id, token.Name, token.DisplayPrefix, token.Scopes, token.AllWorkspaces,
            token.Workspaces.Where(w => workspaceNames.ContainsKey(w.WorkspaceId))
                .Select(w => new ApiTokenWorkspaceResponse(w.WorkspaceId, workspaceNames[w.WorkspaceId])).ToList(),
            token.RevokedAt is not null ? ApiTokenStatus.Revoked : token.IsActive(now) ? ApiTokenStatus.Active : ApiTokenStatus.Expired,
            token.CreatedAt, token.ExpiresAt, token.LastUsedAt, token.RevokedAt, ownerEmail);
}
