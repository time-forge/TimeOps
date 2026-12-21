using FluentResults;
using FluentValidation;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Pipelines;
using TimeOps.Application.Features.Runs;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Pipelines;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Pipelines;

public sealed class PipelineRunService(
    IPipelineRepository pipelines,
    IPipelineRunRepository runs,
    PipelineFileReader files,
    IEnvironmentRepository environments,
    IWorkspaceAccessService access,
    IPipelineRunQueue queue,
    IRunCancellation cancellation,
    IPipelineEvents events,
    IValidator<StartPipelineRunRequest> startValidator,
    IValidator<DeployPipelineRunRequest> deployValidator,
    IValidator<PipelineRunListRequest> listValidator,
    TimeProvider time) : IPipelineRunService
{
    /// <summary>A start that lost the number to a run which has already ended tries again with the next one.</summary>
    private const int MaxAttempts = 3;

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<PipelineRunResponse>> StartAsync(Guid workspaceId, Guid pipelineId, StartPipelineRunRequest request, string triggeredBy,
        CancellationToken ct)
    {
        var validation = await startValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        var name = string.Empty;
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            if (await pipelines.FindAsync(workspaceId, pipelineId, ct) is not { } pipeline) return PipelineErrors.NotFound(pipelineId);
            name = pipeline.Name;
            if (await runs.FindActiveAsync(workspaceId, pipelineId, ct) is not null) return PipelineErrors.RunActive(name);
            var read = await files.ReadAsync(pipeline.Yaml, workspaceId, deployOnly: false, ct);
            if (read.IsFailed) return read.ToResult();
            var (definition, targets) = read.Value;
            if (request.Commits?.Keys.FirstOrDefault(key => definition.Sources.All(s => s.Name != key)) is { } unknown)
                return PipelineErrors.SourceUnknown(unknown);
            var approved = await ApproveDeployAsync(workspaceId, definition, targets, request.ConfirmEnvironments, ct);
            if (approved.IsFailed) return approved.ToResult();

            var number = pipeline.TakeRunNumber();
            var sources = definition.Sources.Select(s => new PipelineRunSourceResponse(s.Name, targets.Repositories[s.Name].Id, s.Repository, s.Branch,
                request.Commits?.GetValueOrDefault(s.Name))).ToList();
            var run = new PipelineRun(pipeline, definition.TagFor(number), targets.Host.Id, targets.Host.Name, PipelineRunRecords.Write(sources),
                triggeredBy, Now, approved.Value);
            if (await TryQueueAsync(run, definition.Steps, ct)) return run.ToResponse();
        }
        return PipelineErrors.RunActive(name);
    }

    public async Task<Result<PipelineRunResponse>> DeployAsync(Guid workspaceId, Guid runId, DeployPipelineRunRequest request, string triggeredBy,
        CancellationToken ct)
    {
        var validation = await deployValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);

        var name = string.Empty;
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            if (await runs.FindAsync(workspaceId, runId, ct) is not { } version) return PipelineErrors.RunNotFound(runId);
            if (await pipelines.FindAsync(workspaceId, version.PipelineId, ct) is not { } pipeline) return PipelineErrors.NotFound(version.PipelineId);
            name = pipeline.Name;
            var read = await files.ReadAsync(version.Yaml, workspaceId, deployOnly: true, ct);
            if (read.IsFailed) return read.ToResult();
            var (definition, targets) = read.Value;
            if (version.Status != RunStatus.Succeeded || !definition.Steps.OfType<PipelineDeployStep>().Any())
                return PipelineErrors.RunNotDeployable(version.Number);
            // The images are on the host that built them: another host that took its name since does not have them.
            if (targets.Host.Id != version.DockerHostId) return PipelineErrors.HostMissing(version.DockerHostName);
            if (await runs.FindActiveAsync(workspaceId, pipeline.Id, ct) is not null) return PipelineErrors.RunActive(name);
            var approved = await ApproveDeployAsync(workspaceId, definition, targets, request.ConfirmEnvironments, ct);
            if (approved.IsFailed) return approved.ToResult();

            pipeline.TakeRunNumber();
            var run = new PipelineRun(pipeline, version.Tag, version.DockerHostId, version.DockerHostName, version.CommitsJson, triggeredBy, Now,
                approved.Value, version);
            if (await TryQueueAsync(run, definition.Steps.OfType<PipelineDeployStep>(), ct)) return run.ToResponse();
        }
        return PipelineErrors.RunActive(name);
    }

    private async Task<bool> TryQueueAsync(PipelineRun run, IEnumerable<PipelineStep> definition, CancellationToken ct)
    {
        var steps = definition.Select((s, i) => new PipelineRunStep(run, i + 1, s.Name, s.Type)).ToList();
        if (!await runs.TryAddAsync(run, steps, ct)) return false;
        queue.Enqueue(run.Id);
        return true;
    }

    /// <summary>
    /// What the current user needs for the deploy steps, as if they set the variable and applied every application by hand.
    /// Returns the protected environments they confirmed (empty without one).
    /// </summary>
    private async Task<Result<IReadOnlyList<Guid>>> ApproveDeployAsync(Guid workspaceId, PipelineDefinition definition, PipelineTargets targets,
        IReadOnlyList<string>? confirmed, CancellationToken ct)
    {
        var deploys = definition.Steps.OfType<PipelineDeployStep>().ToList();
        if (deploys.Count == 0) return Result.Ok<IReadOnlyList<Guid>>([]);
        if (await access.RequireAsync(workspaceId, Permissions.Apps.Deploy, ct) is { IsFailed: true } noDeploy) return noDeploy;
        if (deploys.Any(d => d.Variable is not null)
            && await access.RequireAsync(workspaceId, Permissions.Variables.Edit, ct) is { IsFailed: true } noVariables) return noVariables;

        var reached = targets.Apps.Select(a => a.EnvironmentId).ToHashSet();
        var protectedOnes = (await environments.ListAsync(workspaceId, ct)).Where(e => e.Protected && reached.Contains(e.Id)).ToList();
        if (protectedOnes.Count == 0) return Result.Ok<IReadOnlyList<Guid>>([]);
        if (await access.RequireAsync(workspaceId, Permissions.Apps.DeployProtected, ct) is { IsFailed: true } noProtected) return noProtected;
        var missing = protectedOnes.Where(e => confirmed?.Any(e.NameMatches) != true).Select(e => e.Name).ToList();
        if (missing.Count > 0) return PipelineErrors.ConfirmationRequired(missing);
        return Result.Ok<IReadOnlyList<Guid>>(protectedOnes.Select(e => e.Id).ToList());
    }

    /// <summary>Stopping a deploy half-way needs what starting it needed.</summary>
    private async Task<Result> CheckCancelAsync(PipelineRun run, CancellationToken ct)
    {
        if ((await runs.ListStepsAsync(run.WorkspaceId, run.Id, ct)).All(s => s.Type != PipelineStepTypes.Deploy)) return Result.Ok();
        return await access.RequireAsync(run.WorkspaceId,
            run.ApprovedEnvironments().Count > 0 ? Permissions.Apps.DeployProtected : Permissions.Apps.Deploy, ct);
    }

    public async Task<Result<PagedResponse<PipelineRunResponse>>> ListAsync(Guid workspaceId, Guid pipelineId, PipelineRunListRequest request,
        CancellationToken ct)
    {
        var validation = await listValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await pipelines.FindAsync(workspaceId, pipelineId, ct) is null) return PipelineErrors.NotFound(pipelineId);
        var page = request.Page ?? 1;
        var pageSize = request.PageSize ?? Paging.DefaultPageSize;
        var (items, total) = await runs.ListAsync(workspaceId, pipelineId, (page - 1) * pageSize, pageSize, ct);
        return new PagedResponse<PipelineRunResponse>(items.Select(r => r.ToResponse()).ToList(), total, page, pageSize);
    }

    public async Task<Result<PipelineRunDetailResponse>> GetAsync(Guid workspaceId, Guid runId, CancellationToken ct)
    {
        if (await runs.FindAsync(workspaceId, runId, ct) is not { } run) return PipelineErrors.RunNotFound(runId);
        var steps = await runs.ListStepsAsync(workspaceId, runId, ct);
        return new PipelineRunDetailResponse(run.ToResponse(), steps.Select(s => s.ToResponse(run.Status)).ToList(), run.Yaml);
    }

    public async Task<Result<PipelineRunResponse>> CancelAsync(Guid workspaceId, Guid runId, CancellationToken ct)
    {
        if (await runs.FindAsync(workspaceId, runId, ct) is { } target && await CheckCancelAsync(target, ct) is { IsFailed: true } denied) return denied;
        if (await runs.TryCancelQueuedAsync(workspaceId, runId, Now, ct))
        {
            var cancelled = (await runs.FindAsync(workspaceId, runId, ct))!.ToResponse();
            await events.StatusAsync(runId, cancelled);
            return cancelled;
        }

        if (await runs.FindAsync(workspaceId, runId, ct) is not { } run) return PipelineErrors.RunNotFound(runId);
        // Running here: the worker cancels what it waits for and records "cancelled".
        if (run.Status == RunStatus.Running && cancellation.Cancel(runId)) return run.ToResponse();
        return PipelineErrors.RunNotCancellable(run.Status.ToContract().ToString().ToLowerInvariant());
    }
}
