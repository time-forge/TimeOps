using FluentResults;
using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Pipelines;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Application.Services;
using TimeOps.Contracts.Pipelines;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Pipelines;

public sealed class PipelineService(
    IPipelineRepository pipelines,
    IPipelineRunRepository runs,
    IWorkspaceRepository workspaces,
    IDockerHostRepository hosts,
    ISourceRepositoryRepository repositories,
    IAuditService audit,
    IValidator<CreatePipelineRequest> createValidator,
    IValidator<UpdatePipelineRequest> updateValidator,
    TimeProvider time) : IPipelineService
{
    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<IReadOnlyList<PipelineResponse>>> ListAsync(Guid workspaceId, CancellationToken ct)
    {
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var last = (await runs.ListLastAsync(workspaceId, ct)).ToDictionary(r => r.PipelineId);
        return Result.Ok<IReadOnlyList<PipelineResponse>>((await pipelines.ListAsync(workspaceId, ct))
            .Select(p => p.ToResponse(last.GetValueOrDefault(p.Id))).ToList());
    }

    public async Task<Result<PipelineDetailResponse>> GetAsync(Guid workspaceId, Guid pipelineId, CancellationToken ct)
    {
        if (await pipelines.FindAsync(workspaceId, pipelineId, ct) is not { } pipeline) return PipelineErrors.NotFound(pipelineId);
        return await DetailAsync(pipeline, ct);
    }

    public async Task<Result<PipelineDetailResponse>> CreateAsync(Guid workspaceId, CreatePipelineRequest request, string createdBy, CancellationToken ct)
    {
        var validation = await createValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);

        var read = await PipelineTargets.ReadAsync(request.Yaml, workspaceId, hosts, repositories, ct);
        if (read.IsFailed) return read.ToResult();
        var name = read.Value.Definition.Name;
        if (await pipelines.NameExistsAsync(workspaceId, name, null, ct)) return PipelineErrors.NameTaken(name);

        var pipeline = new Pipeline(workspaceId, name, request.Yaml, createdBy, Now);
        await pipelines.AddAsync(pipeline, ct);
        if (!await pipelines.TrySaveChangesAsync(ct)) return PipelineErrors.NameTaken(name);
        await audit.RecordAsync(PipelineAudit.Created(pipeline), ct);
        return await DetailAsync(pipeline, ct);
    }

    public async Task<Result<PipelineDetailResponse>> UpdateAsync(Guid workspaceId, Guid pipelineId, UpdatePipelineRequest request, string updatedBy,
        CancellationToken ct)
    {
        var validation = await updateValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        if (await pipelines.FindAsync(workspaceId, pipelineId, ct) is not { } pipeline) return PipelineErrors.NotFound(pipelineId);

        var read = await PipelineTargets.ReadAsync(request.Yaml, workspaceId, hosts, repositories, ct);
        if (read.IsFailed) return read.ToResult();
        var name = read.Value.Definition.Name;
        if (await pipelines.NameExistsAsync(workspaceId, name, pipelineId, ct)) return PipelineErrors.NameTaken(name);

        pipeline.Update(name, request.Yaml, updatedBy, Now);
        if (!await pipelines.TrySaveChangesAsync(ct)) return PipelineErrors.NameTaken(name);
        await audit.RecordAsync(PipelineAudit.Updated(pipeline), ct);
        return await DetailAsync(pipeline, ct);
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid pipelineId, CancellationToken ct)
    {
        if (await pipelines.FindAsync(workspaceId, pipelineId, ct) is not { } pipeline) return PipelineErrors.NotFound(pipelineId);
        if (!await pipelines.TryDeleteAsync(workspaceId, pipelineId, ct)) return PipelineErrors.RunActive(pipeline.Name);
        await audit.RecordAsync(PipelineAudit.Deleted(pipeline), ct);
        return Result.Ok();
    }

    public async Task<Result<PipelineValidationResponse>> ValidateAsync(Guid workspaceId, ValidatePipelineRequest request, CancellationToken ct)
    {
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var read = await PipelineTargets.ReadAsync(request.Yaml ?? string.Empty, workspaceId, hosts, repositories, ct);
        if (read.IsSuccess) return new PipelineValidationResponse(true, null, null, read.Value.Definition.Name);
        var line = read.Errors[0].Reasons.OfType<ExceptionalError>().Select(e => e.Exception).OfType<PipelineFormatException>().FirstOrDefault()?.Line;
        return new PipelineValidationResponse(false, read.Errors[0].Message, line, null);
    }

    private async Task<PipelineDetailResponse> DetailAsync(Pipeline pipeline, CancellationToken ct)
    {
        var (last, _) = await runs.ListAsync(pipeline.WorkspaceId, pipeline.Id, 0, 1, ct);
        return new PipelineDetailResponse(pipeline.ToResponse(last.Count > 0 ? last[0] : null), pipeline.Yaml);
    }
}
