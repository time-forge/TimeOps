using TimeOps.Application.Features.Docker;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Docker;

namespace TimeOps.Api.Endpoints;

/// <summary>Containers of a Docker host (any container of the daemon, not only Docker applications'). Reads only.</summary>
public sealed class DockerContainerEndpoints : IEndpoint
{
    public const string Group = DockerHostEndpoints.Group + DockerHostEndpoints.ById + "/containers";
    public const string Tag = "DockerContainers";
    public const string Logs = "/{container}/logs";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;

    public static class Operations
    {
        public const string Logs = "GetDockerContainerLogs";
    }

    public void Map(RouteGroupBuilder group)
    {
        var containers = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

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
