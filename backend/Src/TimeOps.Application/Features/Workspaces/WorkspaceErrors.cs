using TimeOps.Application.Common;

namespace TimeOps.Application.Features.Workspaces;

/// <summary>Error catalog of the workspace feature. Usage: <c>return WorkspaceErrors.LastWorkspace;</c></summary>
public static class WorkspaceErrors
{
    /// <summary>Stable error codes (part of the Api contract). Never change a value once released.</summary>
    public static class Codes
    {
        public const string NotFound = "WORKSPACE_NOT_FOUND";
        public const string SlugTaken = "WORKSPACE_SLUG_TAKEN";
        public const string LastWorkspace = "WORKSPACE_LAST";
        public const string AdminRequired = "WORKSPACE_ADMIN_REQUIRED";
    }

    public static AppError NotFound(Guid workspaceId) =>
        AppError.NotFound(Codes.NotFound, $"Workspace '{workspaceId}' was not found.");

    public static AppError SlugTaken(string slug) =>
        AppError.Conflict(Codes.SlugTaken, $"The slug '{slug}' is already used by another workspace.");

    public static AppError LastWorkspace =>
        AppError.Conflict(Codes.LastWorkspace, "The last workspace cannot be deleted.");

    public static AppError AdminRequired =>
        AppError.Forbidden(Codes.AdminRequired, "Only an admin of this workspace can do this.");
}
