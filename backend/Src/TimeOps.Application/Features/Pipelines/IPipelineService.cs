using FluentResults;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Pipelines;

namespace TimeOps.Application.Features.Pipelines;

/// <summary>The pipelines of a workspace: their files.</summary>
public interface IPipelineService
{
    Task<Result<IReadOnlyList<PipelineResponse>>> ListAsync(Guid workspaceId, CancellationToken ct);

    Task<Result<PipelineDetailResponse>> GetAsync(Guid workspaceId, Guid pipelineId, CancellationToken ct);

    Task<Result<PipelineDetailResponse>> CreateAsync(Guid workspaceId, CreatePipelineRequest request, string createdBy, CancellationToken ct);

    Task<Result<PipelineDetailResponse>> UpdateAsync(Guid workspaceId, Guid pipelineId, UpdatePipelineRequest request, string updatedBy,
        CancellationToken ct);

    /// <summary>With its runs; the builds they started stay. Refused while a run is queued or running.</summary>
    Task<Result> DeleteAsync(Guid workspaceId, Guid pipelineId, CancellationToken ct);

    /// <summary>The checks of a save, without saving; a name already taken is not one of them.</summary>
    Task<Result<PipelineValidationResponse>> ValidateAsync(Guid workspaceId, ValidatePipelineRequest request, CancellationToken ct);
}

/// <summary>Runs of a pipeline: start, read, cancel.</summary>
public interface IPipelineRunService
{
    /// <summary>
    /// Queues a run of the saved file. One active run per pipeline. What the deploy steps need of the current user
    /// (permissions, the names of protected environments) is checked here: the worker that executes the run has no user.
    /// </summary>
    Task<Result<PipelineRunResponse>> StartAsync(Guid workspaceId, Guid pipelineId, StartPipelineRunRequest request, string triggeredBy,
        CancellationToken ct);

    /// <summary>
    /// Queues a run of only the deploy steps of an earlier successful run, with its file and its tag: going back to (or forward
    /// to) a version without building it.
    /// </summary>
    Task<Result<PipelineRunResponse>> DeployAsync(Guid workspaceId, Guid runId, DeployPipelineRunRequest request, string triggeredBy,
        CancellationToken ct);

    Task<Result<PagedResponse<PipelineRunResponse>>> ListAsync(Guid workspaceId, Guid pipelineId, PipelineRunListRequest request, CancellationToken ct);

    Task<Result<PipelineRunDetailResponse>> GetAsync(Guid workspaceId, Guid runId, CancellationToken ct);

    /// <summary>Cancels the run and what it waits for (a build, an apply).</summary>
    Task<Result<PipelineRunResponse>> CancelAsync(Guid workspaceId, Guid runId, CancellationToken ct);
}

/// <summary>Executes one claimed run (worker side).</summary>
public interface IPipelineRunExecutionService
{
    Task ExecuteAsync(Guid runId, CancellationToken ct);
}

/// <summary>Wakes the pipeline worker; the table stays the source of truth.</summary>
public interface IPipelineRunQueue
{
    void Enqueue(Guid runId);

    IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken ct);
}

/// <summary>Live pipeline events for viewers (SignalR <c>/hubs/pipelines</c> in the Api).</summary>
public interface IPipelineEvents
{
    Task StatusAsync(Guid runId, PipelineRunResponse run);

    Task StepAsync(Guid runId, PipelineRunStepResponse step);
}
