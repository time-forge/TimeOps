using System.Security.Claims;
using TimeOps.Api.Configs;
using TimeOps.Application.Features.Runs;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>Provisioning runs: start on a server, list, detail, stored logs, cancel. Live logs: /hubs/runs.</summary>
public sealed class RunEndpoints : IEndpoint
{
    public const string Group = "/runs";
    public const string Tag = "Runs";
    public const string ById = "/{runId:guid}";
    public const string Logs = "/{runId:guid}/logs";
    public const string Cancel = "/{runId:guid}/cancel";
    public const string DeleteMany = "/delete";
    public const string ServerRuns = "/servers/{serverId:guid}/runs";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;
    private const string UnknownUser = "unknown";

    public static class Operations
    {
        public const string Start = "StartRun";
        public const string List = "GetRuns";
        public const string Get = "GetRunById";
        public const string GetLogs = "GetRunLogs";
        public const string CancelRun = "CancelRun";
        public const string Delete = "DeleteRun";
        public const string DeleteManyRuns = "DeleteRuns";
    }

    public void Map(RouteGroupBuilder group)
    {
        var workspace = group.MapGroup(WorkspaceGroup).WithTags(Tag);

        workspace.MapPost(ServerRuns, async (Guid workspaceId, Guid serverId, StartRunRequest request, ClaimsPrincipal user,
                    HttpContext http, IRunService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.StartAsync(workspaceId, serverId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Servers.Edit)
            .WithName(Operations.Start)
            .Produces<ApiResponse<RunResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        var runs = workspace.MapGroup(Group);

        // Bound one by one (not [AsParameters]) so the query names stay camelCase in OpenAPI.
        runs.MapGet("/", async (Guid workspaceId, int? page, int? pageSize, string? status, bool? checkMode, string? search,
                    string? sortBy, bool? sortDesc, HttpContext http, IRunService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId,
                    new RunListRequest(page, pageSize, status, checkMode, search, sortBy, sortDesc), ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<PagedResponse<RunResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        runs.MapGet(ById, async (Guid workspaceId, Guid runId, HttpContext http, IRunService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, runId, ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<RunDetailResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        runs.MapGet(Logs, async (Guid workspaceId, Guid runId, long? afterSeq, HttpContext http, IRunService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetLogsAsync(workspaceId, runId, afterSeq ?? 0, ct)))
            .WithName(Operations.GetLogs)
            .Produces<ApiResponse<IReadOnlyList<RunLogLine>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        runs.MapPost(Cancel, async (Guid workspaceId, Guid runId, HttpContext http, IRunService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CancelAsync(workspaceId, runId, ct)))
            .RequirePermission(Permissions.Servers.Edit)
            .WithName(Operations.CancelRun)
            .Produces<ApiResponse<RunResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        runs.MapDelete(ById, async (Guid workspaceId, Guid runId, HttpContext http, IRunService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, runId, ct)))
            .RequirePermission(Permissions.Servers.Edit)
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        // POST, not DELETE with a body: some proxies and clients drop DELETE bodies.
        runs.MapPost(DeleteMany, async (Guid workspaceId, DeleteRunsRequest request, HttpContext http, IRunService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteManyAsync(workspaceId, request, ct)))
            .RequirePermission(Permissions.Servers.Edit)
            .WithName(Operations.DeleteManyRuns)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);
    }
}
