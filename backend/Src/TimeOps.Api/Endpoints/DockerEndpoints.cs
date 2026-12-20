using System.Security.Claims;
using TimeOps.Api.Configs;
using TimeOps.Application.Features.Docker;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Runs;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>Docker hosts: servers running Docker, deploy targets of Docker applications.</summary>
public sealed class DockerHostEndpoints : IEndpoint
{
    public const string Group = "/docker-hosts";
    public const string Tag = "DockerHosts";
    public const string Root = "/";
    public const string ById = "/{hostId:guid}";
    public const string Check = ById + "/check";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;
    private const string UnknownUser = "unknown";

    public static class Operations
    {
        public const string List = "GetDockerHosts";
        public const string Get = "GetDockerHostById";
        public const string Create = "CreateDockerHost";
        public const string Check = "CheckDockerHost";
        public const string Delete = "DeleteDockerHost";
    }

    public void Map(RouteGroupBuilder group)
    {
        var hosts = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        hosts.MapGet(Root, async (Guid workspaceId, HttpContext http, IDockerHostService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId, ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<IReadOnlyList<DockerHostResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        hosts.MapGet(ById, async (Guid workspaceId, Guid hostId, HttpContext http, IDockerHostService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, hostId, ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<DockerHostResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        hosts.MapPost(Root, async (Guid workspaceId, CreateDockerHostRequest request, ClaimsPrincipal user, HttpContext http,
                    IDockerHostService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CreateAsync(workspaceId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Docker.Edit)
            .WithName(Operations.Create)
            .Produces<ApiResponse<DockerHostResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        hosts.MapPost(Check, async (Guid workspaceId, Guid hostId, HttpContext http, IDockerHostService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CheckAsync(workspaceId, hostId, ct)))
            .RequirePermission(Permissions.Docker.Edit)
            .WithName(Operations.Check)
            .Produces<ApiResponse<DockerHostResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        hosts.MapDelete(ById, async (Guid workspaceId, Guid hostId, HttpContext http, IDockerHostService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, hostId, ct)))
            .RequirePermission(Permissions.Docker.Edit)
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);
    }
}

/// <summary>Built-in Docker application templates (workspace-scoped route like every other).</summary>
public sealed class DockerTemplateEndpoints : IEndpoint
{
    public const string Group = "/docker-templates";
    public const string Tag = "DockerTemplates";
    public const string Root = "/";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;

    public static class Operations
    {
        public const string List = "GetDockerTemplates";
    }

    public void Map(RouteGroupBuilder group) =>
        group.MapGroup(WorkspaceGroup + Group).WithTags(Tag)
            .MapGet(Root, (Guid workspaceId, bool? includeSystem, HttpContext http, IDockerTemplateService service) =>
                ApiResults.FromResult(http, FluentResults.Result.Ok(service.List(includeSystem ?? false))))
            .WithName(Operations.List)
            .Produces<ApiResponse<IReadOnlyList<DockerTemplateResponse>>>();
}

/// <summary>Docker applications: a compose project on a Docker host.</summary>
public sealed class DockerAppEndpoints : IEndpoint
{
    public const string Group = "/docker-apps";
    public const string Tag = "DockerApps";
    public const string Root = "/";
    public const string ById = "/{appId:guid}";
    public const string Refresh = ById + "/refresh";
    public const string Stats = ById + "/stats";
    public const string Start = ById + "/start";
    public const string Stop = ById + "/stop";
    public const string Restart = ById + "/restart";
    public const string RevealTemplateValue = ById + "/template-values/{input}/reveal";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;
    private const string UnknownUser = "unknown";

    public static class Operations
    {
        public const string List = "GetDockerApps";
        public const string Get = "GetDockerAppById";
        public const string Create = "CreateDockerApp";
        public const string Update = "UpdateDockerApp";
        public const string Refresh = "RefreshDockerApp";
        public const string Stats = "GetDockerAppStats";
        public const string Start = "StartDockerApp";
        public const string Stop = "StopDockerApp";
        public const string Restart = "RestartDockerApp";
        public const string RevealTemplateValue = "RevealDockerAppTemplateValue";
        public const string Delete = "DeleteDockerApp";
    }

    public void Map(RouteGroupBuilder group)
    {
        var apps = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        apps.MapGet(Root, async (Guid workspaceId, int? page, int? pageSize, Guid? dockerHostId, string? search, string? sortBy, bool? sortDesc,
                    Guid? environmentId, HttpContext http, IDockerAppService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId,
                    new DockerAppListRequest(page, pageSize, dockerHostId, search, sortBy, sortDesc, environmentId), ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<PagedResponse<DockerAppSummaryResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        apps.MapGet(ById, async (Guid workspaceId, Guid appId, HttpContext http, IDockerAppService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, appId, ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<DockerAppResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        apps.MapPost(Root, async (Guid workspaceId, CreateDockerAppRequest request, ClaimsPrincipal user, HttpContext http,
                    IDockerAppService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CreateAsync(workspaceId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Apps.Edit)
            .WithName(Operations.Create)
            .Produces<ApiResponse<DockerAppResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        apps.MapPut(ById, async (Guid workspaceId, Guid appId, UpdateDockerAppRequest request, ClaimsPrincipal user, HttpContext http,
                    IDockerAppService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.UpdateAsync(workspaceId, appId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Apps.Edit)
            .WithName(Operations.Update)
            .Produces<ApiResponse<DockerAppResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        // Reads the containers on the host now (SSH); never polled by a worker.
        apps.MapPost(Refresh, async (Guid workspaceId, Guid appId, HttpContext http, IDockerAppService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.RefreshAsync(workspaceId, appId, ct)))
            .RequireMember()
            .WithName(Operations.Refresh)
            .Produces<ApiResponse<DockerAppResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        // CPU and memory of the running containers now (SSH, each container cached 15 s); the page polls it while Overview is open.
        apps.MapGet(Stats, async (Guid workspaceId, Guid appId, HttpContext http, IDockerAppStatsService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, appId, ct)))
            .RequireMember()
            .WithName(Operations.Stats)
            .Produces<ApiResponse<DockerAppStatsResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        // Start / stop / restart the application's containers in dependency order (not runs; saved changes are not applied).
        foreach (var (route, name, action) in new (string, string, Func<IDockerAppControlService, Guid, Guid, CancellationToken, Task<FluentResults.Result<DockerAppResponse>>>)[]
                 {
                     (Start, Operations.Start, (s, w, a, ct) => s.StartAsync(w, a, ct)),
                     (Stop, Operations.Stop, (s, w, a, ct) => s.StopAsync(w, a, ct)),
                     (Restart, Operations.Restart, (s, w, a, ct) => s.RestartAsync(w, a, ct)),
                 })
            apps.MapPost(route, async (Guid workspaceId, Guid appId, HttpContext http, IDockerAppControlService service, CancellationToken ct) =>
                    ApiResults.FromResult(http, await action(service, workspaceId, appId, ct)))
                .RequirePermission(Permissions.Apps.Deploy)
                .WithName(name)
                .Produces<ApiResponse<DockerAppResponse>>()
                .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
                .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict)
                .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        // POST: a read that exposes a secret is an action (audited), never cached or prefetched like a GET.
        apps.MapPost(RevealTemplateValue, async (Guid workspaceId, Guid appId, string input, HttpContext http, IDockerAppService service,
                CancellationToken ct) => ApiResults.FromResult(http, await service.RevealTemplateValueAsync(workspaceId, appId, input, ct)))
            .RequirePermission(Permissions.Secrets.Reveal)
            .WithName(Operations.RevealTemplateValue)
            .Produces<ApiResponse<DockerTemplateValueResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        apps.MapDelete(ById, async (Guid workspaceId, Guid appId, bool? forget, bool? uninstall, bool? deleteVolumes, string? confirmEnvironment,
                    ClaimsPrincipal user, HttpContext http, IDockerAppService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, appId,
                    new DeleteDockerAppOptions(forget ?? false, uninstall ?? false, deleteVolumes ?? false, confirmEnvironment),
                    user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Apps.Edit)
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);
    }
}

/// <summary>Plan / apply / uninstall runs of Docker applications; live logs over /hubs/runs (<c>SubscribeDocker</c>).</summary>
public sealed class DockerAppRunEndpoints : IEndpoint
{
    public const string Group = "/docker-app-runs";
    public const string Tag = "DockerAppRuns";
    public const string Root = "/";
    public const string ById = "/{runId:guid}";
    public const string Logs = "/{runId:guid}/logs";
    public const string Cancel = "/{runId:guid}/cancel";
    /// <summary>Under <see cref="DockerAppEndpoints.Group"/>/{appId}.</summary>
    public const string AppRuns = "/runs";
    private const string AppRunsRoute = DockerAppEndpoints.Group + DockerAppEndpoints.ById + AppRuns;
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;
    private const string UnknownUser = "unknown";

    public static class Operations
    {
        public const string Start = "StartDockerAppRun";
        public const string List = "GetDockerAppRuns";
        public const string Get = "GetDockerAppRunById";
        public const string GetLogs = "GetDockerAppRunLogs";
        public const string Cancel = "CancelDockerAppRun";
    }

    public void Map(RouteGroupBuilder group)
    {
        var workspace = group.MapGroup(WorkspaceGroup).WithTags(Tag);
        var runs = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        workspace.MapPost(AppRunsRoute, async (Guid workspaceId, Guid appId, StartDockerAppRunRequest request, ClaimsPrincipal user, HttpContext http,
                    IDockerAppRunService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.StartAsync(workspaceId, appId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Apps.Deploy)
            .WithName(Operations.Start)
            .Produces<ApiResponse<DockerAppRunResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        runs.MapGet(Root, async (Guid workspaceId, int? page, int? pageSize, Guid? appId, string? status, string? mode, string? sortBy, bool? sortDesc,
                    Guid? dockerHostId, HttpContext http, IDockerAppRunService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId,
                    new DockerAppRunListRequest(page, pageSize, appId, status, mode, sortBy, sortDesc, dockerHostId), ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<PagedResponse<DockerAppRunResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        runs.MapGet(ById, async (Guid workspaceId, Guid runId, HttpContext http, IDockerAppRunService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, runId, ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<DockerAppRunDetailResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        runs.MapGet(Logs, async (Guid workspaceId, Guid runId, long? afterSeq, HttpContext http, IDockerAppRunService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetLogsAsync(workspaceId, runId, afterSeq ?? 0, ct)))
            .WithName(Operations.GetLogs)
            .Produces<ApiResponse<IReadOnlyList<RunLogLine>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        runs.MapPost(Cancel, async (Guid workspaceId, Guid runId, HttpContext http, IDockerAppRunService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CancelAsync(workspaceId, runId, ct)))
            .RequirePermission(Permissions.Apps.Deploy)
            .WithName(Operations.Cancel)
            .Produces<ApiResponse<DockerAppRunResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);
    }
}
