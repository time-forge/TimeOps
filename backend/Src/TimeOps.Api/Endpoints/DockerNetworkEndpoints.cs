using TimeOps.Api.Configs;
using TimeOps.Application.Features.Docker;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Docker;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>Networks of a Docker host, read from the daemon on demand: list, delete one, remove the unused ones.</summary>
public sealed class DockerNetworkEndpoints : IEndpoint
{
    public const string Group = DockerHostEndpoints.Group + DockerHostEndpoints.ById + "/networks";
    public const string Tag = "DockerNetworks";
    public const string ById = "/{id}";
    public const string Prune = "/prune";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;

    public static class Operations
    {
        public const string List = "ListDockerHostNetworks";
        public const string Delete = "DeleteDockerNetwork";
        public const string Prune = "PruneDockerNetworks";
    }

    public void Map(RouteGroupBuilder group)
    {
        var networks = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        networks.MapGet("", async (Guid workspaceId, Guid hostId, HttpContext http, IDockerNetworkService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId, hostId, ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<DockerHostNetworkListResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        networks.MapDelete(ById, async (Guid workspaceId, Guid hostId, string id, HttpContext http, IDockerNetworkService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, hostId, new DeleteDockerNetworkRequest(id), ct)))
            .RequirePermission(Permissions.Docker.Edit)
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        networks.MapPost(Prune, async (Guid workspaceId, Guid hostId, HttpContext http, IDockerNetworkService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.PruneAsync(workspaceId, hostId, ct)))
            .RequirePermission(Permissions.Docker.Edit)
            .WithName(Operations.Prune)
            .Produces<ApiResponse<DockerNetworkPruneResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);
    }
}
