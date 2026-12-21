using TimeOps.Application.Common;
using TimeOps.Application.Features.Environments;

namespace TimeOps.Application.Features.Pipelines;

public static class PipelineErrors
{
    public static class Codes
    {
        public const string NotFound = "PIPELINE_NOT_FOUND";
        public const string NameTaken = "PIPELINE_NAME_TAKEN";
        public const string Invalid = "PIPELINE_INVALID";
        public const string RunActive = "PIPELINE_RUN_ACTIVE";
        public const string RunNotFound = "PIPELINE_RUN_NOT_FOUND";
        public const string RunNotCancellable = "PIPELINE_RUN_NOT_CANCELLABLE";
        public const string SourceUnknown = "PIPELINE_SOURCE_UNKNOWN";
        public const string RunNotDeployable = "PIPELINE_RUN_NOT_DEPLOYABLE";
    }

    /// <summary>Field the errors of the file are attached to (the editor).</summary>
    public const string YamlField = "yaml";

    /// <summary>Field listing the protected environments still to confirm (the start dialog).</summary>
    public const string ConfirmField = "confirmEnvironments";

    private const int BadRequest = 400;

    public static AppError NotFound(Guid pipelineId) => AppError.NotFound(Codes.NotFound, $"Pipeline '{pipelineId}' was not found.");

    public static AppError NameTaken(string name) =>
        AppError.Conflict(Codes.NameTaken, $"A pipeline named '{name}' already exists in this workspace.");

    /// <summary>The file does not parse, or names something the workspace does not have.</summary>
    public static AppError Invalid(string message) =>
        AppError.WithDetails(BadRequest, Codes.Invalid, message, new Dictionary<string, string[]> { [YamlField] = [message] });

    public static AppError HostMissing(string name) => Invalid($"spec.dockerHost: this workspace has no Docker host named '{name}'.");

    public static AppError RepositoryMissing(string source, string name) =>
        Invalid($"spec.sources.{source}.repository: this workspace has no repository named '{name}'.");

    public static AppError AppMissing(string step, string app, string host) =>
        Invalid($"Step '{step}': Docker host '{host}' has no application named '{app}'.");

    public static AppError GroupMissing(string step, string group) =>
        Invalid($"Step '{step}': this workspace has no variable group named '{group}'.");

    public static AppError GroupScoped(string step, string group) =>
        Invalid($"Step '{step}': variable group '{group}' has scopes; Docker applications use only groups without scopes.");

    public static AppError VariableNotUsed(string step, string app, string variable) =>
        Invalid($"Step '{step}': application '{app}' does not use ${{{{ vars.{variable} }}}} in its compose file.");

    public static AppError GroupNotAttached(string step, string app, string group) =>
        Invalid($"Step '{step}': application '{app}' does not have variable group '{group}' attached.");

    public static AppError VariableFromOtherGroup(string step, string app, string variable, string group, string hiding) =>
        Invalid($"Step '{step}': application '{app}' reads {variable} from group '{hiding}', which comes after '{group}'.");

    /// <summary>The code of an application's own apply; <paramref name="environments"/>: every name still to type.</summary>
    public static AppError ConfirmationRequired(IReadOnlyList<string> environments) =>
        AppError.WithDetails(BadRequest, EnvironmentErrors.Codes.ConfirmationRequired,
            $"This run deploys to protected environment(s) {string.Join(", ", environments.Select(e => $"'{e}'"))}: type the name to confirm.",
            new Dictionary<string, string[]> { [ConfirmField] = [.. environments] });

    public static AppError RunNotDeployable(int number) =>
        AppError.Conflict(Codes.RunNotDeployable, $"Run #{number} cannot be deployed again: only a successful run with a deploy step can.");

    public static AppError RunActive(string name) =>
        AppError.Conflict(Codes.RunActive, $"Pipeline '{name}' has a run in progress. Wait for it or cancel it.");

    public static AppError RunNotFound(Guid runId) => AppError.NotFound(Codes.RunNotFound, $"Pipeline run '{runId}' was not found.");

    public static AppError RunNotCancellable(string status) =>
        AppError.Conflict(Codes.RunNotCancellable, $"The run is {status}: only queued or running runs can be cancelled.");

    public static AppError SourceUnknown(string source) =>
        AppError.BadRequest(Codes.SourceUnknown, $"The pipeline has no source named '{source}'.");
}
