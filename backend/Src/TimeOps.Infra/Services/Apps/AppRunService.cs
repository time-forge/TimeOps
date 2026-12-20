using FluentResults;
using FluentValidation;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.Clusters;
using TimeOps.Application.Features.Environments;
using TimeOps.Application.Features.Runs;
using TimeOps.Application.Features.Secrets;
using TimeOps.Application.Features.Variables;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using AppRunMode = TimeOps.Domains.Entities.AppRunMode;
using DomainStatus = TimeOps.Domains.Entities.RunStatus;

namespace TimeOps.Infra.Services.Apps;

public sealed class AppRunService(
    IAppRepository apps,
    IClusterRepository clusters,
    IRunRepository provisioningRuns,
    IWorkspaceRepository workspaces,
    IVariableGroupRepository variableGroups,
    IEnvironmentRepository environments,
    IAppRunQueue queue,
    IRunCancellation cancellation,
    IRunLogBuffer buffer,
    IRunEvents events,
    ISecretProtector secrets,
    IValidator<StartAppRunRequest> startValidator,
    IValidator<AppRunListRequest> listValidator,
    IWorkspaceAccessService access,
    TimeProvider time) : IAppRunService
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public Task<Result<AppRunResponse>> StartAsync(Guid workspaceId, Guid appId, StartAppRunRequest request, string triggeredBy,
        CancellationToken ct) => StartAsync(workspaceId, appId, request, triggeredBy, approved: false, ct);

    public Task<Result<AppRunResponse>> StartApprovedAsync(Guid workspaceId, Guid appId, StartAppRunRequest request, string triggeredBy,
        CancellationToken ct) => StartAsync(workspaceId, appId, request, triggeredBy, approved: true, ct);

    private async Task<Result<AppRunResponse>> StartAsync(Guid workspaceId, Guid appId, StartAppRunRequest request, string triggeredBy,
        bool approved, CancellationToken ct)
    {
        var validation = await startValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return AppErrors.NotFound(appId);
        var cluster = await clusters.FindAsync(workspaceId, app.ClusterId, ct);
        if (cluster is null) return ClusterErrors.NotFound(app.ClusterId);
        var mode = request.Mode.ToDomain();
        if (!approved && await CheckAccessAsync(workspaceId, app.EnvironmentId, mode, ct) is { IsFailed: true } denied) return denied;
        if (mode == AppRunMode.Uninstall && app.InventoryCount == 0) return AppErrors.NothingToUninstall(app.Name);
        // A protected environment: apply and uninstall change the cluster, so the user types the environment's name.
        if (mode is AppRunMode.Apply or AppRunMode.Uninstall && app.EnvironmentId is { } environmentId
            && await environments.FindAsync(workspaceId, environmentId, ct) is { Protected: true } environment
            && !environment.NameMatches(request.ConfirmEnvironment))
            return EnvironmentErrors.ConfirmationRequired(environment.Name);

        var snapshot = app.Snapshot();
        AppRun? from = null;
        if (request.FromRunId is { } fromRunId)
        {
            from = await apps.FindRunAsync(workspaceId, fromRunId, ct);
            if (from is null) return AppRunErrors.NotFound(fromRunId);
            if (from.AppId != app.Id) return AppRunErrors.OtherApplication(fromRunId);
            snapshot = from.Snapshot();
        }

        if (await apps.FindActiveRunOnClusterAsync(workspaceId, cluster.Id, ct) is { } active)
            return AppErrors.ClusterBusy(active.AppName, active.Mode.ToContract().ToString().ToLowerInvariant());
        var nodes = cluster.Nodes.Select(n => n.ServerId).ToList();
        if (await provisioningRuns.HasActiveRunOnServersAsync(workspaceId, nodes, ct)) return AppErrors.ServerBusy;

        var fromIsCurrentApply = from is not null
                                 && (await apps.FindLastSuccessfulApplyAsync(workspaceId, app.Id, ct))?.Id == from.Id;
        var run = new AppRun(app, mode, snapshot, triggeredBy, Now, AppRun.ConfiguredRevisionFor(app, from, fromIsCurrentApply));
        if (!await apps.TryAddRunAsync(run, ct))
        {
            var winner = await apps.FindActiveRunOnClusterAsync(workspaceId, cluster.Id, ct);
            return AppErrors.ClusterBusy(winner?.AppName ?? app.Name, (winner?.Mode ?? mode).ToContract().ToString().ToLowerInvariant());
        }
        // TryAddRunAsync cleared the tracker only on failure: the application is still tracked here.
        app.StartedRun(run.Id);
        await apps.SaveChangesAsync(ct);
        queue.Enqueue(run.Id);
        return run.ToResponse();
    }

    /// <summary>A plan changes nothing; an uninstall removes what only an editor may remove.</summary>
    private async Task<Result> CheckAccessAsync(Guid workspaceId, Guid? environmentId, AppRunMode mode, CancellationToken ct)
    {
        if (mode == AppRunMode.Plan) return Result.Ok();
        if (mode == AppRunMode.Uninstall && await access.RequireAsync(workspaceId, Permissions.Apps.Edit, ct) is { IsFailed: true } denied) return denied;
        return await access.RequireEnvironmentAsync(workspaceId, environmentId, ct);
    }

    public async Task<Result<PagedResponse<AppRunResponse>>> ListAsync(Guid workspaceId, AppRunListRequest request, CancellationToken ct)
    {
        var validation = await listValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);

        var page = request.Page ?? 1;
        var pageSize = request.PageSize ?? Paging.DefaultPageSize;
        var search = string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim().ToLowerInvariant();
        var sortBy = string.IsNullOrWhiteSpace(request.SortBy) ? null : request.SortBy;
        var filter = new AppRunFilter(request.AppId, request.ParsedStatus?.ToDomain(), request.ParsedMode?.ToDomain(), search, sortBy,
            request.SortDesc ?? sortBy is null);
        var (items, total) = await apps.ListRunsAsync(workspaceId, filter, (page - 1) * pageSize, pageSize, ct);
        return new PagedResponse<AppRunResponse>(items.Select(r => r.ToResponse()).ToList(), total, page, pageSize);
    }

    public async Task<Result<AppRunDetailResponse>> GetAsync(Guid workspaceId, Guid runId, CancellationToken ct)
    {
        var run = await apps.FindRunAsync(workspaceId, runId, ct);
        if (run is null) return AppRunErrors.NotFound(runId);
        var source = secrets.Reveal(run.WorkspaceId, run.YamlCiphertext, run.ValuesCiphertext);
        var (objects, truncated) = AppRunRecords.ReadObjects(run.ObjectsJson);
        var applied = SecretVersions.Read(run.SecretVersionsJson, run.WorkspaceId);
        var variables = VariableValues.Read(run.VariableValuesJson);
        var groupNames = (await variableGroups.ListByIdsAsync(workspaceId,
                [.. applied.Values.Select(a => a.GroupId).Concat(variables.Values.Select(v => v.GroupId)).Distinct()], ct))
            .ToDictionary(g => g.Id, g => g.Name);
        return new AppRunDetailResponse(run.ToResponse(), AppRunRecords.ReadSteps(run.StepsJson), objects, truncated,
            run.ToSnapshotResponse(source), AppRunRecords.ReadWarnings(run.WarningsJson),
            applied.ToDictionary(p => p.Key, p => p.Value.Version, StringComparer.Ordinal),
            applied.ToDictionary(p => p.Key, p => groupNames.GetValueOrDefault(p.Value.GroupId, string.Empty), StringComparer.Ordinal),
            variables.ToResponses(groupNames));
    }

    public async Task<Result<IReadOnlyList<RunLogLine>>> GetLogsAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct)
    {
        if (await apps.FindRunAsync(workspaceId, runId, ct) is null) return AppRunErrors.NotFound(runId);
        var chunks = await apps.ListRunLogsAsync(workspaceId, runId, afterSeq, ct);
        var lines = new List<RunLogLine>();
        foreach (var chunk in chunks)
        {
            var seq = chunk.SeqFrom;
            foreach (var text in chunk.Content.Split('\n'))
            {
                if (seq > afterSeq) lines.Add(new RunLogLine(seq, chunk.StepId, text));
                seq++;
            }
        }
        return lines;
    }

    public async Task<Result<AppRunResponse>> CancelAsync(Guid workspaceId, Guid runId, CancellationToken ct)
    {
        if (await apps.FindRunTargetAsync(workspaceId, runId, ct) is { } target
            && await CheckAccessAsync(workspaceId, target.EnvironmentId, target.Mode, ct) is { IsFailed: true } denied) return denied;
        if (await apps.TryCancelQueuedRunAsync(workspaceId, runId, Now, ct))
        {
            var cancelled = (await apps.FindRunAsync(workspaceId, runId, ct))!.ToResponse();
            await events.AppStatusAsync(runId, cancelled);
            return cancelled;
        }

        var run = await apps.FindRunAsync(workspaceId, runId, ct);
        if (run is null) return AppRunErrors.NotFound(runId);
        // Running here: the worker stops the current request and records "cancelled".
        if (run.Status == DomainStatus.Running && cancellation.Cancel(runId)) return run.ToResponse();
        return AppRunErrors.NotCancellable(run.Status.ToContract().ToString().ToLowerInvariant());
    }

    public async Task<Result<IReadOnlyList<RunLogLine>>> GetLiveLinesAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct)
    {
        if (await apps.FindRunAsync(workspaceId, runId, ct) is null) return AppRunErrors.NotFound(runId);
        return Result.Ok(buffer.After(runId, afterSeq));
    }
}
