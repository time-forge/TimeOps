using Microsoft.AspNetCore.Mvc;
using TimeOps.Api.Configs;
using TimeOps.Application.Features.ClusterResources;
using TimeOps.Contracts.ClusterResources;
using TimeOps.Domains.Entities;
using TimeOps.Kubernetes.Resources;

namespace TimeOps.Api.Endpoints;

/// <summary>
/// Kubernetes objects of a cluster (cluster pages, docs/api/cluster-resources.md). One typed list per kind of the
/// catalog; object routes take the kind slug and <c>?namespace=</c> (required for namespaced kinds).
/// </summary>
public sealed class ClusterResourceEndpoints : IEndpoint
{
    public const string Group = ClusterEndpoints.Group + ClusterEndpoints.ById + "/resources";
    public const string Tag = "Cluster resources";
    public const string ByName = "/{kind}/{name}";
    public const string Yaml = ByName + "/yaml";
    public const string Detail = ByName + "/detail";
    /// <summary>A Secret's values (reveal / update); separate from the detail so permissions can guard it alone later.</summary>
    public const string SecretData = "/" + ResourceKinds.Secrets + "/{name}/data";
    /// <summary>A ConfigMap's values changed per key (the detail sheet); values are read from the detail.</summary>
    public const string ConfigMapData = "/" + ResourceKinds.ConfigMaps + "/{name}/data";
    private const string NoStore = "no-store";
    public const string Restart = ByName + "/restart";
    public const string Scale = ByName + "/scale";
    public const string Logs = "/" + ResourceKinds.Pods + "/{name}/logs";
    /// <summary>Query parameter of the namespace (a C# keyword, so bound by name).</summary>
    public const string NamespaceQuery = "namespace";
    private const string WorkspaceGroup = WorkspaceEndpoints.Group + WorkspaceEndpoints.ById;

    public static class Operations
    {
        public const string ListNodes = "GetClusterNodes";
        public const string ListNamespaces = "GetClusterNamespaces";
        public const string ListEvents = "GetClusterEvents";
        public const string ListDeployments = "GetClusterDeployments";
        public const string ListPods = "GetClusterPods";
        public const string ListStatefulSets = "GetClusterStatefulSets";
        public const string ListDaemonSets = "GetClusterDaemonSets";
        public const string ListJobs = "GetClusterJobs";
        public const string ListServices = "GetClusterServices";
        public const string ListIngresses = "GetClusterIngresses";
        public const string ListConfigMaps = "GetClusterConfigMaps";
        public const string ListSecrets = "GetClusterSecrets";
        public const string ListPvcs = "GetClusterPvcs";
        public const string GetYaml = "GetClusterResourceYaml";
        public const string GetDetail = "GetClusterResourceDetail";
        public const string RevealSecret = "GetClusterSecretData";
        public const string UpdateSecret = "UpdateClusterSecretData";
        public const string UpdateConfigMap = "UpdateClusterConfigMapData";
        public const string Replace = "ReplaceClusterResource";
        public const string Delete = "DeleteClusterResource";
        public const string Restart = "RestartClusterWorkload";
        public const string Scale = "ScaleClusterWorkload";
        public const string Logs = "GetClusterPodLogs";
    }

