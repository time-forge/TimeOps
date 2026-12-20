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
        public const string DefaultWorkspace = "WORKSPACE_DEFAULT";
        public const string DefaultWorkspaceSlug = "WORKSPACE_DEFAULT_SLUG";
        public const string PermissionRequired = "WORKSPACE_PERMISSION_REQUIRED";
    }

    public static AppError NotFound(Guid workspaceId) =>
        AppError.NotFound(Codes.NotFound, $"Workspace '{workspaceId}' was not found.");

    public static AppError SlugTaken(string slug) =>
        AppError.Conflict(Codes.SlugTaken, $"The slug '{slug}' is already used by another workspace.");

    public static AppError LastWorkspace =>
        AppError.Conflict(Codes.LastWorkspace, "The last workspace cannot be deleted.");

    /// <summary>The workspace with slug <c>default</c>: the one an address without a workspace opens.</summary>
    public static AppError DefaultWorkspace =>
        AppError.Conflict(Codes.DefaultWorkspace, "The default workspace cannot be deleted.");

    public static AppError DefaultWorkspaceSlug =>
        AppError.Conflict(Codes.DefaultWorkspaceSlug, "The slug of the default workspace cannot be changed.");

    /// <param name="permission">One of <see cref="TimeOps.Domains.Entities.Permissions"/>.</param>
    public static AppError PermissionRequired(string permission) =>
        AppError.Forbidden(Codes.PermissionRequired, $"Your role in this workspace does not allow this (missing permission: {permission}).");
}
