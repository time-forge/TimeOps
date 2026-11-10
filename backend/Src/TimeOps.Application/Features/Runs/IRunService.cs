using FluentResults;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;

namespace TimeOps.Application.Features.Runs;

public interface IRunService
{
    /// <summary>Queues a run (validates profile, inputs, supported OS, one active run per server) and wakes the worker.</summary>
    Task<Result<RunResponse>> StartAsync(Guid workspaceId, Guid serverId, StartRunRequest request, string triggeredBy, CancellationToken ct);

    /// <summary>Newest first, one page, filtered (validates the query).</summary>
    Task<Result<PagedResponse<RunResponse>>> ListAsync(Guid workspaceId, RunListRequest request, CancellationToken ct);

    Task<Result<RunDetailResponse>> GetAsync(Guid workspaceId, Guid runId, CancellationToken ct);

    /// <summary>Stored lines after <paramref name="afterSeq"/> (unflushed lines come from the live buffer / SignalR).</summary>
    Task<Result<IReadOnlyList<RunLogLine>>> GetLogsAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct);

    Task<Result<RunResponse>> CancelAsync(Guid workspaceId, Guid runId, CancellationToken ct);

    /// <summary>Deletes a finished run with its steps and logs (409 while queued or running).</summary>
    Task<Result> DeleteAsync(Guid workspaceId, Guid runId, CancellationToken ct);

    /// <summary>As <see cref="DeleteAsync"/> for several runs: all or none (an unknown or active run deletes nothing).</summary>
    Task<Result> DeleteManyAsync(Guid workspaceId, DeleteRunsRequest request, CancellationToken ct);

    /// <summary>Buffered (not yet stored) lines, for a viewer subscribing mid-run. Validates the run's workspace.</summary>
    Task<Result<IReadOnlyList<RunLogLine>>> GetLiveLinesAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct);
}

/// <summary>Executes one claimed run (worker). Never throws for run failures; records them on the run.</summary>
public interface IRunExecutionService
{
    Task ExecuteAsync(Guid runId, CancellationToken ct);
}
