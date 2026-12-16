using System.Collections.Concurrent;
using FluentResults;
using TimeOps.Application.Features.Apps;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;
using TimeOps.Infra.Services.Apps;

namespace TimeOps.IntegrationTests.Infrastructure.Fakes;

/// <summary>The real <see cref="AppRunService"/>, except that starting a run of an application in <see cref="ThrowOnStart"/> throws.</summary>
public sealed class FaultyAppRunService(AppRunService inner, ConcurrentDictionary<Guid, bool> throwOnStart) : IAppRunService
{
    public const string FaultMessage = "start failed on purpose";

    public Task<Result<AppRunResponse>> StartAsync(Guid workspaceId, Guid appId, StartAppRunRequest request, string triggeredBy, CancellationToken ct) =>
        throwOnStart.ContainsKey(appId) ? throw new InvalidOperationException(FaultMessage) : inner.StartAsync(workspaceId, appId, request, triggeredBy, ct);

    public Task<Result<AppRunResponse>> StartApprovedAsync(Guid workspaceId, Guid appId, StartAppRunRequest request, string triggeredBy,
        CancellationToken ct) =>
        throwOnStart.ContainsKey(appId) ? throw new InvalidOperationException(FaultMessage) : inner.StartApprovedAsync(workspaceId, appId, request, triggeredBy, ct);

    public Task<Result<PagedResponse<AppRunResponse>>> ListAsync(Guid workspaceId, AppRunListRequest request, CancellationToken ct) =>
        inner.ListAsync(workspaceId, request, ct);

    public Task<Result<AppRunDetailResponse>> GetAsync(Guid workspaceId, Guid runId, CancellationToken ct) => inner.GetAsync(workspaceId, runId, ct);

    public Task<Result<IReadOnlyList<RunLogLine>>> GetLogsAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct) =>
        inner.GetLogsAsync(workspaceId, runId, afterSeq, ct);

    public Task<Result<AppRunResponse>> CancelAsync(Guid workspaceId, Guid runId, CancellationToken ct) => inner.CancelAsync(workspaceId, runId, ct);

    public Task<Result<IReadOnlyList<RunLogLine>>> GetLiveLinesAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct) =>
        inner.GetLiveLinesAsync(workspaceId, runId, afterSeq, ct);
}
