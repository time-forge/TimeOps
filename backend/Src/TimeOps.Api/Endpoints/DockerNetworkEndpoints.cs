using TimeOps.Application.Features.Docker;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Docker;

namespace TimeOps.Api.Endpoints;

/// <summary>Networks of a Docker host, read from the daemon on demand. Reads only.</summary>
public sealed class DockerNetworkEndpoints : IEndpoint
{
    public const string Group = DockerHostEndpoints.Group + DockerHostEndpoints.ById + "/networks";
    public const string Tag = "DockerNetworks";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;

    public static class Operations
    {
        public const string List = "ListDockerHostNetworks";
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
    }
}
