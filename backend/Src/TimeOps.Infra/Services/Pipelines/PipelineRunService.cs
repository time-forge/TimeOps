using FluentResults;
using FluentValidation;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Pipelines;
using TimeOps.Application.Features.Runs;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Pipelines;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Pipelines;

public sealed class PipelineRunService(
    IPipelineRepository pipelines,
    IPipelineRunRepository runs,
    IDockerHostRepository hosts,
    ISourceRepositoryRepository repositories,
    IPipelineRunQueue queue,
    IRunCancellation cancellation,
    IPipelineEvents events,
    IValidator<StartPipelineRunRequest> startValidator,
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
            var read = await PipelineTargets.ReadAsync(pipeline.Yaml, workspaceId, hosts, repositories, ct);
            if (read.IsFailed) return read.ToResult();
            var (definition, targets) = read.Value;
            if (request.Commits?.Keys.FirstOrDefault(key => definition.Sources.All(s => s.Name != key)) is { } unknown)
                return PipelineErrors.SourceUnknown(unknown);

            var number = pipeline.TakeRunNumber();
            var sources = definition.Sources.Select(s => new PipelineRunSourceResponse(s.Name, targets.Repositories[s.Name].Id, s.Repository, s.Branch,
                request.Commits?.GetValueOrDefault(s.Name))).ToList();
            var run = new PipelineRun(pipeline, definition.TagFor(number), targets.Host.Id, targets.Host.Name, PipelineRunRecords.Write(sources),
                triggeredBy, Now);
            var steps = definition.Steps.Select((s, i) => new PipelineRunStep(run, i + 1, s.Name, PipelineStepTypes.Build)).ToList();
            if (!await runs.TryAddAsync(run, steps, ct)) continue;

            queue.Enqueue(run.Id);
            return run.ToResponse();
        }
        return PipelineErrors.RunActive(name);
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
        if (await runs.TryCancelQueuedAsync(workspaceId, runId, Now, ct))
        {
            var cancelled = (await runs.FindAsync(workspaceId, runId, ct))!.ToResponse();
            await events.StatusAsync(runId, cancelled);
            return cancelled;
        }

        if (await runs.FindAsync(workspaceId, runId, ct) is not { } run) return PipelineErrors.RunNotFound(runId);
        // Running here: the worker cancels the build it waits for and records "cancelled".
        if (run.Status == RunStatus.Running && cancellation.Cancel(runId)) return run.ToResponse();
        return PipelineErrors.RunNotCancellable(run.Status.ToContract().ToString().ToLowerInvariant());
    }
}
