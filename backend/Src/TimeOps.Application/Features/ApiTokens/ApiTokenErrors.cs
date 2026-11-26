using TimeOps.Application.Common;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.ApiTokens;

public static class ApiTokenErrors
{
    public static class Codes
    {
        public const string NotFound = "API_TOKEN_NOT_FOUND";
        public const string NameTaken = "API_TOKEN_NAME_TAKEN";
        public const string LimitReached = "API_TOKEN_LIMIT_REACHED";
        public const string WorkspaceNotFound = "API_TOKEN_WORKSPACE_NOT_FOUND";
    }

    /// <summary>Also for another user's token (no existence leak).</summary>
    public static AppError NotFound(Guid tokenId) =>
        AppError.NotFound(Codes.NotFound, $"Access token '{tokenId}' was not found.");

    public static AppError NameTaken(string name) =>
        AppError.Conflict(Codes.NameTaken, $"You already have an active access token named '{name}'.");

    public static AppError LimitReached =>
        AppError.Conflict(Codes.LimitReached,
            $"You have {ApiToken.MaxActivePerUser} active access tokens. Revoke one before creating another.");

    public static AppError WorkspaceNotFound(Guid workspaceId) =>
        AppError.BadRequest(Codes.WorkspaceNotFound, $"Workspace '{workspaceId}' was not found.");
}
