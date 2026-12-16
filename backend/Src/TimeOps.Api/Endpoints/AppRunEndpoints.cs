using System.Security.Claims;
using TimeOps.Api.Configs;
using TimeOps.Application.Features.Apps;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>Plan / apply / uninstall runs of applications; live logs over /hubs/runs (<c>SubscribeApp</c>).</summary>
public sealed class AppRunEndpoints : IEndpoint
{
    public const string Group = "/application-runs";
    public const string Tag = "ApplicationRuns";
    public const string Root = "/";
    public const string ById = "/{runId:guid}";
    public const string Logs = "/{runId:guid}/logs";
    public const string Cancel = "/{runId:guid}/cancel";
    /// <summary>Under <see cref="AppEndpoints.Group"/>/{appId}.</summary>
    public const string AppRuns = "/runs";
    private const string AppRunsRoute = AppEndpoints.Group + AppEndpoints.ById + AppRuns;
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;
    private const string UnknownUser = "unknown";

    public static class Operations
    {
        public const string Start = "StartApplicationRun";
        public const string List = "GetApplicationRuns";
        public const string Get = "GetApplicationRunById";
        public const string GetLogs = "GetApplicationRunLogs";
        public const string Cancel = "CancelApplicationRun";
    }

    public void Map(RouteGroupBuilder group)
    {
        var workspace = group.MapGroup(WorkspaceGroup).WithTags(Tag);
        var runs = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        workspace.MapPost(AppRunsRoute, async (Guid workspaceId, Guid appId, StartAppRunRequest request, ClaimsPrincipal user, HttpContext http,
                    IAppRunService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.StartAsync(workspaceId, appId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Apps.Deploy)
            .WithName(Operations.Start)
            .Produces<ApiResponse<AppRunResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        runs.MapGet(Root, async (Guid workspaceId, int? page, int? pageSize, Guid? appId, string? status, string? mode, string? search,
                    string? sortBy, bool? sortDesc, HttpContext http, IAppRunService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId,
                    new AppRunListRequest(page, pageSize, appId, status, mode, search, sortBy, sortDesc), ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<PagedResponse<AppRunResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        runs.MapGet(ById, async (Guid workspaceId, Guid runId, HttpContext http, IAppRunService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, runId, ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<AppRunDetailResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        runs.MapGet(Logs, async (Guid workspaceId, Guid runId, long? afterSeq, HttpContext http, IAppRunService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetLogsAsync(workspaceId, runId, afterSeq ?? 0, ct)))
            .WithName(Operations.GetLogs)
            .Produces<ApiResponse<IReadOnlyList<RunLogLine>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        runs.MapPost(Cancel, async (Guid workspaceId, Guid runId, HttpContext http, IAppRunService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CancelAsync(workspaceId, runId, ct)))
            .RequirePermission(Permissions.Apps.Deploy)
            .WithName(Operations.Cancel)
            .Produces<ApiResponse<AppRunResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);
    }
}
