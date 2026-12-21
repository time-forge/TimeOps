using FluentResults;
using FluentValidation;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Environments;
using TimeOps.Application.Features.Runs;
using TimeOps.Application.Features.Secrets;
using TimeOps.Application.Features.Variables;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Services.Apps;
using DomainMode = TimeOps.Domains.Entities.DockerAppRunMode;
using DomainStatus = TimeOps.Domains.Entities.RunStatus;

namespace TimeOps.Infra.Services.Docker;

public sealed class DockerAppRunService(
    IDockerAppRepository apps,
    IDockerHostRepository hosts,
    IWorkspaceRepository workspaces,
    IDockerAppRunQueue queue,
    IRunCancellation cancellation,
    IRunLogBuffer buffer,
    IRunEvents events,
    ISecretProtector secrets,
    IVariableGroupRepository variableGroups,
    IEnvironmentRepository environments,
    IValidator<StartDockerAppRunRequest> startValidator,
    IValidator<DockerAppRunListRequest> listValidator,
    IWorkspaceAccessService access,
    TimeProvider time) : IDockerAppRunService
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public Task<Result<DockerAppRunResponse>> StartAsync(Guid workspaceId, Guid appId, StartDockerAppRunRequest request, string triggeredBy,
        CancellationToken ct) => StartAsync(workspaceId, appId, request, triggeredBy, approved: false, ct);

    public Task<Result<DockerAppRunResponse>> StartApprovedAsync(Guid workspaceId, Guid appId, StartDockerAppRunRequest request, string triggeredBy,
        CancellationToken ct) => StartAsync(workspaceId, appId, request, triggeredBy, approved: true, ct);

    private async Task<Result<DockerAppRunResponse>> StartAsync(Guid workspaceId, Guid appId, StartDockerAppRunRequest request, string triggeredBy,
        bool approved, CancellationToken ct)
    {
        var validation = await startValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var app = await apps.FindAsync(workspaceId, appId, ct);
        if (app is null) return DockerAppErrors.NotFound(appId);
        // install.sh owns TimeOps' own container: a run would replace it with the stored stub.
        if (app.Role == DockerAppRole.Instance) return DockerAppErrors.System(app.Name);
        var host = await hosts.FindAsync(workspaceId, app.DockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(app.DockerHostId);
        var mode = request.Mode.ToDomain();
        if (!approved && await CheckAccessAsync(workspaceId, app.EnvironmentId, mode, ct) is { IsFailed: true } denied) return denied;
        // A failed first apply leaves its containers without marking the application deployed: they can be uninstalled too.
        if (mode == DomainMode.Uninstall && !app.OnHost) return DockerAppErrors.NothingToUninstall(app.Name);
        // A protected environment: apply and uninstall change the host, so the user types the environment's name.
        if (mode is DomainMode.Apply or DomainMode.Uninstall && app.EnvironmentId is { } environmentId
            && await environments.FindAsync(workspaceId, environmentId, ct) is { Protected: true } environment
            && !environment.NameMatches(request.ConfirmEnvironment))
            return EnvironmentErrors.ConfirmationRequired(environment.Name);

        var compose = app.ComposeCiphertext;
        var groupIds = app.VariableGroupIdsJson();
        var templateValues = app.TemplateValuesCiphertext;
        var configVersion = app.ConfigVersion;
        if (request.FromRunId is { } fromRunId)
        {
            var from = await apps.FindRunAsync(workspaceId, fromRunId, ct);
            if (from is null) return DockerAppRunErrors.NotFound(fromRunId);
            if (from.AppId != app.Id) return DockerAppRunErrors.OtherApplication(fromRunId);
            compose = from.ComposeCiphertext;
            groupIds = from.VariableGroupIdsJson;
            templateValues = from.TemplateValuesCiphertext;
            configVersion = from.ConfigVersion;
        }

        // Always queued (spec 2026-12-14-docker-run-queue-design): a busy host only makes it wait. The worker's claim takes it
        // once the host has no running run and its server no provisioning run.
        var run = new DockerAppRun(app, mode, compose, groupIds, templateValues, configVersion, triggeredBy, Now);
        if (!await apps.TryAddRunAsync(run, ct))
        {
            var winner = await apps.FindActiveRunOnHostAsync(workspaceId, host.Id, ct);
            return DockerAppErrors.HostBusy(winner?.AppName ?? app.Name, ModeName(winner?.Mode ?? mode)); // not expected: no index holds queued runs
        }
        // TryAddRunAsync cleared the tracker only on failure: the application is still tracked here.
        app.StartedRun(run.Id);
        await apps.SaveChangesAsync(ct);
        queue.Enqueue(run.Id);
        return run.ToResponse();
    }

    /// <summary>A plan changes nothing; an uninstall removes what only an editor may remove.</summary>
    private async Task<Result> CheckAccessAsync(Guid workspaceId, Guid? environmentId, DomainMode mode, CancellationToken ct)
    {
        if (mode == DomainMode.Plan) return Result.Ok();
        if (mode == DomainMode.Uninstall && await access.RequireAsync(workspaceId, Permissions.Apps.Edit, ct) is { IsFailed: true } denied) return denied;
        return await access.RequireEnvironmentAsync(workspaceId, environmentId, ct);
    }

    public async Task<Result<PagedResponse<DockerAppRunResponse>>> ListAsync(Guid workspaceId, DockerAppRunListRequest request, CancellationToken ct)
    {
        var validation = await listValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);

        var page = request.Page ?? 1;
        var pageSize = request.PageSize ?? Paging.DefaultPageSize;
        var sortBy = string.IsNullOrWhiteSpace(request.SortBy) ? null : request.SortBy;
        var filter = new DockerAppRunFilter(request.AppId, request.ParsedStatus?.ToDomain(), request.ParsedMode?.ToDomain(), sortBy,
            request.SortDesc ?? sortBy is null, request.DockerHostId);
        var (items, total) = await apps.ListRunsAsync(workspaceId, filter, (page - 1) * pageSize, pageSize, ct);
        return new PagedResponse<DockerAppRunResponse>(items.Select(r => r.ToResponse()).ToList(), total, page, pageSize);
    }

    public async Task<Result<DockerAppRunDetailResponse>> GetAsync(Guid workspaceId, Guid runId, CancellationToken ct)
    {
        var run = await apps.FindRunAsync(workspaceId, runId, ct);
        if (run is null) return DockerAppRunErrors.NotFound(runId);
        var applied = SecretVersions.Read(run.SecretVersionsJson, run.WorkspaceId);
        var variables = VariableValues.Read(run.VariableValuesJson);
        var groupNames = (await variableGroups.ListByIdsAsync(workspaceId,
                [.. applied.Values.Select(a => a.GroupId).Concat(variables.Values.Select(v => v.GroupId)).Distinct()], ct))
            .ToDictionary(g => g.Id, g => g.Name);
        return new DockerAppRunDetailResponse(run.ToResponse(), AppRunRecords.ReadSteps(run.StepsJson), DockerMappings.ReadChanges(run.ChangesJson),
            DockerMappings.ReadContainers(run.ContainersJson),
            secrets.RevealCompose(run.WorkspaceId, run.ComposeCiphertext),
            applied.ToDictionary(p => p.Key, p => p.Value.Version, StringComparer.Ordinal),
            applied.ToDictionary(p => p.Key, p => groupNames.GetValueOrDefault(p.Value.GroupId, string.Empty), StringComparer.Ordinal),
            variables.ToResponses(groupNames));
    }

    public async Task<Result<IReadOnlyList<RunLogLine>>> GetLogsAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct)
    {
        if (await apps.FindRunAsync(workspaceId, runId, ct) is null) return DockerAppRunErrors.NotFound(runId);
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

    public async Task<Result<IReadOnlyList<RunLogLine>>> GetLiveLinesAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct)
    {
        if (await apps.FindRunAsync(workspaceId, runId, ct) is null) return DockerAppRunErrors.NotFound(runId);
        return Result.Ok(buffer.After(runId, afterSeq));
    }

    public async Task<Result<DockerAppRunResponse>> CancelAsync(Guid workspaceId, Guid runId, CancellationToken ct)
    {
        if (await apps.FindRunTargetAsync(workspaceId, runId, ct) is { } target
            && await CheckAccessAsync(workspaceId, target.EnvironmentId, target.Mode, ct) is { IsFailed: true } denied) return denied;
        if (await apps.TryCancelQueuedRunAsync(workspaceId, runId, Now, ct))
        {
            var cancelled = (await apps.FindRunAsync(workspaceId, runId, ct))!.ToResponse();
            await events.DockerAppStatusAsync(runId, cancelled);
            return cancelled;
        }

        var run = await apps.FindRunAsync(workspaceId, runId, ct);
        if (run is null) return DockerAppRunErrors.NotFound(runId);
        // Running here: the worker stops the current command and records "cancelled".
        if (run.Status == DomainStatus.Running && cancellation.Cancel(runId)) return run.ToResponse();
        return DockerAppRunErrors.NotCancellable(run.Status.ToContract().ToString().ToLowerInvariant());
    }

    private static string ModeName(DomainMode mode) => mode.ToContract().ToString().ToLowerInvariant();
}
