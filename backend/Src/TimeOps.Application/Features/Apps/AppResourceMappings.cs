using System.Globalization;
using System.Text.Json.Nodes;
using TimeOps.Application.Features.ClusterResources;
using TimeOps.Contracts.Apps;
using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Resources;
using TimeOps.Kubernetes.Tree;
using F = TimeOps.Kubernetes.Tree.TreeFields;

namespace TimeOps.Application.Features.Apps;

/// <summary>An application's tree (engine) → response: identity, health and the few display fields the graph shows.</summary>
public static class AppResourceMappings
{
    private const char Slash = '/';
    private const string NodePortSeparator = ":";
    private const string DefaultProtocol = "TCP";

    public static AppResourceTreeResponse ToResponse(this ResourceTree tree) =>
        new(tree.Health.ToContract(), [.. tree.Nodes.Select(ToResponse)], tree.Truncated);

    public static AppHealth ToContract(this TreeHealth health) => health switch
    {
        TreeHealth.Healthy => AppHealth.Healthy,
        TreeHealth.Suspended => AppHealth.Suspended,
        TreeHealth.Progressing => AppHealth.Progressing,
        TreeHealth.Unknown => AppHealth.Unknown,
        TreeHealth.Missing => AppHealth.Missing,
        TreeHealth.Degraded => AppHealth.Degraded,
        _ => throw new ArgumentOutOfRangeException(nameof(health), health, null),
    };

    private static AppResourceNodeResponse ToResponse(TreeNode node)
    {
        var catalog = ResourceKinds.Find(node.ApiVersion, node.Kind);
        var live = node.Live;
        var isPod = catalog == ResourceKinds.Pod;
        var isService = catalog == ResourceKinds.Service;
        var hasRevision = catalog == ResourceKinds.Deployment || catalog == ResourceKinds.ReplicaSet;
        return new AppResourceNodeResponse(node.Uid, node.ApiVersion, node.Kind, node.Namespace, node.Name, node.ParentUids, node.Managed,
            catalog?.Slug, node.Health.ToContract(), node.HealthMessage, node.CreatedAt,
            live is null ? null : Ready(catalog, live),
            live is not null && isPod ? ResourceSummaries.PodStatus(live) : null,
            live is not null && isPod ? Restarts(live) : null,
            hasRevision ? (string?)live?[Manifest.MetadataField]?[Manifest.AnnotationsField]?[F.RevisionAnnotation] : null,
            live is null ? [] : Images(isPod, live),
            isService ? (string?)live?[F.Spec]?[F.Type] : null,
            live is not null && isService ? Ports(live) : [],
            live is not null && isPod ? ContainerNames(live, F.Containers) : [],
            live is not null && isPod ? ContainerNames(live, F.InitContainers) : []);
    }

    private static string? Ready(ResourceKind? catalog, JsonObject live)
    {
        var spec = live[F.Spec];
        var status = live[F.Status];
        if (catalog == ResourceKinds.Pod)
            return $"{Items(status?[F.ContainerStatuses]).Count(c => c?[F.Ready] is JsonValue v && v.TryGetValue<bool>(out var r) && r)}"
                   + $"{Slash}{Items(spec?[F.Containers]).Count()}";
        if (catalog == ResourceKinds.Deployment || catalog == ResourceKinds.ReplicaSet || catalog == ResourceKinds.StatefulSet)
            return $"{Int(status?[F.ReadyReplicas]) ?? 0}{Slash}{Int(spec?[F.Replicas]) ?? 1}";
        if (catalog == ResourceKinds.DaemonSet)
            return $"{Int(status?[F.NumberReady]) ?? 0}{Slash}{Int(status?[F.DesiredNumberScheduled]) ?? 0}";
        return null;
    }

    private static int Restarts(JsonObject pod) => Items(pod[F.Status]?[F.ContainerStatuses]).Sum(c => Int(c?[F.RestartCount]) ?? 0);

    private static IReadOnlyList<string> ContainerNames(JsonObject pod, string list) =>
        [.. Items(pod[F.Spec]?[list]).Select(c => (string?)c?[Manifest.NameField]).OfType<string>()];

    private static IReadOnlyList<string> Images(bool isPod, JsonObject live)
    {
        var podSpec = isPod ? live[F.Spec] : live[F.Spec]?[F.Template]?[F.Spec];
        return [.. Items(podSpec?[F.Containers]).Select(c => (string?)c?[F.Image]).OfType<string>().Distinct(StringComparer.Ordinal)];
    }

    /// <summary><c>80/TCP</c>, or <c>80:30080/TCP</c> with a node port (like <c>kubectl get svc</c>).</summary>
    private static IReadOnlyList<string> Ports(JsonObject service) =>
    [
        .. Items(service[F.Spec]?[F.Ports]).Where(p => Int(p?[F.Port]) is not null).Select(p =>
            Int(p?[F.Port])!.Value.ToString(CultureInfo.InvariantCulture)
            + (Int(p?[F.NodePort]) is { } node ? NodePortSeparator + node.ToString(CultureInfo.InvariantCulture) : string.Empty)
            + Slash + ((string?)p?[F.Protocol] ?? DefaultProtocol)),
    ];

    private static IEnumerable<JsonNode?> Items(JsonNode? array) => array as JsonArray ?? [];

    private static int? Int(JsonNode? node) => node is JsonValue value && value.TryGetValue<int>(out var n) ? n : null;
}
