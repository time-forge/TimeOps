using System.Security.Claims;
using TimeOps.Api.Configs;
using TimeOps.Application.Features.Builds;
using TimeOps.Contracts.Builds;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>Builds: an image built from a repository or an allowed directory on a Docker host, with its live log.</summary>
public sealed class BuildEndpoints : IEndpoint
{
    public const string Group = "/builds";
    public const string Tag = "Builds";
    public const string Root = "/";
    public const string Options = "/options";
    public const string ById = "/{runId:guid}";
    public const string Logs = ById + "/logs";
    public const string Cancel = ById + "/cancel";
    public const string Rebuild = ById + "/rebuild";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;
    private const string UnknownUser = "unknown";

    public static class Operations
    {
        public const string Start = "StartBuild";
        public const string List = "GetBuilds";
        public const string GetOptions = "GetBuildOptions";
        public const string Get = "GetBuildById";
        public const string GetLogs = "GetBuildLogs";
        public const string Cancel = "CancelBuild";
        public const string Rebuild = "RebuildBuild";
    }

    public void Map(RouteGroupBuilder group)
    {
        var builds = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        builds.MapPost(Root, async (Guid workspaceId, StartBuildRequest request, ClaimsPrincipal user, HttpContext http, IBuildService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.StartAsync(workspaceId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Builds.Run)
            .WithName(Operations.Start)
            .Produces<ApiResponse<BuildRunResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        builds.MapGet(Root, async (Guid workspaceId, int? page, int? pageSize, Guid? repositoryId, Guid? dockerHostId, string? status, string? sortBy,
                    bool? sortDesc, HttpContext http, IBuildService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId,
                    new BuildRunListRequest(page, pageSize, repositoryId, dockerHostId, status, sortBy, sortDesc), ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<PagedResponse<BuildRunResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        builds.MapGet(Options, (HttpContext http, IBuildService service) => ApiResults.Ok(http, service.GetOptions()))
            .WithName(Operations.GetOptions)
            .Produces<ApiResponse<BuildOptionsResponse>>();

        builds.MapGet(ById, async (Guid workspaceId, Guid runId, HttpContext http, IBuildService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, runId, ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<BuildRunDetailResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        builds.MapGet(Logs, async (Guid workspaceId, Guid runId, long? afterSeq, HttpContext http, IBuildService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetLogsAsync(workspaceId, runId, afterSeq ?? 0, ct)))
            .WithName(Operations.GetLogs)
            .Produces<ApiResponse<IReadOnlyList<RunLogLine>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        builds.MapPost(Cancel, async (Guid workspaceId, Guid runId, HttpContext http, IBuildService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CancelAsync(workspaceId, runId, ct)))
            .RequirePermission(Permissions.Builds.Run)
            .WithName(Operations.Cancel)
            .Produces<ApiResponse<BuildRunResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        builds.MapPost(Rebuild, async (Guid workspaceId, Guid runId, ClaimsPrincipal user, HttpContext http, IBuildService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.RebuildAsync(workspaceId, runId, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Builds.Run)
            .WithName(Operations.Rebuild)
            .Produces<ApiResponse<BuildRunResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);
    }
}
