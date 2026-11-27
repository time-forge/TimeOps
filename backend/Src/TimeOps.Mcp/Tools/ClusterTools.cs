using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Server;
using TimeOps.Application.Features.ClusterResources;
using TimeOps.Application.Features.Clusters;
using TimeOps.Contracts.ClusterResources;
using TimeOps.Domains.Entities;

namespace TimeOps.Mcp.Tools;

public sealed record McpCluster(
    Guid Id, string Name, string Status, string? StatusReason, string? KubeVersion, int NodeCount, int ApplicationCount, string Source);

public sealed record McpResourceList(string Kind, int Total, bool Truncated, IReadOnlyList<JsonElement> Items);

/// <summary>
/// Everything the cluster pages show, read-only: any namespace, any kind of the catalog, events and pod logs. Secret
/// values never come back (details carry key names only; the YAML and reveal calls are not tools).
/// </summary>
[McpServerToolType]
public static class ClusterTools
{
    public const string ListClustersName = "list_clusters";
    public const string ListClusterResourcesName = "list_cluster_resources";
    public const string GetClusterResourceName = "get_cluster_resource";
    public const string ListClusterEventsName = "list_cluster_events";
    public const string GetClusterPodLogsName = "get_cluster_pod_logs";
    public const string ClusterArgument = "cluster";
    public const string KindArgument = "kind";
    public const string NamespaceArgument = "namespace";
    public const string NameArgument = "name";
    public const string SearchArgument = "search";
    public const string ObjectArgument = "object";
    public const int MaxItems = 200;

    /// <summary>ConfigMap values in a detail are cut to this many characters, ending with <see cref="ValueCutMarker"/>.</summary>
    public const int MaxValueChars = 4096;
    public const string ValueCutMarker = "...[cut: value longer than 4096 characters]";

    public static string NamespaceRequiredMessage(string kind) =>
        $"namespace is required for {kind}; get it from {ListClusterResourcesName} (each item has meta.namespace).";

    /// <summary>
    /// Can hold a Secret's data when it was applied with kubectl. The service already strips it (ResourceSanitizer); dropped
    /// here again as a second layer.
    /// </summary>
    public const string LastAppliedAnnotation = "kubectl.kubernetes.io/last-applied-configuration";

    [McpServerTool(Name = ListClustersName, ReadOnly = true, Idempotent = true)]
    [Description("Use when the user names a cluster or asks about anything on one: lists the Kubernetes clusters of a workspace: id, name, status, Kubernetes version, nodes, number of TimeOps " +
                 "applications. Use it before the other cluster tools.")]
    public static async Task<IReadOnlyList<McpCluster>> ListClusters(McpCaller caller, IClusterService clusters,
        [Description("Workspace slug, from list_workspaces.")] string workspace, CancellationToken ct = default)
    {
        var workspaceId = await caller.RequireWorkspaceAsync(workspace, ApiTokenScopes.McpRead, ct);
        return McpCaller.Require(await clusters.ListAsync(workspaceId, ct))
            .Select(c => new McpCluster(c.Id, c.Name, ApplicationTools.Label(c.Status), c.StatusReason, c.KubeVersion, c.NodeCount,
                c.ApplicationCount, ApplicationTools.Label(c.Source)))
            .ToList();
    }

