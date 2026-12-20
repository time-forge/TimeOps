using TimeOps.Application.Common;

namespace TimeOps.Application.Features.Apps;

public static class AppErrors
{
    public static class Codes
    {
        public const string NotFound = "APP_NOT_FOUND";
        public const string NameTaken = "APP_NAME_TAKEN";
        public const string NotUninstalled = "APP_NOT_UNINSTALLED";
        public const string RunActive = "APP_RUN_ACTIVE";
        public const string ClusterBusy = "APP_CLUSTER_BUSY";
        public const string ServerBusy = "APP_SERVER_BUSY";
        public const string NothingToUninstall = "APP_NOTHING_TO_UNINSTALL";
        public const string SecretUnknown = "APP_SECRET_UNKNOWN";
        public const string VariableUnknown = "APP_VARIABLE_UNKNOWN";
        public const string VariableGroupUnknown = "APP_VARIABLE_GROUP_UNKNOWN";
        public const string VariableGroupNotAllowed = "APP_VARIABLE_GROUP_NOT_ALLOWED";
        public const string SourceRepositoryUnknown = "APP_SOURCE_REPOSITORY_UNKNOWN";
    }

    public static AppError SourceRepositoryUnknown(Guid repositoryId) =>
        AppError.BadRequest(Codes.SourceRepositoryUnknown, $"Repository '{repositoryId}' is not connected in this workspace.");

    public static AppError NotFound(Guid appId) =>
        AppError.NotFound(Codes.NotFound, $"Application '{appId}' was not found.");

    public static AppError NameTaken(string name, string @namespace) =>
        AppError.Conflict(Codes.NameTaken, $"An application named '{name}' already exists in namespace '{@namespace}' of this cluster.");

    public static AppError NotUninstalled(string name) =>
        AppError.Conflict(Codes.NotUninstalled,
            $"Application '{name}' still has objects in the cluster. Uninstall it first, or forget it (removes it from TimeOps only).");

    public static AppError ClusterBusy(string app, string mode) =>
        AppError.Conflict(Codes.ClusterBusy,
            $"The cluster already has a queued or running application run ({mode} of '{app}'). Wait for it or cancel it.");

    public static AppError ServerBusy =>
        AppError.Conflict(Codes.ServerBusy, "A provisioning run is queued or running on one of the cluster's servers. Wait for it or cancel it.");

    public static AppError NothingToUninstall(string app) =>
        AppError.BadRequest(Codes.NothingToUninstall, $"Application '{app}' has nothing deployed to uninstall.");


    public static AppError RunActive(string name) =>
        AppError.Conflict(Codes.RunActive, $"Application '{name}' has a queued or running run. Wait for it or cancel it first.");

    /// <summary>References to secrets no attached group holds; each with the closest name of those groups when one is near.</summary>
    public static AppError SecretUnknown(IEnumerable<(string Name, string? Suggestion)> missing) =>
        AppError.BadRequest(Codes.SecretUnknown, string.Join(" ", missing.Select(m => m.Suggestion is null
            ? $"Secret {m.Name} is not in the application's variable groups."
            : $"Secret {m.Name} is not in the application's variable groups. Did you mean {m.Suggestion}?")));

    public static AppError VariableUnknown(IEnumerable<(string Name, string? Suggestion)> missing) =>
        AppError.BadRequest(Codes.VariableUnknown, string.Join(" ", missing.Select(m => m.Suggestion is null
            ? $"Variable {m.Name} is not in the application's variable groups."
            : $"Variable {m.Name} is not in the application's variable groups. Did you mean {m.Suggestion}?")));

    public static AppError VariableGroupUnknown(IEnumerable<Guid> ids) =>
        AppError.BadRequest(Codes.VariableGroupUnknown, $"Variable group(s) {string.Join(", ", ids)} do not exist in this workspace.");

    /// <summary>Attached groups whose scopes do not allow the application's cluster and namespace.</summary>
    public static AppError VariableGroupNotAllowed(IEnumerable<string> groups, string clusterName, string @namespace) =>
        AppError.BadRequest(Codes.VariableGroupNotAllowed,
            $"Variable group(s) {string.Join(", ", groups)} cannot be used in namespace '{@namespace}' of cluster '{clusterName}' (see the group's scopes).");
}
