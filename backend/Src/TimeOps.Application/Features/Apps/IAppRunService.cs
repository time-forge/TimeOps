using FluentResults;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;

namespace TimeOps.Application.Features.Apps;

public interface IAppRunService
{
    /// <summary>
    /// Queues a plan / apply / uninstall with a snapshot of the application's source (or of <see cref="StartAppRunRequest.FromRunId"/>).
    /// One active run per cluster; refused while a provisioning run is active on one of the cluster's servers.
    /// </summary>
    Task<Result<AppRunResponse>> StartAsync(Guid workspaceId, Guid appId, StartAppRunRequest request, string triggeredBy, CancellationToken ct);

    Task<Result<PagedResponse<AppRunResponse>>> ListAsync(Guid workspaceId, AppRunListRequest request, CancellationToken ct);

    Task<Result<AppRunDetailResponse>> GetAsync(Guid workspaceId, Guid runId, CancellationToken ct);

    /// <summary>Stored lines after <paramref name="afterSeq"/>.</summary>
    Task<Result<IReadOnlyList<RunLogLine>>> GetLogsAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct);

    Task<Result<AppRunResponse>> CancelAsync(Guid workspaceId, Guid runId, CancellationToken ct);

    /// <summary>Buffered (not yet stored) lines, for a viewer subscribing mid-run. Validates the run's workspace.</summary>
    Task<Result<IReadOnlyList<RunLogLine>>> GetLiveLinesAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct);
}

/// <summary>Executes one claimed application run (worker). Never throws for run failures; records them on the run.</summary>
public interface IAppRunExecutionService
{
    Task ExecuteAsync(Guid runId, CancellationToken ct);
}
