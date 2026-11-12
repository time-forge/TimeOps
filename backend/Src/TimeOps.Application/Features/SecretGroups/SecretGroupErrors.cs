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
        AppError.NotFound(Codes.NotFound, $"Secret group '{groupId}' was not found.");

    public static AppError NameTaken(string name) =>
        AppError.Conflict(Codes.NameTaken, $"A secret group named '{name}' already exists in this workspace.");

    public static AppError Default =>
        AppError.Conflict(Codes.Default, "The default secret group cannot be deleted.");

    public static AppError NotEmpty(string name, int count) =>
        AppError.Conflict(Codes.NotEmpty, $"Secret group '{name}' still holds {count} secret(s). Delete them first.");

    public static AppError InUse(string name, IEnumerable<string> apps) =>
        AppError.Conflict(Codes.InUse, $"Secret group '{name}' is attached to {string.Join(", ", apps)}. Detach it first.");

    public static AppError ScopeExcludesApps(string name, IEnumerable<string> apps) =>
        AppError.Conflict(Codes.ScopeExcludesApps,
            $"These scopes would exclude applications attached to '{name}': {string.Join(", ", apps)}. Detach the group from them or widen the scopes.");

    public static AppError ClusterUnknown(Guid clusterId) =>
        AppError.BadRequest(Codes.ClusterUnknown, $"Cluster '{clusterId}' is not in this workspace.");
}
