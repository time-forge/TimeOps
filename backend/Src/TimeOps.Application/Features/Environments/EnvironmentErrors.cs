using TimeOps.Application.Common;

namespace TimeOps.Application.Features.Environments;

public static class EnvironmentErrors
{
    public static class Codes
    {
        public const string NotFound = "ENVIRONMENT_NOT_FOUND";
        public const string NameTaken = "ENVIRONMENT_NAME_TAKEN";
        public const string InUse = "ENVIRONMENT_IN_USE";
        public const string Limit = "ENVIRONMENT_LIMIT";
        public const string OrderInvalid = "ENVIRONMENT_ORDER_INVALID";
        public const string NotAllowed = "ENVIRONMENT_NOT_ALLOWED";
        public const string ConfirmationRequired = "ENVIRONMENT_CONFIRMATION_REQUIRED";
    }

    public static AppError NotFound(Guid environmentId) =>
        AppError.NotFound(Codes.NotFound, $"Environment '{environmentId}' was not found.");

    public static AppError NameTaken(string name) =>
        AppError.Conflict(Codes.NameTaken, $"An environment named '{name}' already exists in this workspace.");

    public static AppError InUse(string name, IEnumerable<string> groups) =>
        AppError.Conflict(Codes.InUse,
            $"Environment '{name}' is named by the scopes of variable group(s) {string.Join(", ", groups)}. Change those scopes first: removing them would let the groups be used anywhere.");

    public static AppError Limit(int max) =>
        AppError.BadRequest(Codes.Limit, $"A workspace has at most {max} environments.");

    public static AppError OrderInvalid =>
        AppError.BadRequest(Codes.OrderInvalid, "List every environment of the workspace exactly once.");

    public static AppError NotAllowed(string? environment, string @namespace, IEnumerable<string> allowed) =>
        AppError.BadRequest(Codes.NotAllowed,
            $"Namespace '{@namespace}' of this cluster only takes environment(s) {string.Join(", ", allowed)}; {(environment is null ? "no environment" : $"'{environment}'")} is not allowed there.");

    public static AppError NotAllowedOnDockerHost(string? environment, string dockerHost, IEnumerable<string> allowed) =>
        AppError.BadRequest(Codes.NotAllowed,
            $"Docker host '{dockerHost}' only takes environment(s) {string.Join(", ", allowed)}; {(environment is null ? "no environment" : $"'{environment}'")} is not allowed there.");

    public static AppError ConfirmationRequired(string environment) =>
        AppError.BadRequest(Codes.ConfirmationRequired,
            $"'{environment}' is a protected environment: type its name to confirm.");
}
