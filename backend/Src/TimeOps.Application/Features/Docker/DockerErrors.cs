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
        public const string VariableUnknown = "DOCKER_APP_VARIABLE_UNKNOWN";
        public const string VariableGroupUnknown = "DOCKER_APP_VARIABLE_GROUP_UNKNOWN";
        public const string VariableGroupScoped = "DOCKER_APP_VARIABLE_GROUP_SCOPED";
        public const string TemplateUnknown = "DOCKER_APP_TEMPLATE_UNKNOWN";
        public const string TemplateInputInvalid = "DOCKER_APP_TEMPLATE_INPUT_INVALID";
        public const string TemplateMismatch = "DOCKER_APP_TEMPLATE_MISMATCH";
        public const string LimitsTemplateOnly = "DOCKER_APP_LIMITS_TEMPLATE_ONLY";
        public const string TemplateValueNotFound = "DOCKER_APP_TEMPLATE_VALUE_NOT_FOUND";
        public const string TemplateValuesUnreadable = "DOCKER_APP_TEMPLATE_VALUES_UNREADABLE";
        public const string System = "DOCKER_APP_SYSTEM";
        public const string SystemEnvironment = "DOCKER_APP_SYSTEM_ENVIRONMENT";
        public const string NameReserved = "DOCKER_APP_NAME_RESERVED";
        public const string NoContainers = "DOCKER_APP_NO_CONTAINERS";
        public const string UninstallFailed = "DOCKER_APP_UNINSTALL_FAILED";
        public const string UninstallStillRunning = "DOCKER_APP_UNINSTALL_STILL_RUNNING";
    }

    public static AppError NotFound(Guid appId) =>
        AppError.NotFound(Codes.NotFound, $"Docker application '{appId}' was not found.");

    public static AppError NameTaken(string name, string host) =>
        AppError.Conflict(Codes.NameTaken, $"A Docker application named '{name}' already exists on Docker host '{host}'.");

    public static AppError Deployed(string name) =>
        AppError.Conflict(Codes.Deployed,
            $"Docker application '{name}' is deployed. Uninstall it first, or forget it (removes it from TimeOps only).");

    /// <summary>Key of the run id in <see cref="AppError.Details"/> of the uninstall-before-delete errors.</summary>
    public const string RunIdDetail = "runId";

    /// <summary>Delete with uninstall: the uninstall run did not succeed (failed, cancelled, interrupted); nothing was deleted.</summary>
    public static AppError UninstallFailed(string name, Guid? runId) =>
        AppError.WithDetails(409, Codes.UninstallFailed,
            $"Uninstalling Docker application '{name}' did not succeed, so it was not deleted. See the uninstall run's log, then try again.",
            RunDetails(runId));

    /// <summary>Delete with uninstall: the uninstall run did not end in time; it goes on, nothing was deleted yet.</summary>
    public static AppError UninstallStillRunning(string name, Guid runId) =>
        AppError.WithDetails(409, Codes.UninstallStillRunning,
            $"Docker application '{name}' is still uninstalling, so it was not deleted yet. Delete it again once the run finished.",
            RunDetails(runId));

    private static Dictionary<string, string[]> RunDetails(Guid? runId) =>
        runId is { } id ? new() { [RunIdDetail] = [id.ToString()] } : [];

    public static AppError RunActive(string name) =>
        AppError.Conflict(Codes.RunActive, $"Docker application '{name}' has a queued or running run. Wait for it or cancel it first.");

    public static AppError HostBusy(string app, string mode) =>
        AppError.Conflict(Codes.HostBusy,
            $"The Docker host already has a queued or running run ({mode} of '{app}'). Wait for it or cancel it.");

    /// <summary>No longer returned since runs queue per host (spec 2026-12-14-docker-run-queue-design); the code stays reserved.</summary>
    public static AppError ServerBusy =>
        AppError.Conflict(Codes.ServerBusy, "A provisioning run is queued or running on the Docker host's server. Wait for it or cancel it.");

    /// <summary>References to secrets no attached group holds; each with the closest name of those groups when one is near.</summary>
    public static AppError SecretUnknown(IEnumerable<(string Name, string? Suggestion)> missing) =>
        AppError.BadRequest(Codes.SecretUnknown, string.Join(" ", missing.Select(m => m.Suggestion is null
            ? $"Secret {m.Name} is not in the application's variable groups."
            : $"Secret {m.Name} is not in the application's variable groups. Did you mean {m.Suggestion}?")));

    /// <summary>As <see cref="SecretUnknown"/>, for variables.</summary>
    public static AppError VariableUnknown(IEnumerable<(string Name, string? Suggestion)> missing) =>
        AppError.BadRequest(Codes.VariableUnknown, string.Join(" ", missing.Select(m => m.Suggestion is null
            ? $"Variable {m.Name} is not in the application's variable groups."
            : $"Variable {m.Name} is not in the application's variable groups. Did you mean {m.Suggestion}?")));

    public static AppError VariableGroupUnknown(IEnumerable<Guid> ids) =>
        AppError.BadRequest(Codes.VariableGroupUnknown, $"Variable group(s) {string.Join(", ", ids)} do not exist in this workspace.");

    /// <summary>Groups with scopes name clusters and namespaces; Docker applications may attach unrestricted groups only (for now).</summary>
    public static AppError VariableGroupScoped(IEnumerable<string> groups) =>
        AppError.BadRequest(Codes.VariableGroupScoped,
            $"Variable group(s) {string.Join(", ", groups)} have scopes (clusters, namespaces, environments): Docker applications can attach only groups without scopes for now.");

    public static AppError TemplateUnknown(string template) =>
        AppError.BadRequest(Codes.TemplateUnknown, $"There is no Docker template named '{template}'.");

    private const string InputsField = "inputs.";
    private const int BadRequest = 400;

    /// <summary>Problems by input name, in <c>details["inputs.&lt;name&gt;"]</c>.</summary>
    public static AppError TemplateInputInvalid(IReadOnlyDictionary<string, string> problems) =>
        AppError.WithDetails(BadRequest, Codes.TemplateInputInvalid, "Some template inputs are not valid.",
            problems.ToDictionary(p => InputsField + p.Key, p => new[] { $"'{p.Key}' {p.Value}." }));

    private const string UnreadableProblem = "cannot be decrypted (the encryption keys of this installation changed): enter it again";

    /// <summary>A stored secret input left empty on edit while the stored values do not decrypt: never replaced silently.</summary>
    public static AppError TemplateInputUnreadable(string input) =>
        TemplateInputInvalid(new Dictionary<string, string> { [input] = UnreadableProblem });

    /// <summary>The input is not a secret input of the application's template stored on the application (it may reference a workspace secret).</summary>
    public static AppError TemplateValueNotFound(string name, string input) =>
        AppError.NotFound(Codes.TemplateValueNotFound, $"Docker application '{name}' stores no value for input '{input}'.");

    public static AppError TemplateValuesUnreadable(string name) =>
        AppError.Conflict(Codes.TemplateValuesUnreadable,
            $"The stored secret inputs of Docker application '{name}' cannot be decrypted (the encryption keys of this installation changed). Enter them again with Edit settings.");

    public static AppError LimitsTemplateOnly =>
        AppError.BadRequest(Codes.LimitsTemplateOnly,
            "Resource limits are set on template applications only: write deploy.resources.limits in the compose file instead.");

    public static AppError TemplateMismatch(bool template) =>
        AppError.BadRequest(Codes.TemplateMismatch, template
            ? "This Docker application comes from a template: change its inputs, not its compose file."
            : "This Docker application has no template: change its compose file, not template inputs.");

    public static AppError NothingToUninstall(string name) =>
        AppError.BadRequest(Codes.NothingToUninstall, $"Docker application '{name}' has nothing deployed to uninstall.");

    /// <summary>Start / stop / restart of an application whose project has no container on its host (never applied, or removed).</summary>
    public static AppError NoContainers(string name) =>
        AppError.Conflict(Codes.NoContainers, $"Docker application '{name}' has no containers on its host: apply it first.");

    /// <summary>The instance application (TimeOps itself) is managed from Settings → Instance domain only.</summary>
    public static AppError SystemEnvironment(string name) =>
        AppError.BadRequest(Codes.SystemEnvironment,
            $"Docker application '{name}' is run by TimeOps itself and has no environment.");

    public static AppError System(string name) =>
        AppError.Conflict(Codes.System,
            $"Docker application '{name}' is TimeOps itself: it is not edited, run or deleted here, and its one domain changes only in Settings → Instance domain.");

    public static AppError NameReserved(string name) =>
        AppError.BadRequest(Codes.NameReserved, $"The name '{name}' is reserved for TimeOps itself. Choose another name.");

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

