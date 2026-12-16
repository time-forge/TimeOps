using System.Security.Claims;
using TimeOps.Api.Configs;
using TimeOps.Application.Features.Clusters;
using TimeOps.Contracts.Clusters;
using TimeOps.Contracts.Common;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Endpoints;

/// <summary>Kubernetes clusters of a workspace (v1: single-node k3s from a server).</summary>
public sealed class ClusterEndpoints : IEndpoint
{
    public const string Group = "/clusters";
    public const string Tag = "Clusters";
    public const string Root = "/";
    public const string ById = "/{clusterId:guid}";
    public const string FromServer = "/from-server";
    public const string Test = "/{clusterId:guid}/test";
    public const string Import = "/import";
    public const string KubeconfigSuffix = "/kubeconfig";
    public const string Kubeconfig = ById + KubeconfigSuffix;
    public const string RefreshCredentials = ById + "/refresh-credentials";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;
    private const string UnknownUser = "unknown";

    public static class Operations
    {
        public const string List = "GetClusters";
        public const string Get = "GetClusterById";
        public const string CreateFromServer = "CreateClusterFromServer";
        public const string Test = "TestCluster";
        public const string Delete = "DeleteCluster";
        public const string Import = "ImportCluster";
        public const string ReplaceKubeconfig = "ReplaceClusterKubeconfig";
        public const string RefreshCredentials = "RefreshClusterCredentials";
    }

    public void Map(RouteGroupBuilder group)
    {
        var clusters = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        clusters.MapGet(Root, async (Guid workspaceId, HttpContext http, IClusterService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync(workspaceId, ct)))
            .WithName(Operations.List)
            .Produces<ApiResponse<IReadOnlyList<ClusterResponse>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        clusters.MapGet(ById, async (Guid workspaceId, Guid clusterId, HttpContext http, IClusterService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetAsync(workspaceId, clusterId, ct)))
            .WithName(Operations.Get)
            .Produces<ApiResponse<ClusterResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        clusters.MapPost(FromServer, async (Guid workspaceId, CreateClusterFromServerRequest request, ClaimsPrincipal user, HttpContext http,
                    IClusterService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.CreateFromServerAsync(workspaceId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Clusters.Edit)
            .WithName(Operations.CreateFromServer)
            .Produces<ApiResponse<ClusterResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        clusters.MapPost(Import, async (Guid workspaceId, ImportClusterRequest request, ClaimsPrincipal user, HttpContext http,
                    IClusterService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ImportAsync(workspaceId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Clusters.Edit)
            .WithName(Operations.Import)
            .Produces<ApiResponse<ClusterResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);

        clusters.MapPut(Kubeconfig, async (Guid workspaceId, Guid clusterId, ReplaceKubeconfigRequest request, ClaimsPrincipal user,
                    HttpContext http, IClusterService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ReplaceKubeconfigAsync(workspaceId, clusterId, request, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Clusters.Edit)
            .WithName(Operations.ReplaceKubeconfig)
            .Produces<ApiResponse<ClusterResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound);

        clusters.MapPost(RefreshCredentials, async (Guid workspaceId, Guid clusterId, ClaimsPrincipal user, HttpContext http,
                    IClusterService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.RefreshCredentialsAsync(workspaceId, clusterId, user.Identity?.Name ?? UnknownUser, ct)))
            .RequirePermission(Permissions.Clusters.Edit)
            .WithName(Operations.RefreshCredentials)
            .Produces<ApiResponse<ClusterResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        clusters.MapPost(Test, async (Guid workspaceId, Guid clusterId, HttpContext http, IClusterService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.TestAsync(workspaceId, clusterId, ct)))
            .RequirePermission(Permissions.Clusters.Edit)
            .WithName(Operations.Test)
            .Produces<ApiResponse<ClusterResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        clusters.MapDelete(ById, async (Guid workspaceId, Guid clusterId, HttpContext http, IClusterService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, clusterId, ct)))
            .RequirePermission(Permissions.Clusters.Edit)
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict);
    }
}
