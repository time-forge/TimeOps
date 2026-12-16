using TimeOps.Application.Common;

namespace TimeOps.Application.Features.RolePermissions;

public static class RoleErrors
{
    public static class Codes
    {
        public const string NotFound = "ROLE_NOT_FOUND";
        public const string NameTaken = "ROLE_NAME_TAKEN";
        public const string IsSystem = "ROLE_IS_SYSTEM";
        public const string InUse = "ROLE_IN_USE";
        public const string PermissionsFixed = "ROLE_PERMISSIONS_FIXED";
        public const string PermissionsChanged = "ROLE_PERMISSIONS_CHANGED";
    }

    public static AppError NotFound(Guid roleId) => AppError.NotFound(Codes.NotFound, $"Role '{roleId}' was not found.");

    /// <summary>A role named in a user's roles.</summary>
    public static AppError NotFound(string name) => AppError.NotFound(Codes.NotFound, $"There is no workspace role '{name}'.");

    public static AppError NameTaken(string name) => AppError.Conflict(Codes.NameTaken, $"A role named '{name}' already exists.");

    public static AppError IsSystem(string name) =>
        AppError.Conflict(Codes.IsSystem, $"'{name}' is a system role: it cannot be renamed or deleted.");

    public static AppError InUse(string name, int users) =>
        AppError.Conflict(Codes.InUse, $"{(users == 1 ? "1 user has" : $"{users} users have")} the role '{name}'. Give them another role first.");

    public static AppError PermissionsFixed(string name) =>
        AppError.Conflict(Codes.PermissionsFixed, $"'{name}' holds every permission; this cannot be changed.");

    public static AppError PermissionsChanged =>
        AppError.Conflict(Codes.PermissionsChanged, "Someone else changed these permissions at the same moment. Reload and try again.");
}
