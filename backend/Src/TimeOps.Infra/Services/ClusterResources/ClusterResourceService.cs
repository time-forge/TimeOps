using System.Net;
using System.Text.Json.Nodes;
using FluentResults;
using FluentValidation;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.ClusterResources;
using TimeOps.Contracts.ClusterResources;
using TimeOps.Domains.Repositories;
using TimeOps.Kubernetes.Connection;
using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Resources;

namespace TimeOps.Infra.Services.ClusterResources;

public sealed class ClusterResourceService(
    IClusterRepository clusters,
    IClusterConnector connector,
    IAppRepository apps,
    IValidator<ReplaceResourceRequest> replaceValidator) : IClusterResourceService
{
    private const string NodeNameField = "nodeName";
    private const string SpecField = "spec";

    public Task<Result<ResourceListResponse<TSummary>>> ListAsync<TSummary>(Guid workspaceId, Guid clusterId, string? ns, CancellationToken ct)
    {
        var map = ResourceSummaries.For<TSummary>();
        var scope = map.Kind.Namespaced && !string.IsNullOrWhiteSpace(ns) ? ns.Trim() : null;
        return ClusterApiCalls.RunAsync<ResourceListResponse<TSummary>>(clusters, connector, workspaceId, clusterId, async (session, _) =>
        {
            var (items, truncated) = await session.Rest.ListAsync(ResourceKinds.CollectionPath(map.Kind, scope), ResourceKinds.ListCap, ct);
            var extras = await ExtrasAsync(session.Rest, map.Needs, scope, ct);
            var metrics = map.Needs.HasFlag(ResourceExtrasNeeded.PodUsage) ? extras.PodUsage is not null
                : map.Needs.HasFlag(ResourceExtrasNeeded.NodeUsage) && extras.NodeUsage is not null;
            var summaries = items.Select(item => map.Map(ResourceSanitizer.Sanitize(map.Kind, item), extras)).ToList();
            return new ResourceListResponse<TSummary>(summaries, truncated, metrics);
        }, ct);
    }

    public async Task<Result<ResourceYamlResponse>> GetYamlAsync(Guid workspaceId, Guid clusterId, string kind, string? ns, string name, CancellationToken ct)
    {
        var target = Target(kind, ns);
        if (target.IsFailed) return target.ToResult();
        var (resource, scope) = target.Value;
        return await ClusterApiCalls.RunAsync<ResourceYamlResponse>(clusters, connector, workspaceId, clusterId, async (session, _) =>
        {
            var live = await session.Rest.GetAsync(ResourceKinds.ObjectPath(resource, scope, name), ct);
            if (live is null) return ClusterResourceErrors.NotFound(resource.Kind, scope, name);
            return await YamlResponseAsync(workspaceId, resource, live, ct);
        }, ct);
    }

    public async Task<Result<ResourceYamlResponse>> ReplaceAsync(Guid workspaceId, Guid clusterId, string kind, string? ns, string name,
        ReplaceResourceRequest request, CancellationToken ct)
    {
        var validation = await replaceValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var target = Target(kind, ns);
        if (target.IsFailed) return target.ToResult();
        var (resource, scope) = target.Value;
        if (!resource.Allows(ResourceActions.Edit)) return ClusterResourceErrors.ReadOnly(resource.Kind);

        return await ClusterApiCalls.RunAsync<ResourceYamlResponse>(clusters, connector, workspaceId, clusterId, async (session, _) =>
        {
            var path = ResourceKinds.ObjectPath(resource, scope, name);
            var live = await session.Rest.GetAsync(path, ct);
            if (live is null) return ClusterResourceErrors.NotFound(resource.Kind, scope, name);
            JsonObject body;
            try
            {
                body = ResourceEdit.Prepare(resource, scope, name, request.Yaml, request.ResourceVersion, live);
            }
            catch (ResourceEditException error)
            {
                return ClusterResourceErrors.Invalid(error.Message);
            }
            try
            {
                var replaced = await session.Rest.ReplaceAsync(path, body, ct);
                return await YamlResponseAsync(workspaceId, resource, replaced, ct);
            }
            catch (KubeApiException error) when (error.Status == HttpStatusCode.Conflict)
            {
                return ClusterResourceErrors.Conflict(resource.Kind, name);
            }
        }, ct);
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid clusterId, string kind, string? ns, string name, CancellationToken ct)
    {
        var target = Target(kind, ns);
        if (target.IsFailed) return target.ToResult();
        var (resource, scope) = target.Value;
        if (!resource.Allows(ResourceActions.Delete)) return ClusterResourceErrors.ReadOnly(resource.Kind);

        return await ClusterApiCalls.RunAsync(clusters, connector, workspaceId, clusterId, async (session, _) =>
            await session.Rest.DeleteAsync(ResourceKinds.ObjectPath(resource, scope, name), ct)
                ? Result.Ok()
                : ClusterResourceErrors.NotFound(resource.Kind, scope, name), ct);
    }

    /// <summary>The catalog kind and the namespace to use (required for namespaced kinds, ignored otherwise).</summary>
    internal static Result<(ResourceKind Kind, string? Namespace)> Target(string kind, string? ns)
    {
        var resource = ResourceKinds.Find(kind);
        if (resource is null) return ClusterResourceErrors.KindUnknown(kind);
        if (!resource.Namespaced) return (resource, (string?)null);
        if (string.IsNullOrWhiteSpace(ns)) return ClusterResourceErrors.NamespaceRequired(resource.Kind);
        return (resource, ns.Trim());
    }

    private async Task<ResourceYamlResponse> YamlResponseAsync(Guid workspaceId, ResourceKind kind, JsonObject live, CancellationToken ct)
    {
        var appId = ResourceSummaries.AppId(live);
        var appName = appId is { } id ? (await apps.FindAsync(workspaceId, id, ct))?.Name : null;
        var version = (string?)live[Manifest.MetadataField]?[ResourceSanitizer.ResourceVersionField] ?? "";
        return new ResourceYamlResponse(YamlWriter.Write(ResourceSanitizer.ForEditor(kind, live)), version, !kind.Allows(ResourceActions.Edit),
            appId, appName);
    }

    private static async Task<ResourceExtras> ExtrasAsync(KubeRest rest, ResourceExtrasNeeded needs, string? ns, CancellationToken ct)
    {
        if (needs == ResourceExtrasNeeded.None) return ResourceExtras.None;
        var podUsage = needs.HasFlag(ResourceExtrasNeeded.PodUsage) ? await ResourceMetrics.PodsAsync(rest, ns, ct) : null;
        var nodeUsage = needs.HasFlag(ResourceExtrasNeeded.NodeUsage) ? await ResourceMetrics.NodesAsync(rest, ct) : null;
        Dictionary<string, int>? perNode = null;
        if (needs.HasFlag(ResourceExtrasNeeded.PodsPerNode))
        {
            var (pods, _) = await rest.ListAsync(ResourceKinds.CollectionPath(ResourceKinds.Pod, null), ResourceKinds.ListCap, ct);
            perNode = pods.Select(p => (string?)p[SpecField]?[NodeNameField]).OfType<string>()
                .GroupBy(n => n, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        }
        return new ResourceExtras(podUsage, nodeUsage, perNode);
    }
}
