using TimeOps.Api.Configs;
using TimeOps.Application.Features.Docker;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Docker;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>Containers of a Docker host (any container of the daemon, not only Docker applications'). Read, start / stop / restart, delete, logs.</summary>
public sealed class DockerContainerEndpoints : IEndpoint
{
    public const string Group = DockerHostEndpoints.Group + DockerHostEndpoints.ById + "/containers";
    public const string Tag = "DockerContainers";
    public const string Logs = "/{container}/logs";
    public const string Actions = "/actions";
    public const string ByName = "/{container}";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;

    public static class Operations
    {
        public const string Logs = "GetDockerContainerLogs";
        public const string List = "ListDockerHostContainers";
        public const string Get = "GetDockerContainer";
        public const string Act = "ActOnDockerContainers";
        public const string Delete = "DeleteDockerContainer";
    }

    public void Map(RouteGroupBuilder group)
    {
        var containers = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        containers.MapGet("", async (Guid workspaceId, Guid hostId, HttpContext http, IDockerContainerService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId, hostId, ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<DockerHostContainerListResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        containers.MapGet(ByName, async (Guid workspaceId, Guid hostId, string container, HttpContext http, IDockerContainerService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, hostId, new GetDockerContainerRequest(container), ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<DockerContainerDetailResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        containers.MapPost(Actions, async (Guid workspaceId, Guid hostId, DockerContainerActionRequest request, HttpContext http,
                    IDockerContainerService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ActAsync(workspaceId, hostId, request, ct)))
            .RequirePermission(Permissions.Docker.Edit)
            .WithName(Operations.Act)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        containers.MapDelete(ByName, async (Guid workspaceId, Guid hostId, string container, HttpContext http, IDockerContainerService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, hostId, new DeleteDockerContainerRequest(container), ct)))
            .RequirePermission(Permissions.Docker.Edit)
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        containers.MapGet(Logs, async (Guid workspaceId, Guid hostId, string container, int? tailLines, int? sinceSeconds, bool? timestamps,
                    HttpContext http, IDockerContainerService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetLogsAsync(workspaceId, hostId,
                    new DockerContainerLogRequest(container, tailLines, sinceSeconds, timestamps), ct)))
            .WithName(Operations.Logs)
            .Produces<ApiResponse<DockerContainerLogResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);
    }
}
