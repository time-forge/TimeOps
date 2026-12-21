using System.Security.Claims;
using TimeOps.Api.Configs;
using TimeOps.Application.Features.Pipelines;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Pipelines;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>Pipelines (YAML files that build images and deploy them) and their runs.</summary>
public sealed class PipelineEndpoints : IEndpoint
{
    public const string Group = "/pipelines";
    public const string RunGroup = "/pipeline-runs";
    public const string Tag = "Pipelines";
    public const string Root = "/";
    public const string Validate = "/validate";
    public const string ById = "/{pipelineId:guid}";
    public const string Runs = ById + "/runs";
    public const string RunById = "/{runId:guid}";
    public const string CancelRun = RunById + "/cancel";
    public const string DeployRun = RunById + "/deploy";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;
    private const string UnknownUser = "unknown";

    public static class Operations
    {
        public const string List = "GetPipelines";
        public const string Get = "GetPipelineById";
        public const string Create = "CreatePipeline";
        public const string Update = "UpdatePipeline";
        public const string Delete = "DeletePipeline";
        public const string ValidateYaml = "ValidatePipeline";
        public const string Start = "StartPipelineRun";
        public const string ListRuns = "GetPipelineRuns";
        public const string GetRun = "GetPipelineRunById";
        public const string CancelRun = "CancelPipelineRun";
        public const string DeployRun = "DeployPipelineRun";
    }

    public void Map(RouteGroupBuilder group)
    {
        var pipelines = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        pipelines.MapGet(Root, async (Guid workspaceId, HttpContext http, IPipelineService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId, ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<IReadOnlyList<PipelineResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        pipelines.MapPost(Root, async (Guid workspaceId, CreatePipelineRequest request, ClaimsPrincipal user, HttpContext http, IPipelineService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CreateAsync(workspaceId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Pipelines.Edit)
            .WithName(Operations.Create)
            .Produces<ApiResponse<PipelineDetailResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        pipelines.MapPost(Validate, async (Guid workspaceId, ValidatePipelineRequest request, HttpContext http, IPipelineService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ValidateAsync(workspaceId, request, ct)))
            .RequirePermission(Permissions.Pipelines.Edit)
            .WithName(Operations.ValidateYaml)
            .Produces<ApiResponse<PipelineValidationResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        pipelines.MapGet(ById, async (Guid workspaceId, Guid pipelineId, HttpContext http, IPipelineService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, pipelineId, ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<PipelineDetailResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        pipelines.MapPut(ById, async (Guid workspaceId, Guid pipelineId, UpdatePipelineRequest request, ClaimsPrincipal user, HttpContext http,
                    IPipelineService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.UpdateAsync(workspaceId, pipelineId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Pipelines.Edit)
            .WithName(Operations.Update)
            .Produces<ApiResponse<PipelineDetailResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        pipelines.MapDelete(ById, async (Guid workspaceId, Guid pipelineId, HttpContext http, IPipelineService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, pipelineId, ct)))
            .RequirePermission(Permissions.Pipelines.Edit)
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        pipelines.MapGet(Runs, async (Guid workspaceId, Guid pipelineId, int? page, int? pageSize, HttpContext http, IPipelineRunService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId, pipelineId, new PipelineRunListRequest(page, pageSize), ct)))
            .WithName(Operations.ListRuns)
            .Produces<ApiResponse<PagedResponse<PipelineRunResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        // What its deploy steps need on top (applications, variables, protected environments) is checked by the service.
        pipelines.MapPost(Runs, async (Guid workspaceId, Guid pipelineId, StartPipelineRunRequest request, ClaimsPrincipal user, HttpContext http,
                    IPipelineRunService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.StartAsync(workspaceId, pipelineId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Builds.Run)
            .WithName(Operations.Start)
            .Produces<ApiResponse<PipelineRunResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        var runs = group.MapGroup(WorkspaceGroup + RunGroup).WithTags(Tag);

        runs.MapGet(RunById, async (Guid workspaceId, Guid runId, HttpContext http, IPipelineRunService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, runId, ct)))
            .WithName(Operations.GetRun)
            .Produces<ApiResponse<PipelineRunDetailResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        runs.MapPost(CancelRun, async (Guid workspaceId, Guid runId, HttpContext http, IPipelineRunService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CancelAsync(workspaceId, runId, ct)))
            .RequirePermission(Permissions.Builds.Run)
            .WithName(Operations.CancelRun)
            .Produces<ApiResponse<PipelineRunResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        runs.MapPost(DeployRun, async (Guid workspaceId, Guid runId, DeployPipelineRunRequest request, ClaimsPrincipal user, HttpContext http,
                    IPipelineRunService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeployAsync(workspaceId, runId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Apps.Deploy)
            .WithName(Operations.DeployRun)
            .Produces<ApiResponse<PipelineRunResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);
    }
}