public static class DockerContainerErrors
{
    public static class Codes
    {
        public const string NotFound = "DOCKER_CONTAINER_NOT_FOUND";
        public const string Protected = "DOCKER_CONTAINER_PROTECTED";
    }

    public static AppError NotFound(string container, string host) =>
        AppError.NotFound(Codes.NotFound, $"No container '{container}' on Docker host '{host}'.");

    public static AppError Protected(string container) =>
        AppError.Conflict(Codes.Protected, $"Container '{container}' is TimeOps itself: it is not stopped, restarted or deleted from TimeOps.");
}

public static class DockerImageErrors
{
    public static class Codes
    {
        public const string NotFound = "DOCKER_IMAGE_NOT_FOUND";
        public const string InUse = "DOCKER_IMAGE_IN_USE";
        public const string TagNotFound = "DOCKER_IMAGE_TAG_NOT_FOUND";
        public const string LastTag = "DOCKER_IMAGE_LAST_TAG";
    }

    public static AppError TagNotFound(string reference, string image) =>
        AppError.NotFound(Codes.TagNotFound, $"Image '{image}' has no tag '{reference}'.");

    public static AppError LastTag(string reference) =>
        AppError.Conflict(Codes.LastTag, $"'{reference}' is the image's only tag: removing it would delete the image. Use Delete image instead.");