    [McpServerTool(Name = ListClusterResourcesName, ReadOnly = true, Idempotent = true)]
    [Description("Use when the question is about anything on a cluster, deployed by TimeOps or not (system pods, things installed by hand or by other " +
                 "tools), or when you do not know which application something belongs to. Lists one kind (pods, deployments, " +
                 "statefulsets, daemonsets, jobs, services, ingresses, configmaps, secrets, pvcs, events, nodes, namespaces) in one " +
                 "namespace or all, at most 200 items, read now. Secrets show key names only.")]
    public static async Task<McpResourceList> ListClusterResources(
        McpCaller caller, IClusterService clusters, IClusterResourceService resources,
        [Description("Workspace slug, from list_workspaces.")] string workspace,
        [Description("Cluster name or id, from list_clusters.")] string cluster,
        [Description("Kind: pods, deployments, statefulsets, daemonsets, jobs, services, ingresses, configmaps, secrets, pvcs, events, nodes, namespaces.")]
        string kind,
        [Description("Only this namespace; empty for all.")] string? @namespace = null,
        [Description("Only items whose name or namespace contains this text.")] string? search = null,
        CancellationToken ct = default)
    {
        var (workspaceId, clusterId) = await ResolveAsync(caller, clusters, workspace, cluster, ApiTokenScopes.McpRead, ct);
        var slug = ClusterKinds.Normalize(kind);
        var (items, truncated) = await ClusterKinds.ListAsync(resources, workspaceId, clusterId, slug, Blank(@namespace), ct);
        var matching = string.IsNullOrWhiteSpace(search) ? items : items.Where(i => Matches(i, search.Trim())).ToList();
        return new McpResourceList(slug, matching.Count, truncated || matching.Count > MaxItems, matching.Take(MaxItems).ToList());
    }

    [McpServerTool(Name = GetClusterResourceName, ReadOnly = true, Idempotent = true)]
    [Description("Use when you need one object's details (from list_cluster_resources):  labels, annotations, owner, the TimeOps application that deployed it (if " +
                 "any) and its recent events; for a Secret the key names and sizes only, for a ConfigMap its values.")]
    public static async Task<JsonElement> GetClusterResource(
        McpCaller caller, IClusterService clusters, IClusterResourceService resources,
        [Description("Workspace slug, from list_workspaces.")] string workspace,
        [Description("Cluster name or id, from list_clusters.")] string cluster,
        [Description("Kind, as in list_cluster_resources.")] string kind,
        [Description("Object name.")] string name,
        [Description("Namespace; empty for nodes and namespaces.")] string? @namespace = null,
        CancellationToken ct = default)
    {
        var (workspaceId, clusterId) = await ResolveAsync(caller, clusters, workspace, cluster, ApiTokenScopes.McpRead, ct);
        var slug = ClusterKinds.Normalize(kind);
        var ns = Blank(@namespace);
        if (ns is null && ClusterKinds.IsNamespaced(slug)) throw new ModelContextProtocol.McpException(NamespaceRequiredMessage(slug));
        var detail = McpCaller.Require(await resources.GetDetailAsync(workspaceId, clusterId, slug, ns, name?.Trim() ?? "", ct));
        var safe = detail with
        {
            Annotations = detail.Annotations.Where(a => a.Key != LastAppliedAnnotation).ToDictionary(),
            ConfigMap = detail.ConfigMap is null ? null : new ConfigMapDetail(detail.ConfigMap.Values
                .Select(v => v.Value is { Length: > MaxValueChars } text ? v with { Value = text[..MaxValueChars] + ValueCutMarker } : v).ToList()),
        };
        return JsonSerializer.SerializeToElement(safe, ClusterKinds.Json);
    }

