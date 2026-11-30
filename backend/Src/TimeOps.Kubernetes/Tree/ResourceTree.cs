using System.Globalization;
using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Apply;
using TimeOps.Kubernetes.Connection;
using TimeOps.Kubernetes.Discovery;
using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Resources;

namespace TimeOps.Kubernetes.Tree;

/// <summary>
/// One object of an application's tree. <see cref="Managed"/> = in the application's inventory (applied by TimeOps);
/// otherwise a child found through <c>ownerReferences</c>. <see cref="Live"/> is sanitized (no managed fields, no Secret
/// data); null for a missing object or a kind the cluster does not serve.
/// </summary>
public sealed record TreeNode(
    string? Uid,
    string ApiVersion,
    string Kind,
    string? Namespace,
    string Name,
    IReadOnlyList<string> ParentUids,
    bool Managed,
    TreeHealth Health,
    string? HealthMessage,
    DateTime? CreatedAt,
    JsonObject? Live);

/// <summary>An application's live tree: its objects, their children, and the application's health (worst managed node).</summary>
public sealed record ResourceTree(IReadOnlyList<TreeNode> Nodes, TreeHealth Health, bool Truncated);

/// <summary>
/// Reads an application's tree live: every inventory item (GET), then the children of those objects, listed per namespace
/// and matched by owner uid (Deployment → ReplicaSet → Pod; StatefulSet / DaemonSet / Job → Pod; CronJob → Job → Pod;
/// Service → EndpointSlice). Objects of a custom kind (an operator's, e.g. a CloudNativePG Cluster) also get what the
/// operator creates for them: Pods, Services, PersistentVolumeClaims, Secrets, ConfigMaps and Jobs they own. Those lists
/// are read only in namespaces holding a custom object, so a tree of built-in kinds reads exactly what it did before.
/// Read only; nothing is cached.
/// </summary>
public static class ResourceTreeBuilder
{
    /// <summary>Most items one child list reads per namespace; beyond it the tree says it was truncated.</summary>
    public const int ChildListCap = 2000;

    public const string NotFound = "not found in the cluster";
    public const string KindNotServed = "the cluster does not serve this kind";

    private const string CronJob = "CronJob";

    /// <summary>Owner kind standing for "any custom kind" in <see cref="Children"/>.</summary>
    private const string AnyCustomKind = "*";

    /// <summary>API groups Kubernetes itself serves besides the core group and <c>*.k8s.io</c>.</summary>
    private static readonly HashSet<string> BuiltInGroups = new(StringComparer.Ordinal) { "apps", "batch", "policy", "autoscaling" };
    private const string K8sGroupSuffix = ".k8s.io";
    private const char Slash = '/';
    private const string EndpointSliceApiVersion = "discovery.k8s.io/v1";
    private const string EndpointSlice = "EndpointSlice";
    private static readonly ResourceRef EndpointSlices = new("discovery.k8s.io", "v1", "endpointslices", true);

    /// <summary>A kind whose children are listed: where they live and which parent kinds own them.</summary>
    private sealed record ChildKind(string ApiVersion, string Kind, ResourceRef Resource, string[] OwnerKinds)
    {
        public ChildKind(ResourceKind kind, string[] ownerKinds) : this(kind.ApiVersion, kind.Kind, kind.Ref, ownerKinds)
        {
        }
    }

    // Order matters: a pass sees the uids added by the passes before it (ReplicaSets and Jobs before their Pods, Services
    // before their EndpointSlices). AnyCustomKind rows serve operators: their objects own what the operator creates.
    private static readonly ChildKind[] Children =
    [
        // Operators that run their pods through workloads (Percona: PerconaServerMongoDB → StatefulSet → Pod). Listed
        // first: the rows below look for children of what these find.
        new(ResourceKinds.StatefulSet, [AnyCustomKind]),
        new(ResourceKinds.Deployment, [AnyCustomKind]),
        new(ResourceKinds.ReplicaSet, [ResourceKinds.Deployment.Kind]),
        new(ResourceKinds.Job, [CronJob, AnyCustomKind]),
        new(ResourceKinds.Pod,
            [ResourceKinds.ReplicaSet.Kind, ResourceKinds.StatefulSet.Kind, ResourceKinds.DaemonSet.Kind, ResourceKinds.Job.Kind, AnyCustomKind]),
        new(ResourceKinds.Service, [AnyCustomKind]),
        new(ResourceKinds.Pvc, [AnyCustomKind]),
        new(ResourceKinds.Secret, [AnyCustomKind]),
        new(ResourceKinds.ConfigMap, [AnyCustomKind]),
        new(EndpointSliceApiVersion, EndpointSlice, EndpointSlices, [ResourceKinds.Service.Kind]),
    ];

