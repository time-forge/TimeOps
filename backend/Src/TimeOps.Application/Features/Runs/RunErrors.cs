using TimeOps.Application.Common;

namespace TimeOps.Application.Features.Runs;

public static class RunErrors
{
    public static class Codes
    {
        public const string NotFound = "RUN_NOT_FOUND";
        public const string ServerBusy = "RUN_SERVER_BUSY";
        public const string InputInvalid = "RUN_INPUT_INVALID";
        public const string UnsupportedServer = "RUN_UNSUPPORTED_SERVER";
        public const string NotCancellable = "RUN_NOT_CANCELLABLE";
        public const string Active = "RUN_ACTIVE";
        public const string ClusterBusy = "RUN_CLUSTER_BUSY";
        public const string DockerBusy = "RUN_DOCKER_BUSY";
    }

    private const int BadRequest = 400;
    private const string InputsField = "inputs.";
    private const string InputInvalidMessage = "Some profile inputs are invalid.";

    public static AppError NotFound(Guid runId) => AppError.NotFound(Codes.NotFound, $"Run '{runId}' was not found.");

    public static AppError ServerBusy(string server) =>
        AppError.Conflict(Codes.ServerBusy, $"Server '{server}' already has a queued or running run. Wait for it or cancel it.");

    /// <summary>Best-effort check across tables: a Docker application run is deploying to this server.</summary>
    public static AppError DockerBusy(string server) =>
        AppError.Conflict(Codes.DockerBusy,
            $"Server '{server}' is a Docker host with a queued or running Docker application run. Wait for it or cancel it.");

    /// <summary>Best-effort check across tables: an application run is deploying to a cluster this server is a node of.</summary>
    public static AppError ClusterBusy(string server) =>
        AppError.Conflict(Codes.ClusterBusy,
            $"Server '{server}' is a node of a cluster with a queued or running application run. Wait for it or cancel it.");

    public static AppError InputInvalid(IReadOnlyDictionary<string, string> errors)
    {
        // Input names are profile identifiers: kept as written (no camelCase), under "inputs.<name>".
        var details = errors.ToDictionary(e => InputsField + e.Key, e => new[] { $"'{e.Key}' {e.Value}." });
        return AppError.WithDetails(BadRequest, Codes.InputInvalid, InputInvalidMessage, details);
    }

    public static AppError UnsupportedServer(string profile, string os, string arch) =>
        AppError.BadRequest(Codes.UnsupportedServer, $"Profile '{profile}' does not support {os} on {arch}.");

    public static AppError NotCancellable(string status) =>
        AppError.Conflict(Codes.NotCancellable, $"The run is {status} and cannot be cancelled.");

    public static AppError Active(Guid runId) =>
        AppError.Conflict(Codes.Active, $"Run '{runId}' is queued or running. Cancel it or wait for it to finish, then delete it.");
}