    public void Map(RouteGroupBuilder group)
    {
        var resources = group.MapGroup(WorkspaceGroup + Group).WithTags(Tag);

        MapList<NodeSummary>(resources, ResourceKinds.Nodes, Operations.ListNodes);
        MapList<NamespaceSummary>(resources, ResourceKinds.Namespaces, Operations.ListNamespaces);
        MapList<EventSummary>(resources, ResourceKinds.Events, Operations.ListEvents);
        MapList<DeploymentSummary>(resources, ResourceKinds.Deployments, Operations.ListDeployments);
        MapList<PodSummary>(resources, ResourceKinds.Pods, Operations.ListPods);
        MapList<StatefulSetSummary>(resources, ResourceKinds.StatefulSets, Operations.ListStatefulSets);
        MapList<DaemonSetSummary>(resources, ResourceKinds.DaemonSets, Operations.ListDaemonSets);
        MapList<JobSummary>(resources, ResourceKinds.Jobs, Operations.ListJobs);
        MapList<ServiceSummary>(resources, ResourceKinds.Services, Operations.ListServices);
        MapList<IngressSummary>(resources, ResourceKinds.Ingresses, Operations.ListIngresses);
        MapList<ConfigMapSummary>(resources, ResourceKinds.ConfigMaps, Operations.ListConfigMaps);
        MapList<SecretSummary>(resources, ResourceKinds.Secrets, Operations.ListSecrets);
        MapList<PvcSummary>(resources, ResourceKinds.Pvcs, Operations.ListPvcs);

        resources.MapGet(Detail, async (Guid workspaceId, Guid clusterId, string kind, string name, [FromQuery(Name = NamespaceQuery)] string? ns,
                    HttpContext http, IClusterResourceService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.GetDetailAsync(workspaceId, clusterId, kind, ns, name, ct)))
            .WithName(Operations.GetDetail)
            .Produces<ApiResponse<ResourceDetailResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        resources.MapGet(SecretData, async (Guid workspaceId, Guid clusterId, string name, [FromQuery(Name = NamespaceQuery)] string? ns,
                    HttpContext http, IClusterSecretService service, CancellationToken ct) =>
                {
                    NeverCache(http);
                    return ApiResults.FromResult(http, await service.RevealAsync(workspaceId, clusterId, ns ?? string.Empty, name, ct));
                })
            .RequirePermission(Permissions.Secrets.Reveal)
            .WithName(Operations.RevealSecret)
            .Produces<ApiResponse<SecretDataResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        resources.MapPatch(SecretData, async (Guid workspaceId, Guid clusterId, string name, [FromQuery(Name = NamespaceQuery)] string? ns,
                    UpdateSecretDataRequest request, HttpContext http, IClusterSecretService service, CancellationToken ct) =>
                {
                    NeverCache(http);
                    return ApiResults.FromResult(http, await service.UpdateAsync(workspaceId, clusterId, ns ?? string.Empty, name, request, ct));
                })
            .RequirePermission(Permissions.Secrets.Reveal)
            .RequirePermission(Permissions.Secrets.Edit)
            .WithName(Operations.UpdateSecret)
            .Produces<ApiResponse<SecretDataResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        resources.MapPatch(ConfigMapData, async (Guid workspaceId, Guid clusterId, string name, [FromQuery(Name = NamespaceQuery)] string? ns,
                    UpdateConfigMapDataRequest request, HttpContext http, IClusterConfigMapService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.UpdateAsync(workspaceId, clusterId, ns ?? string.Empty, name, request, ct)))
            .RequirePermission(Permissions.Clusters.Edit)
            .WithName(Operations.UpdateConfigMap)
            .Produces<ApiResponse<ConfigMapDataResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        resources.MapGet(Yaml, async (Guid workspaceId, Guid clusterId, string kind, string name, [FromQuery(Name = NamespaceQuery)] string? ns,
                    HttpContext http, IClusterResourceService service, CancellationToken ct) =>
                {
                    NeverCache(http);   // a Secret's YAML holds its data
                    return ApiResults.FromResult(http, await service.GetYamlAsync(workspaceId, clusterId, kind, ns, name, ct));
                })
            .WithName(Operations.GetYaml)
            .Produces<ApiResponse<ResourceYamlResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        resources.MapPut(ByName, async (Guid workspaceId, Guid clusterId, string kind, string name, [FromQuery(Name = NamespaceQuery)] string? ns,
                    ReplaceResourceRequest request, HttpContext http, IClusterResourceService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ReplaceAsync(workspaceId, clusterId, kind, ns, name, request, ct)))
            .RequirePermission(Permissions.Clusters.Edit)
            .WithName(Operations.Replace)
            .Produces<ApiResponse<ResourceYamlResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        // uid (optional): delete only the object that was listed, never one recreated under the same name.
        resources.MapDelete(ByName, async (Guid workspaceId, Guid clusterId, string kind, string name, [FromQuery(Name = NamespaceQuery)] string? ns,
                    string? uid, HttpContext http, IClusterResourceService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.DeleteAsync(workspaceId, clusterId, kind, ns, name, uid, ct)))
            .RequirePermission(Permissions.Clusters.Edit)
            .WithName(Operations.Delete)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status403Forbidden)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status409Conflict)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        resources.MapPost(Restart, async (Guid workspaceId, Guid clusterId, string kind, string name, [FromQuery(Name = NamespaceQuery)] string? ns,
                    HttpContext http, IWorkloadService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.RestartAsync(workspaceId, clusterId, kind, ns ?? string.Empty, name, ct)))
            .RequirePermission(Permissions.Apps.Deploy)
            .WithName(Operations.Restart)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        resources.MapPost(Scale, async (Guid workspaceId, Guid clusterId, string kind, string name, [FromQuery(Name = NamespaceQuery)] string? ns,
                    ScaleWorkloadRequest request, HttpContext http, IWorkloadService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ScaleAsync(workspaceId, clusterId, kind, ns ?? string.Empty, name, request, ct)))
            .RequirePermission(Permissions.Apps.Deploy)
            .WithName(Operations.Scale)
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);

        // Query bound one by one (not [AsParameters]) so the names stay camelCase in OpenAPI.
        resources.MapGet(Logs, async (Guid workspaceId, Guid clusterId, string name, [FromQuery(Name = NamespaceQuery)] string? ns, string? container,
                    int? tailLines, int? sinceSeconds, bool? previous, bool? timestamps, HttpContext http, IPodLogService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ReadAsync(workspaceId, clusterId, ns ?? string.Empty, name,
                    new PodLogRequest(container, tailLines, sinceSeconds, previous ?? false, timestamps ?? false), ct)))
            .WithName(Operations.Logs)
            .Produces<ApiResponse<PodLogResponse>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status400BadRequest)
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);
    }

    /// <summary>Responses that can hold Secret values are never cached by the browser or a proxy.</summary>
    private static void NeverCache(HttpContext http) => http.Response.Headers.CacheControl = NoStore;

    private static void MapList<T>(RouteGroupBuilder resources, string slug, string operation) =>
        resources.MapGet("/" + slug, async (Guid workspaceId, Guid clusterId, [FromQuery(Name = NamespaceQuery)] string? ns, HttpContext http,
                    IClusterResourceService service, CancellationToken ct) =>
                ApiResults.FromResult(http, await service.ListAsync<T>(workspaceId, clusterId, ns, ct)))
            .WithName(operation)
            .Produces<ApiResponse<ResourceListResponse<T>>>()
            .Produces<ApiErrorResponse>(StatusCodes.Status404NotFound)
            .Produces<ApiErrorResponse>(StatusCodes.Status502BadGateway);
}
