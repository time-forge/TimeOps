using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;

namespace TimeOps.Contracts.Pipelines;

/// <summary>A new pipeline; its name is the file's <c>metadata.name</c>.</summary>
public sealed record CreatePipelineRequest(string Yaml);

public sealed record UpdatePipelineRequest(string Yaml);

public sealed record ValidatePipelineRequest(string Yaml);

/// <summary>The result of checking a file, the names it uses included. <see cref="Line"/>: null when the error has none.</summary>
public sealed record PipelineValidationResponse(bool Valid, string? Error, int? Line, string? Name);

/// <summary>A pipeline in the list, with its newest run.</summary>
public sealed record PipelineResponse(
    Guid Id,
    string Name,
    PipelineRunResponse? LastRun,
    string CreatedBy,
    DateTime CreatedAt,
    string? UpdatedBy,
    DateTime? UpdatedAt);

public sealed record PipelineDetailResponse(PipelineResponse Pipeline, string Yaml);

/// <summary>Starts a run.</summary>
/// <param name="Commits">Source name → commit SHA. A source left out builds the newest commit of its branch.</param>
/// <param name="ConfirmEnvironments">The names of the protected environments its deploy steps reach (ignoring case).</param>
public sealed record StartPipelineRunRequest(IReadOnlyDictionary<string, string>? Commits = null, IReadOnlyList<string>? ConfirmEnvironments = null);

/// <summary>Deploys the version of an earlier run again.</summary>
/// <param name="ConfirmEnvironments">As for a start.</param>
public sealed record DeployPipelineRunRequest(IReadOnlyList<string>? ConfirmEnvironments = null);

public sealed record PipelineRunListRequest(int? Page, int? PageSize);

/// <summary>What a run builds from one source.</summary>
/// <param name="Branch">Null = the repository's default branch.</param>
/// <param name="Commit">Null until the run resolved the branch.</param>
public sealed record PipelineRunSourceResponse(string Name, Guid RepositoryId, string RepositoryName, string? Branch, string? Commit);

/// <param name="DeployOfRunId">Set: only the deploy steps run, with the version this earlier run built (it may be deleted).</param>
public sealed record PipelineRunResponse(
    Guid Id,
    Guid PipelineId,
    string PipelineName,
    int Number,
    string Tag,
    Guid DockerHostId,
    string DockerHostName,
    IReadOnlyList<PipelineRunSourceResponse> Sources,
    RunStatus Status,
    string TriggeredBy,
    DateTime QueuedAt,
    DateTime? StartedAt,
    DateTime? FinishedAt,
    string? ErrorMessage,
    Guid? DeployOfRunId);

public enum PipelineStepStatus
{
    Pending,
    Running,
    Succeeded,
    Failed,
    Cancelled,
    Interrupted,

    /// <summary>Never started: an earlier step did not succeed.</summary>
    Skipped,
}

public enum PipelineStepChildKind
{
    /// <summary>A build run (<c>/builds/{id}</c>, <c>/hubs/builds</c>).</summary>
    Build,

    /// <summary>An apply of a Docker application (<c>/docker-app-runs/{id}</c>, <c>/hubs/runs</c>).</summary>
    DockerApp,
}

/// <summary>A run a step started; its log is read from its own kind.</summary>
public sealed record PipelineStepChildResponse(PipelineStepChildKind Kind, Guid RunId, string Label);

/// <param name="Type">As in the file: <c>build</c>, <c>deploy</c>.</param>
/// <param name="Message">What the step waits for, or why it failed.</param>
public sealed record PipelineRunStepResponse(
    Guid Id,
    int Sequence,
    string Name,
    string Type,
    PipelineStepStatus Status,
    string? Message,
    DateTime? StartedAt,
    DateTime? FinishedAt,
    IReadOnlyList<PipelineStepChildResponse> Children);

/// <param name="Yaml">The file this run executes (a later change of the pipeline does not touch it).</param>
public sealed record PipelineRunDetailResponse(PipelineRunResponse Run, IReadOnlyList<PipelineRunStepResponse> Steps, string Yaml);