    public static AppError NotFound(string image, string host) =>
        AppError.NotFound(Codes.NotFound, $"No image '{image}' on Docker host '{host}'.");

    public static AppError InUse(string image, IReadOnlyCollection<string> containers) =>
        AppError.Conflict(Codes.InUse, containers.Count > 0
            ? $"Image '{image}' is used by {string.Join(", ", containers)}. Delete those containers first (stopped ones count)."
            : $"Image '{image}' is used by a running container.");
}

public static class DockerNetworkErrors
{
    public static class Codes
    {
        public const string NotFound = "DOCKER_NETWORK_NOT_FOUND";
        public const string Protected = "DOCKER_NETWORK_PROTECTED";
        public const string InUse = "DOCKER_NETWORK_IN_USE";
    }

    public static AppError NotFound(string network, string host) =>
        AppError.NotFound(Codes.NotFound, $"No network '{network}' on Docker host '{host}'.");

    public static AppError Protected(string network) =>
        AppError.Conflict(Codes.Protected, $"Network '{network}' is Docker's or TimeOps' own: it is not deleted from TimeOps.");

    public static AppError InUse(string network, IReadOnlyCollection<string> containers) =>
        AppError.Conflict(Codes.InUse, containers.Count > 0
            ? $"Network '{network}' is used by {string.Join(", ", containers)}. Delete those containers first (stopped ones count)."
            : $"Network '{network}' has containers attached.");
}

public static class DockerVolumeErrors
{
    public static class Codes
    {
        public const string NotFound = "DOCKER_VOLUME_NOT_FOUND";
        public const string InUse = "DOCKER_VOLUME_IN_USE";
        public const string NotDeletable = "DOCKER_VOLUME_NOT_DELETABLE";
    }

    public static AppError NotFound(string volume, string host) =>
        AppError.NotFound(Codes.NotFound, $"No volume '{volume}' on Docker host '{host}'.");

    public static AppError InUse(string volume, IReadOnlyCollection<string> containers) =>
        AppError.Conflict(Codes.InUse, containers.Count > 0
            ? $"Volume '{volume}' is used by {string.Join(", ", containers)}. Uninstall the application first (stopped containers hold their volumes too)."
            : $"Volume '{volume}' is in use. Uninstall the application first.");

    public static AppError NotDeletable(string volume) =>
        AppError.Conflict(Codes.NotDeletable, $"Volume '{volume}' belongs to TimeOps itself (its database): it is not removed from TimeOps.");
}
