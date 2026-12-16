using System.Net;
using System.Text.Json.Nodes;
using FluentResults;
using FluentValidation;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.ClusterResources;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Application.Services;
using TimeOps.Contracts.ClusterResources;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Kubernetes.Connection;
using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Resources;

namespace TimeOps.Infra.Services.ClusterResources;

public sealed class ClusterResourceService(
    IClusterRepository clusters,
    IClusterConnector connector,
    IAppRepository apps,
    ISecretProtector secrets,
    IAuditService audit,
    IWorkspaceAccessService access,
    IValidator<ReplaceResourceRequest> replaceValidator) : IClusterResourceService
{
    private const string NodeNameField = "nodeName";
    private const string SpecField = "spec";
    private const string UidField = "uid";
    private const string LabelsField = "labels";
    private const string TypeField = "type";
    private const string OwnerReferencesField = "ownerReferences";
    private const string KindField = "kind";
    private const string EventSelectorPrefix = "involvedObject.uid=";
    /// <summary>Most events a detail shows (newest first).</summary>
    public const int DetailEventCap = 100;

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

    public async Task<Result<ResourceDetailResponse>> GetDetailAsync(Guid workspaceId, Guid clusterId, string kind, string? ns, string name,
        CancellationToken ct)
    {
        var target = Target(kind, ns);
        if (target.IsFailed) return target.ToResult();
        var (resource, scope) = target.Value;
        return await ClusterApiCalls.RunAsync<ResourceDetailResponse>(clusters, connector, workspaceId, clusterId, async (session, _) =>
        {
            var live = await session.Rest.GetAsync(ResourceKinds.ObjectPath(resource, scope, name), ct);
            if (live is null) return ClusterResourceErrors.NotFound(resource.Kind, scope, name);
            var sanitized = ResourceSanitizer.Sanitize(resource, live);
            var body = sanitized.Body;
            var metadata = body[Manifest.MetadataField] as JsonObject ?? [];
            var meta = ResourceSummaries.Meta(body);
            var app = meta.AppId is { } appId ? await apps.FindAsync(workspaceId, appId, ct) : null;
            var owner = (metadata[OwnerReferencesField] as JsonArray)?.FirstOrDefault();

            // The object's own events: same namespace (all namespaces for cluster-scoped objects), by uid.
            var events = new List<EventSummary>();
            if (!string.IsNullOrEmpty(meta.Uid))
            {
                var (items, _) = await session.Rest.ListAsync(ResourceKinds.CollectionPath(ResourceKinds.Event, scope), DetailEventCap, ct,
                    EventSelectorPrefix + meta.Uid);
                var map = ResourceSummaries.For<EventSummary>();
                events.AddRange(items.Select(e => map.Map(ResourceSanitizer.Sanitize(ResourceKinds.Event, e), ResourceExtras.None))
                    .OrderByDescending(e => e.LastSeenAt));
            }

            SecretDetail? secret = null;
            if (resource == ResourceKinds.Secret)
            {
                var yaml = app is { SourceType: AppSourceType.Yaml } ? secrets.Reveal(workspaceId, app.YamlCiphertext, null).Yaml : null;
                secret = new SecretDetail((string?)body[TypeField],
                    (sanitized.SecretKeys ?? []).Select(k => new SecretKeySummary(k.Name, k.Bytes)).ToList(),
                    app is null || scope is null ? [] : SecretStoreKeys.Find(app, yaml, scope, name));
            }

            var configMap = resource == ResourceKinds.ConfigMap ? new ConfigMapDetail(ClusterConfigMapValues.Of(body)) : null;

            return new ResourceDetailResponse(meta, (string?)metadata[ResourceSanitizer.ResourceVersionField] ?? "",
                Strings(metadata[LabelsField]), Strings(metadata[Manifest.AnnotationsField]),
                (string?)owner?[KindField], (string?)owner?[Manifest.NameField], app?.Name, events, secret, configMap);
        }, ct);
    }

    public async Task<Result<ResourceYamlResponse>> GetYamlAsync(Guid workspaceId, Guid clusterId, string kind, string? ns, string name, CancellationToken ct)
    {
        var target = Target(kind, ns);
        if (target.IsFailed) return target.ToResult();
        var (resource, scope) = target.Value;
        if (resource == ResourceKinds.Secret
            && await access.RequireAsync(workspaceId, Permissions.Secrets.Reveal, ct) is { IsFailed: true } denied) return denied;
        return await ClusterApiCalls.RunAsync<ResourceYamlResponse>(clusters, connector, workspaceId, clusterId, async (session, _) =>
        {
            var live = await session.Rest.GetAsync(ResourceKinds.ObjectPath(resource, scope, name), ct);
            if (live is null) return ClusterResourceErrors.NotFound(resource.Kind, scope, name);
            if (resource == ResourceKinds.Secret)
            {
                // The editor gets the real data: recorded before it is returned.
                await audit.RecordAsync(ResourceAudit.Entry(workspaceId, clusterId, resource, scope, name, AuditActions.SecretReveal,
                    new Dictionary<string, object?>
                    {
                        [ResourceAudit.ViaDetail] = ResourceAudit.ViaYaml,
                        [ResourceAudit.KeysDetail] = SecretData.Decode(live).Select(v => v.Name).ToList(),
                    }), ct);
            }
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
        if (resource == ResourceKinds.Secret)
        {
            // The answer holds the values too, like the "data" endpoint.
            foreach (var permission in (string[])[Permissions.Secrets.Edit, Permissions.Secrets.Reveal])
                if (await access.RequireAsync(workspaceId, permission, ct) is { IsFailed: true } denied) return denied;
        }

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
                await audit.RecordAsync(ResourceAudit.Entry(workspaceId, clusterId, resource, scope, name, AuditActions.ResourceUpdate,
                    new Dictionary<string, object?> { [ResourceAudit.UidDetail] = (string?)live[Manifest.MetadataField]?[UidField] }), ct);
                return await YamlResponseAsync(workspaceId, resource, replaced, ct);
            }
            catch (KubeApiException error) when (error.Status == HttpStatusCode.Conflict)
            {
                return ClusterResourceErrors.Conflict(resource.Kind, name);
            }
        }, ct);
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid clusterId, string kind, string? ns, string name, string? uid,
        CancellationToken ct)
    {
        var target = Target(kind, ns);
        if (target.IsFailed) return target.ToResult();
        var (resource, scope) = target.Value;
        if (!resource.Allows(ResourceActions.Delete)) return ClusterResourceErrors.ReadOnly(resource.Kind);

        return await ClusterApiCalls.RunAsync(clusters, connector, workspaceId, clusterId, async (session, _) =>
        {
            try
            {
                if (!await session.Rest.DeleteAsync(ResourceKinds.ObjectPath(resource, scope, name), uid, ct))
                    return ClusterResourceErrors.NotFound(resource.Kind, scope, name);
            }
            catch (KubeApiException error) when (error.Status == HttpStatusCode.Conflict && !string.IsNullOrEmpty(uid))
            {
                // The uid precondition failed: the name now belongs to a newer object, which stays.
                return ClusterResourceErrors.Recreated(resource.Kind, name);
            }
            await audit.RecordAsync(ResourceAudit.Entry(workspaceId, clusterId, resource, scope, name, AuditActions.ResourceDelete,
                string.IsNullOrEmpty(uid) ? null : new Dictionary<string, object?> { [ResourceAudit.UidDetail] = uid }), ct);
            return Result.Ok();
        }, ct);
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
        var editor = ResourceSanitizer.ForEditor(kind, live, revealSecretData: kind == ResourceKinds.Secret);
        return new ResourceYamlResponse(YamlWriter.Write(editor), version, !kind.Allows(ResourceActions.Edit), appId, appName);
    }

    /// <summary>A labels / annotations map as strings (non-string values written as JSON).</summary>
    private static Dictionary<string, string> Strings(JsonNode? node) =>
        (node as JsonObject ?? []).ToDictionary(p => p.Key,
            p => p.Value is JsonValue v && v.TryGetValue<string>(out var text) ? text : p.Value?.ToJsonString() ?? "", StringComparer.Ordinal);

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
