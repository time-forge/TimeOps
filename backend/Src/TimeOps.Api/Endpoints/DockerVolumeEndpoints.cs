using TimeOps.Api.Configs;
using TimeOps.Application.Features.Docker;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Docker;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>Volumes of a Docker host, read from the daemon on demand; a compose project's at a time (an application page).</summary>
public sealed class DockerVolumeEndpoints : IEndpoint
{
    public const string Group = DockerHostEndpoints.Group + DockerHostEndpoints.ById + "/volumes";
    public const string Tag = "DockerVolumes";
    public const string ByName = "/{name}";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;

    public static class Operations
    {
        public const string List = "ListDockerVolumes";
        public const string Delete = "DeleteDockerVolume";
    }

    public void Map(RouteGroupBuilder group)
    {
        var volumes = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        volumes.MapGet("", async (Guid workspaceId, Guid hostId, string? project, bool? sizes, HttpContext http, IDockerVolumeService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId, hostId, new DockerVolumeListRequest(project, sizes), ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<DockerVolumeListResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        volumes.MapDelete(ByName, async (Guid workspaceId, Guid hostId, string name, HttpContext http, IDockerVolumeService service,
                    CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, hostId, new DeleteDockerVolumeRequest(name), ct)))
            .RequirePermission(Permissions.Docker.Edit)
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);
    }
}
