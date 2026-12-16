using TimeOps.Api.Configs;
using TimeOps.Application.Features.Docker;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Docker;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>A Docker host's overview (daemon facts, disk use by kind, server disk) and build cache removal.</summary>
public sealed class DockerHostOverviewEndpoints : IEndpoint
{
    public const string Group = DockerHostEndpoints.Group + DockerHostEndpoints.ById;
    public const string Tag = "DockerHostOverview";
    public const string Overview = "/overview";
    public const string BuildCachePrune = "/build-cache/prune";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;

    public static class Operations
    {
        public const string Get = "GetDockerHostOverview";
        public const string PruneBuildCache = "PruneDockerBuildCache";
    }

    public void Map(RouteGroupBuilder group)
    {
        var host = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        host.MapGet(Overview, async (Guid workspaceId, Guid hostId, bool? volumes, HttpContext http, IDockerHostOverviewService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, hostId, volumes ?? false, ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<DockerHostOverviewResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        host.MapPost(BuildCachePrune, async (Guid workspaceId, Guid hostId, HttpContext http, IDockerHostOverviewService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.PruneBuildCacheAsync(workspaceId, hostId, ct)))
            .RequirePermission(Permissions.Docker.Edit)
            .WithName(Operations.PruneBuildCache)
            .Produces<ApiResponse<DockerBuildCachePruneResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);
    }
}
