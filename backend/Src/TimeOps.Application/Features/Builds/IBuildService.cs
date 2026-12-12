using FluentResults;
using TimeOps.Contracts.Builds;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;

namespace TimeOps.Application.Features.Builds;

/// <summary>Builds of a workspace: start, list, read (with logs), cancel, rebuild.</summary>
public interface IBuildService
{
    Task<Result<BuildRunResponse>> StartAsync(Guid workspaceId, StartBuildRequest request, string triggeredBy, CancellationToken ct);

    /// <summary>A new queued build with the same inputs (a branch revision resolves again).</summary>
    Task<Result<BuildRunResponse>> RebuildAsync(Guid workspaceId, Guid runId, string triggeredBy, CancellationToken ct);

    Task<Result<PagedResponse<BuildRunResponse>>> ListAsync(Guid workspaceId, BuildRunListRequest request, CancellationToken ct);

    Task<Result<BuildRunDetailResponse>> GetAsync(Guid workspaceId, Guid runId, CancellationToken ct);

    /// <summary>Stored lines with a sequence above <paramref name="afterSeq"/>.</summary>
    Task<Result<IReadOnlyList<RunLogLine>>> GetLogsAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct);

    /// <summary>Lines not stored yet (the live buffer) above <paramref name="afterSeq"/>; authorizes a hub subscription.</summary>
    Task<Result<IReadOnlyList<RunLogLine>>> GetLiveLinesAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct);

    Task<Result<BuildRunResponse>> CancelAsync(Guid workspaceId, Guid runId, CancellationToken ct);

    /// <summary>What the New build form offers (path builds on or off, the allowed roots).</summary>
    BuildOptionsResponse GetOptions();
}

/// <summary>Executes one claimed build (worker side).</summary>
public interface IBuildRunExecutionService
{
    Task ExecuteAsync(Guid runId, CancellationToken ct);
}

/// <summary>Wakes the build worker; the table stays the source of truth.</summary>
public interface IBuildRunQueue
{
    void Enqueue(Guid runId);

    IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken ct);
}

/// <summary>Live build events for viewers (SignalR <c>/hubs/builds</c> in the Api).</summary>
public interface IBuildEvents
{
    Task LineAsync(Guid runId, RunLogLine line);

    Task StepAsync(Guid runId, RunStepResponse step);

    Task StatusAsync(Guid runId, BuildRunResponse run);
}
