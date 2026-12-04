using TimeOps.Application.Common;

namespace TimeOps.Application.Features.Docker;

public static class DockerHostErrors
{
    public static class Codes
    {
        public const string NotFound = "DOCKER_HOST_NOT_FOUND";
        public const string NameTaken = "DOCKER_HOST_NAME_TAKEN";
        public const string ServerTaken = "DOCKER_HOST_SERVER_TAKEN";
        public const string HasApplications = "DOCKER_HOST_HAS_APPLICATIONS";
        public const string Unreachable = "DOCKER_HOST_UNREACHABLE";
    }

    private const int BadGateway = 502;

    public static AppError NotFound(Guid hostId) =>
        AppError.NotFound(Codes.NotFound, $"Docker host '{hostId}' was not found.");

    public static AppError NameTaken(string name) =>
        AppError.Conflict(Codes.NameTaken, $"A Docker host named '{name}' already exists in this workspace.");

    public static AppError ServerTaken(string server) =>
        AppError.Conflict(Codes.ServerTaken, $"Server '{server}' already is a Docker host.");

    public static AppError HasApplications(string name) =>
        AppError.Conflict(Codes.HasApplications, $"Docker host '{name}' has applications. Delete them first.");

    /// <summary>SSH or docker failed on the host (the message says which, without secrets).</summary>
    public static AppError Unreachable(string name, string reason) =>
        AppError.WithStatus(BadGateway, Codes.Unreachable, $"Docker host '{name}': {reason}");
}

public static class DockerAppErrors
{
    public static class Codes
    {
        public const string NotFound = "DOCKER_APP_NOT_FOUND";
        public const string NameTaken = "DOCKER_APP_NAME_TAKEN";
        public const string Deployed = "DOCKER_APP_DEPLOYED";
        public const string RunActive = "DOCKER_APP_RUN_ACTIVE";
        public const string HostBusy = "DOCKER_APP_HOST_BUSY";
        public const string ServerBusy = "DOCKER_APP_SERVER_BUSY";
        public const string NothingToUninstall = "DOCKER_APP_NOTHING_TO_UNINSTALL";
        public const string SecretUnknown = "DOCKER_APP_SECRET_UNKNOWN";
        public const string SecretGroupUnknown = "DOCKER_APP_SECRET_GROUP_UNKNOWN";
        public const string SecretGroupScoped = "DOCKER_APP_SECRET_GROUP_SCOPED";
    }

    public static AppError NotFound(Guid appId) =>
        AppError.NotFound(Codes.NotFound, $"Docker application '{appId}' was not found.");

    public static AppError NameTaken(string name, string host) =>
        AppError.Conflict(Codes.NameTaken, $"A Docker application named '{name}' already exists on Docker host '{host}'.");

    public static AppError Deployed(string name) =>
        AppError.Conflict(Codes.Deployed,
            $"Docker application '{name}' is deployed. Uninstall it first, or forget it (removes it from TimeOps only).");

    public static AppError RunActive(string name) =>
        AppError.Conflict(Codes.RunActive, $"Docker application '{name}' has a queued or running run. Wait for it or cancel it first.");

    public static AppError HostBusy(string app, string mode) =>
        AppError.Conflict(Codes.HostBusy,
            $"The Docker host already has a queued or running run ({mode} of '{app}'). Wait for it or cancel it.");

    public static AppError ServerBusy =>
        AppError.Conflict(Codes.ServerBusy, "A provisioning run is queued or running on the Docker host's server. Wait for it or cancel it.");

    /// <summary>References to secrets no attached group holds; each with the closest name of those groups when one is near.</summary>
    public static AppError SecretUnknown(IEnumerable<(string Name, string? Suggestion)> missing) =>
        AppError.BadRequest(Codes.SecretUnknown, string.Join(" ", missing.Select(m => m.Suggestion is null
            ? $"Secret {m.Name} is not in the application's secret groups."
            : $"Secret {m.Name} is not in the application's secret groups. Did you mean {m.Suggestion}?")));

    public static AppError SecretGroupUnknown(IEnumerable<Guid> ids) =>
        AppError.BadRequest(Codes.SecretGroupUnknown, $"Secret group(s) {string.Join(", ", ids)} do not exist in this workspace.");

    /// <summary>Groups with scopes name clusters and namespaces; Docker applications may attach unrestricted groups only (for now).</summary>
    public static AppError SecretGroupScoped(IEnumerable<string> groups) =>
        AppError.BadRequest(Codes.SecretGroupScoped,
            $"Secret group(s) {string.Join(", ", groups)} have scopes (clusters, namespaces, environments): Docker applications can attach only groups without scopes for now.");

    public static AppError NothingToUninstall(string name) =>
        AppError.BadRequest(Codes.NothingToUninstall, $"Docker application '{name}' has nothing deployed to uninstall.");

}

public static class DockerAppRunErrors
{
    public static class Codes
    {
        public const string NotFound = "DOCKER_APP_RUN_NOT_FOUND";
        public const string NotCancellable = "DOCKER_APP_RUN_NOT_CANCELLABLE";
        public const string OtherApplication = "DOCKER_APP_RUN_OTHER_APPLICATION";
    }

    public static AppError NotFound(Guid runId) =>
        AppError.NotFound(Codes.NotFound, $"Docker application run '{runId}' was not found.");

    public static AppError NotCancellable(string status) =>
        AppError.Conflict(Codes.NotCancellable, $"The run is {status}: only queued or running runs can be cancelled.");

    public static AppError OtherApplication(Guid runId) =>
        AppError.BadRequest(Codes.OtherApplication, $"Run '{runId}' belongs to another Docker application.");
}