    public static async Task<ResourceTree> BuildAsync(IClusterSession session, IReadOnlyList<InventoryItem> inventory, string appNamespace,
        CancellationToken ct)
    {
        var nodes = new List<TreeNode>();
        foreach (var item in inventory)
            nodes.Add(await ManagedAsync(session, item, appNamespace, ct).ConfigureAwait(false));

        // Owner kinds present, per namespace: only those collections are listed.
        var owners = nodes.Where(n => n.Uid is not null && n.Namespace is not null).ToList();
        var known = new HashSet<string>(owners.Select(n => n.Uid!), StringComparer.Ordinal);
        var kindsByNamespace = owners.GroupBy(n => n.Namespace!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => new HashSet<string>(g.Select(OwnerKey), StringComparer.Ordinal), StringComparer.Ordinal);
        var truncated = false;
        foreach (var child in Children)
        {
            foreach (var (ns, kinds) in kindsByNamespace)
            {
                if (!child.OwnerKinds.Any(kinds.Contains)) continue;
                var (items, cut) = await session.Rest.ListAsync(KubeRest.ObjectPath(child.Resource, ns, null), ChildListCap, ct)
                    .ConfigureAwait(false);
                truncated |= cut;
                foreach (var item in items)
                {
                    var parents = (item[Manifest.MetadataField]?[TreeFields.OwnerReferences] as JsonArray ?? [])
                        .Select(o => (string?)o?[TreeFields.Uid]).OfType<string>().Where(known.Contains).Distinct(StringComparer.Ordinal).ToList();
                    if (parents.Count == 0) continue;
                    var node = Node(child.ApiVersion, child.Kind, ns, item, parents, managed: false);
                    if (node.Uid is null || !known.Add(node.Uid)) continue;
                    nodes.Add(node);
                    kinds.Add(child.Kind); // a ReplicaSet found here makes its Pods worth listing
                }
            }
        }
        return new ResourceTree(nodes, TreeHealthChecks.Worst(nodes.Where(n => n.Managed).Select(n => n.Health)), truncated);
    }

    /// <summary>
    /// A kind Kubernetes does not serve itself (an operator's CRD): its group is neither core, apps, batch, policy,
    /// autoscaling nor <c>*.k8s.io</c>.
    /// </summary>
    public static bool IsCustomKind(string apiVersion, string kind)
    {
        var slash = apiVersion.IndexOf(Slash);
        if (slash < 0) return false; // core group ("v1")
        var group = apiVersion[..slash];
        return !BuiltInGroups.Contains(group) && !group.EndsWith(K8sGroupSuffix, StringComparison.Ordinal);
    }

    /// <summary>The key an owner is matched by in <see cref="Children"/>: its kind, or <see cref="AnyCustomKind"/>.</summary>
    private static string OwnerKey(TreeNode node) => IsCustomKind(node.ApiVersion, node.Kind) ? AnyCustomKind : node.Kind;

    private static async Task<TreeNode> ManagedAsync(IClusterSession session, InventoryItem item, string appNamespace, CancellationToken ct)
    {
        ResourceRef resource;
        try
        {
            resource = await session.Discovery.ResolveAsync(item.ApiVersion, item.Kind, ct).ConfigureAwait(false);
        }
        catch (UnknownKindException)
        {
            return new TreeNode(null, item.ApiVersion, item.Kind, item.Namespace, item.Name, [], true, TreeHealth.Unknown, KindNotServed, null,
                null);
        }
        var ns = resource.Namespaced ? item.Namespace ?? appNamespace : null;
        var live = await session.Rest.GetAsync(KubeRest.ObjectPath(resource, ns, item.Name), ct).ConfigureAwait(false);
        return live is null
            ? new TreeNode(null, item.ApiVersion, item.Kind, ns, item.Name, [], true, TreeHealth.Missing, NotFound, null, null)
            : Node(item.ApiVersion, item.Kind, ns, live, [], managed: true);
    }

    private static TreeNode Node(string apiVersion, string kind, string? ns, JsonObject live, IReadOnlyList<string> parents, bool managed)
    {
        var metadata = live[Manifest.MetadataField] as JsonObject ?? [];
        var (health, message) = TreeHealthChecks.Evaluate(apiVersion, kind, live);
        var created = DateTime.TryParse((string?)metadata[TreeFields.CreationTimestamp], CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at)
            ? at
            : (DateTime?)null;
        return new TreeNode((string?)metadata[TreeFields.Uid], apiVersion, kind, ns, (string?)metadata[Manifest.NameField] ?? "", parents, managed,
            health, message, created, ResourceSanitizer.Sanitize(apiVersion, kind, live).Body);
    }
}
