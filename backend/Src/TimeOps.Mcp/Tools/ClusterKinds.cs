using System.Text.Json;
using System.Text.Json.Serialization;
using ModelContextProtocol;
using TimeOps.Application.Features.ClusterResources;
using TimeOps.Contracts.ClusterResources;

namespace TimeOps.Mcp.Tools;

/// <summary>
/// The kinds the cluster tools read: the slugs of the cluster pages' catalog (<c>TimeOps.Kubernetes.Resources.ResourceKinds</c>,
/// which this project may not reference; <c>McpClusterToolTests.ListResources_EveryKind_IsAccepted</c> keeps them in step).
/// </summary>
public static class ClusterKinds
{
    public const string Nodes = "nodes";
    public const string Namespaces = "namespaces";
    public const string Events = "events";
    public const string Deployments = "deployments";
    public const string Pods = "pods";
    public const string StatefulSets = "statefulsets";
    public const string DaemonSets = "daemonsets";
    public const string Jobs = "jobs";
    public const string Services = "services";
    public const string Ingresses = "ingresses";
    public const string ConfigMaps = "configmaps";
    public const string Secrets = "secrets";
    public const string Pvcs = "pvcs";

    public static IReadOnlyList<string> All { get; } =
        [Pods, Deployments, StatefulSets, DaemonSets, Jobs, Services, Ingresses, ConfigMaps, Secrets, Pvcs, Events, Nodes, Namespaces];

    /// <summary>Items as the Api's JSON writes them (camelCase, enums snake_case lower).</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    public static string UnknownKindMessage(string kind) => $"Unknown kind '{kind}'. Kinds: {string.Join(", ", All)}.";

    /// <summary>Agents often send a singular, a Kubernetes kind or a kubectl short name.</summary>
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["svc"] = Services, ["ing"] = Ingresses, ["cm"] = ConfigMaps, ["ns"] = Namespaces, ["no"] = Nodes, ["deploy"] = Deployments,
        ["sts"] = StatefulSets, ["ds"] = DaemonSets, ["ev"] = Events, ["po"] = Pods, ["pvc"] = Pvcs,
        ["persistentvolumeclaim"] = Pvcs, ["persistentvolumeclaims"] = Pvcs, ["ingress"] = Ingresses,
    };

    /// <summary>The catalog slug for <paramref name="kind"/> (any case, singular, Kubernetes kind or short name).</summary>
    public static string Normalize(string? kind)
    {
        var key = kind?.Trim().ToLowerInvariant() ?? "";
        if (All.Contains(key)) return key;
        if (Aliases.TryGetValue(key, out var alias)) return alias;
        if (All.Contains(key + "s")) return key + "s";
        throw new McpException(UnknownKindMessage(kind ?? ""));
    }

    /// <summary>Every kind but nodes and namespaces lives in a namespace.</summary>
    public static bool IsNamespaced(string slug) => slug is not (Nodes or Namespaces);

    /// <summary>One kind's whole list (one namespace or all), as JSON elements plus the service's truncation flag.</summary>
    public static async Task<(IReadOnlyList<JsonElement> Items, bool Truncated)> ListAsync(IClusterResourceService resources, Guid workspaceId,
        Guid clusterId, string kind, string? ns, CancellationToken ct) => kind switch
    {
        Nodes => Elements(await resources.ListAsync<NodeSummary>(workspaceId, clusterId, ns, ct)),
        Namespaces => Elements(await resources.ListAsync<NamespaceSummary>(workspaceId, clusterId, ns, ct)),
        Events => Elements(await resources.ListAsync<EventSummary>(workspaceId, clusterId, ns, ct), NewestFirst),
        Deployments => Elements(await resources.ListAsync<DeploymentSummary>(workspaceId, clusterId, ns, ct)),
        Pods => Elements(await resources.ListAsync<PodSummary>(workspaceId, clusterId, ns, ct)),
        StatefulSets => Elements(await resources.ListAsync<StatefulSetSummary>(workspaceId, clusterId, ns, ct)),
        DaemonSets => Elements(await resources.ListAsync<DaemonSetSummary>(workspaceId, clusterId, ns, ct)),
        Jobs => Elements(await resources.ListAsync<JobSummary>(workspaceId, clusterId, ns, ct)),
        Services => Elements(await resources.ListAsync<ServiceSummary>(workspaceId, clusterId, ns, ct)),
        Ingresses => Elements(await resources.ListAsync<IngressSummary>(workspaceId, clusterId, ns, ct)),
        ConfigMaps => Elements(await resources.ListAsync<ConfigMapSummary>(workspaceId, clusterId, ns, ct), KeysOnly),
        Secrets => Elements(await resources.ListAsync<SecretSummary>(workspaceId, clusterId, ns, ct)),
        Pvcs => Elements(await resources.ListAsync<PvcSummary>(workspaceId, clusterId, ns, ct)),
        _ => throw new McpException(UnknownKindMessage(kind)),
    };

    private static (IReadOnlyList<JsonElement>, bool) Elements<T>(FluentResults.Result<ResourceListResponse<T>> result,
        Func<IEnumerable<T>, IEnumerable<object>>? shape = null)
    {
        var list = McpCaller.Require(result);
        var items = shape is null ? list.Items.Cast<object>() : shape(list.Items);
        return (items.Select(i => JsonSerializer.SerializeToElement(i, i.GetType(), Json)).ToList(), list.Truncated);
    }

    /// <summary>A ConfigMap in a list: key names and sizes (values can be megabytes; get_cluster_resource shows them, cut).</summary>
    public sealed record ConfigMapKeys(ResourceMeta Meta, IReadOnlyList<SecretKeySummary> Keys, IReadOnlyList<string> BinaryKeys);

    private static IEnumerable<object> KeysOnly(IEnumerable<ConfigMapSummary> maps) =>
        maps.Select(m => new ConfigMapKeys(m.Meta,
            m.Data.Select(d => new SecretKeySummary(d.Key, System.Text.Encoding.UTF8.GetByteCount(d.Value))).ToList(), m.BinaryKeys));

    private static IEnumerable<object> NewestFirst(IEnumerable<EventSummary> events) =>
        events.OrderByDescending(e => e.LastSeenAt ?? e.Meta.CreatedAt);
}
