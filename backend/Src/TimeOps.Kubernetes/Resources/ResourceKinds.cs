using TimeOps.Kubernetes.Discovery;

namespace TimeOps.Kubernetes.Resources;

/// <summary>What the UI may do with objects of a kind (beyond listing and viewing YAML).</summary>
[Flags]
public enum ResourceActions
{
    None = 0,
    Edit = 1,
    Delete = 2,
    Restart = 4,
    Scale = 8,
    Logs = 16,
}

/// <summary>One kind of the fixed catalog: its page slug (URL), where it lives in the API and what may be done.</summary>
public sealed record ResourceKind(string Slug, string ApiVersion, string Kind, string Plural, bool Namespaced, ResourceActions Actions)
{
    public string Group => ApiVersion.Contains('/') ? ApiVersion[..ApiVersion.IndexOf('/')] : "";

    public string Version => ApiVersion.Contains('/') ? ApiVersion[(ApiVersion.IndexOf('/') + 1)..] : ApiVersion;

    public ResourceRef Ref => new(Group, Version, Plural, Namespaced);

    public bool Allows(ResourceActions action) => (Actions & action) == action;
}

/// <summary>
/// The kinds the cluster pages show (v1: a fixed list matching the UI navigation; generic kinds and CRDs later).
/// Built-in kinds only, so no discovery round trip is needed.
/// </summary>
public static class ResourceKinds
{
    /// <summary>Most items one list returns; beyond it the list says it was truncated.</summary>
    public const int ListCap = 2000;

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
    public const string ReplicaSets = "replicasets";

    private const string Core = "v1";
    private const string Apps = "apps/v1";
    private const string Batch = "batch/v1";
    private const string Networking = "networking.k8s.io/v1";
    private const ResourceActions EditDelete = ResourceActions.Edit | ResourceActions.Delete;

    public static readonly ResourceKind Node = new(Nodes, Core, "Node", "nodes", false, ResourceActions.None);
    public static readonly ResourceKind Namespace = new(Namespaces, Core, "Namespace", "namespaces", false, ResourceActions.None);
    public static readonly ResourceKind Event = new(Events, Core, "Event", "events", true, ResourceActions.None);
    public static readonly ResourceKind Deployment = new(Deployments, Apps, "Deployment", "deployments", true,
        EditDelete | ResourceActions.Restart | ResourceActions.Scale);
    public static readonly ResourceKind Pod = new(Pods, Core, "Pod", "pods", true, EditDelete | ResourceActions.Logs);
    public static readonly ResourceKind StatefulSet = new(StatefulSets, Apps, "StatefulSet", "statefulsets", true,
        EditDelete | ResourceActions.Restart | ResourceActions.Scale);
    /// <summary>Read only: shown as a child of a Deployment (application tree); the Deployment is what users change.</summary>
    public static readonly ResourceKind ReplicaSet = new(ReplicaSets, Apps, "ReplicaSet", "replicasets", true, ResourceActions.None);
    public static readonly ResourceKind DaemonSet = new(DaemonSets, Apps, "DaemonSet", "daemonsets", true, EditDelete | ResourceActions.Restart);
    public static readonly ResourceKind Job = new(Jobs, Batch, "Job", "jobs", true, EditDelete);
    public static readonly ResourceKind Service = new(Services, Core, "Service", "services", true, EditDelete);
    public static readonly ResourceKind Ingress = new(Ingresses, Networking, "Ingress", "ingresses", true, EditDelete);
    public static readonly ResourceKind ConfigMap = new(ConfigMaps, Core, "ConfigMap", "configmaps", true, EditDelete);
    /// <summary>
    /// Values never appear in lists or details (<see cref="ResourceSanitizer"/>); they are read and changed only through
    /// <see cref="SecretData"/> and the YAML editor, both audited.
    /// </summary>
    public static readonly ResourceKind Secret = new(Secrets, Core, "Secret", "secrets", true, EditDelete);
    public static readonly ResourceKind Pvc = new(Pvcs, Core, "PersistentVolumeClaim", "persistentvolumeclaims", true, EditDelete);

    public static IReadOnlyList<ResourceKind> All { get; } =
        [Node, Namespace, Event, Deployment, Pod, StatefulSet, DaemonSet, Job, Service, Ingress, ConfigMap, Secret, Pvc, ReplicaSet];

    private static readonly Dictionary<string, ResourceKind> BySlug = All.ToDictionary(k => k.Slug, StringComparer.Ordinal);

    public static ResourceKind? Find(string slug) => BySlug.GetValueOrDefault(slug);

    /// <summary>The catalog kind of an object (its page), or null when the cluster pages do not show that kind.</summary>
    public static ResourceKind? Find(string apiVersion, string kind) =>
        All.FirstOrDefault(k => k.ApiVersion == apiVersion && k.Kind == kind);

    /// <summary>The collection path, all namespaces when <paramref name="ns"/> is null (or the kind is cluster-scoped).</summary>
    public static string CollectionPath(ResourceKind kind, string? ns) => Connection.KubeRest.ObjectPath(kind.Ref, ns, null);

    public static string ObjectPath(ResourceKind kind, string? ns, string name) => Connection.KubeRest.ObjectPath(kind.Ref, ns, name);
}
