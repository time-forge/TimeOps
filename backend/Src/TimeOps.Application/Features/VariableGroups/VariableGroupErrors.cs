using TimeOps.Application.Common;

namespace TimeOps.Application.Features.SecretGroups;

public static class SecretGroupErrors
{
    public static class Codes
    {
        public const string NotFound = "SECRET_GROUP_NOT_FOUND";
        public const string NameTaken = "SECRET_GROUP_NAME_TAKEN";
        public const string Default = "SECRET_GROUP_DEFAULT";
        public const string NotEmpty = "SECRET_GROUP_NOT_EMPTY";
        public const string InUse = "SECRET_GROUP_IN_USE";
        public const string ScopeExcludesApps = "SECRET_GROUP_SCOPE_EXCLUDES_APPS";
        public const string ClusterUnknown = "SECRET_GROUP_CLUSTER_UNKNOWN";
    }

    public static AppError NotFound(Guid groupId) =>
        AppError.NotFound(Codes.NotFound, $"Variable group '{groupId}' was not found.");

    public static AppError NameTaken(string name) =>
        AppError.Conflict(Codes.NameTaken, $"A variable group named '{name}' already exists in this workspace.");

    public static AppError Default =>
        AppError.Conflict(Codes.Default, "The default variable group cannot be deleted.");

    public static AppError NotEmpty(string name, int secrets, int variables) =>
        AppError.Conflict(Codes.NotEmpty, $"Variable group '{name}' still holds {secrets} secret(s) and {variables} variable(s). Delete them first.");

    public static AppError InUse(string name, IEnumerable<string> apps) =>
        AppError.Conflict(Codes.InUse, $"Variable group '{name}' is attached to {string.Join(", ", apps)}. Detach it first.");

    public static AppError ScopeExcludesApps(string name, IEnumerable<string> apps) =>
        AppError.Conflict(Codes.ScopeExcludesApps,
            $"These scopes would exclude applications attached to '{name}': {string.Join(", ", apps)}. Detach the group from them or widen the scopes.");

    public static AppError ClusterUnknown(Guid clusterId) =>
        AppError.BadRequest(Codes.ClusterUnknown, $"Cluster '{clusterId}' is not in this workspace.");
}
