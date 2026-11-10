using System.Security.Claims;
using TimeOps.Application.Features.Runs;
using TimeOps.Contracts.Runs;

namespace TimeOps.Api.Endpoints;

/// <summary>Provisioning runs: start on a server, list, detail, stored logs, cancel. Live logs: /hubs/runs.</summary>
public sealed class RunEndpoints : IEndpoint
{
    public const string Group = "/runs";
    public const string Tag = "Runs";
    public const string ById = "/{runId:guid}";
    public const string Logs = "/{runId:guid}/logs";
    public const string Cancel = "/{runId:guid}/cancel";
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
    }

    public void Map(RouteGroupBuilder group)
    {
        var workspace = group.MapGroup(WorkspaceGroup).WithTags(Tag);

        workspace.MapPost(ServerRuns, async (Guid workspaceId, Guid serverId, StartRunRequest request, ClaimsPrincipal user,
                    HttpContext http, IRunService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.StartAsync(workspaceId, serverId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .WithName(Operations.Start)
            .Produces<ApiResponse<RunResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        var runs = workspace.MapGroup(Group);

        runs.MapGet("/", async (Guid workspaceId, HttpContext http, IRunService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId, ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<IReadOnlyList<RunResponse>>>()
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
            .WithName(Operations.CancelRun)
            .Produces<ApiResponse<RunResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);
    }
}

/// <summary>Built-in profiles (not workspace-scoped: they ship with TimeOps).</summary>
public sealed class ProfileEndpoints : IEndpoint
{
    public const string Group = "/profiles";
    public const string Tag = "Profiles";

    public static class Operations
    {
        public const string List = "GetProfiles";
    }

    public void Map(RouteGroupBuilder group) =>
        group.MapGroup(Group).WithTags(Tag)
            .MapGet("/", (HttpContext http, IProfileService service) => ApiResults.Ok(http, service.List()))
            .WithName(Operations.List)
            .Produces<ApiResponse<IReadOnlyList<ProfileResponse>>>();
}
