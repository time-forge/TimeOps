using TimeOps.Application.Features.Docker;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Docker;

namespace TimeOps.Api.Endpoints;

/// <summary>Images of a Docker host, read from the daemon on demand: list, delete one, remove the unused ones.</summary>
public sealed class DockerImageEndpoints : IEndpoint
{
    public const string Group = DockerHostEndpoints.Group + DockerHostEndpoints.ById + "/images";
    public const string Tag = "DockerImages";
    public const string ById = "/{id}";
    public const string Prune = "/prune";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;

    public static class Operations
    {
        public const string List = "ListDockerImages";
        public const string Delete = "DeleteDockerImage";
        public const string Prune = "PruneDockerImages";
    }

    public void Map(RouteGroupBuilder group)
    {
        var images = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        images.MapGet("", async (Guid workspaceId, Guid hostId, HttpContext http, IDockerImageService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId, hostId, ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<DockerImageListResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        images.MapPost(Prune, async (Guid workspaceId, Guid hostId, HttpContext http, IDockerImageService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.PruneAsync(workspaceId, hostId, ct)))
            .WithName(Operations.Prune)
            .Produces<ApiResponse<DockerImagePruneResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        images.MapDelete(ById, async (Guid workspaceId, Guid hostId, string id, HttpContext http, IDockerImageService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, hostId, new DeleteDockerImageRequest(id), ct)))
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);
    }
}