    [McpServerTool(Name = ListClusterEventsName, ReadOnly = true, Idempotent = true)]
    [Description("Use when something does not run (a failing pod, an application that is not healthy; take the namespace " +
                 "from get_application_status or list_cluster_resources): Kubernetes events, newest first (at most 200). Warnings " +
                 "such as BackOff, ImagePullBackOff, FailedScheduling or OOMKilled usually explain why. object filters by name only.")]
    public static async Task<McpResourceList> ListClusterEvents(
        McpCaller caller, IClusterService clusters, IClusterResourceService resources,
        [Description("Workspace slug, from list_workspaces.")] string workspace,
        [Description("Cluster name or id, from list_clusters.")] string cluster,
        [Description("Only this namespace; empty for all.")] string? @namespace = null,
        [Description("Only events about the object with this name (a pod, deployment…).")] string? @object = null,
        CancellationToken ct = default)
    {
        var (workspaceId, clusterId) = await ResolveAsync(caller, clusters, workspace, cluster, ApiTokenScopes.McpRead, ct);
        var list = McpCaller.Require(await resources.ListAsync<EventSummary>(workspaceId, clusterId, Blank(@namespace), ct));
        var events = list.Items
            .Where(e => string.IsNullOrWhiteSpace(@object) || string.Equals(e.ObjectName, @object.Trim(), StringComparison.Ordinal))
            .OrderByDescending(e => e.LastSeenAt ?? e.Meta.CreatedAt)
            .ToList();
        return new McpResourceList(ClusterKinds.Events, events.Count, list.Truncated || events.Count > MaxItems,
            events.Take(MaxItems).Select(e => JsonSerializer.SerializeToElement(e, ClusterKinds.Json)).ToList());
    }

    [McpServerTool(Name = GetClusterPodLogsName, ReadOnly = true, Idempotent = true)]
    [Description("Use when reading the log of any pod on a cluster (from list_cluster_resources kind pods), deployed by TimeOps or not. Reads the " +
                 "last lines of one container's log. For a crash-looping container, previous=true shows the run that crashed. " +
                 "Log output may hold personal data: read only what the user asked for.")]
    public static async Task<string> GetClusterPodLogs(
        McpCaller caller, IClusterService clusters, IPodLogService logs,
        [Description("Workspace slug, from list_workspaces.")] string workspace,
        [Description("Cluster name or id, from list_clusters.")] string cluster,
        [Description("The pod's namespace.")] string @namespace,
        [Description("Kubernetes pod name.")] string pod,
        [Description("Container name; required when the pod has several.")] string? container = null,
        [Description("Lines from the end, 1–1000 (default 200).")] int tailLines = ApplicationPodTools.DefaultTailLines,
        [Description("Only lines from the last N minutes, 1–43200.")] int? sinceMinutes = null,
        [Description("true: the previous run of the container (after a crash or restart).")] bool previous = false,
        CancellationToken ct = default)
    {
        var (workspaceId, clusterId) = await ResolveAsync(caller, clusters, workspace, cluster, ApiTokenScopes.McpLogs, ct);
        ApplicationPodTools.CheckLimits(tailLines, sinceMinutes);
        if (string.IsNullOrWhiteSpace(@namespace)) throw new ModelContextProtocol.McpException(NamespaceRequiredMessage(ClusterKinds.Pods));
        var text = McpCaller.Require(await logs.ReadAsync(workspaceId, clusterId, @namespace?.Trim() ?? "", pod?.Trim() ?? "",
            new PodLogRequest(string.IsNullOrWhiteSpace(container) ? null : container.Trim(), tailLines, sinceMinutes * 60, previous,
                Timestamps: true), ct)).Text;
        return ApplicationPodTools.KeepEnd(text);
    }

    private static async Task<(Guid WorkspaceId, Guid ClusterId)> ResolveAsync(McpCaller caller, IClusterService clusters, string workspace,
        string cluster, string scope, CancellationToken ct)
    {
        var workspaceId = await caller.RequireWorkspaceAsync(workspace, scope, ct);
        return (workspaceId, (await ClusterLookup.FindAsync(clusters, workspaceId, cluster, ct)).Id);
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Every list item has <c>meta.name</c> / <c>meta.namespace</c> (<see cref="ResourceMeta"/>).</summary>
    private static bool Matches(JsonElement item, string search) =>
        item.TryGetProperty("meta", out var meta)
        && (Contains(meta, "name", search) || Contains(meta, "namespace", search));

    private static bool Contains(JsonElement meta, string property, string search) =>
        meta.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
        && value.GetString()!.Contains(search, StringComparison.OrdinalIgnoreCase);
}
