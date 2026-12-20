using TimeOps.Application.Common;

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
    }

    /// <summary>Field the errors of the file are attached to (the editor).</summary>
    public const string YamlField = "yaml";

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

    public static AppError RunActive(string name) =>
        AppError.Conflict(Codes.RunActive, $"Pipeline '{name}' has a run in progress. Wait for it or cancel it.");

    public static AppError RunNotFound(Guid runId) => AppError.NotFound(Codes.RunNotFound, $"Pipeline run '{runId}' was not found.");

    public static AppError RunNotCancellable(string status) =>
        AppError.Conflict(Codes.RunNotCancellable, $"The run is {status}: only queued or running runs can be cancelled.");

    public static AppError SourceUnknown(string source) =>
        AppError.BadRequest(Codes.SourceUnknown, $"The pipeline has no source named '{source}'.");
}
