namespace TimeOps.Kubernetes.Manifests;

/// <summary>
/// Apply order (spec "Order"): Namespace → CRD → service accounts and RBAC → Secret/ConfigMap → PVC → Service →
/// workloads → Ingress → everything else (custom resources last). Stable within a rank; deletes use the reverse.
/// </summary>
public static class ManifestOrder
{
    private const string CoreGroup = "";
    private const string ApiExtensions = "apiextensions.k8s.io";
    private const string Rbac = "rbac.authorization.k8s.io";
    private const string Apps = "apps";
    private const string Batch = "batch";
    private const string Networking = "networking.k8s.io";
    private const int Last = 99;

    private static readonly Dictionary<(string Group, string Kind), int> Ranks = new()
    {
        [(CoreGroup, "Namespace")] = 0,
        [(ApiExtensions, "CustomResourceDefinition")] = 1,
        [(CoreGroup, "ServiceAccount")] = 2,
        [(Rbac, "Role")] = 3,
        [(Rbac, "ClusterRole")] = 3,
        [(Rbac, "RoleBinding")] = 4,
        [(Rbac, "ClusterRoleBinding")] = 4,
        [(CoreGroup, "Secret")] = 5,
        [(CoreGroup, "ConfigMap")] = 5,
        [(CoreGroup, "PersistentVolumeClaim")] = 6,
        [(CoreGroup, "Service")] = 7,
        [(Apps, "Deployment")] = 8,
        [(Apps, "StatefulSet")] = 8,
        [(Apps, "DaemonSet")] = 8,
        [(Batch, "Job")] = 8,
        [(Batch, "CronJob")] = 8,
        [(Networking, "Ingress")] = 9,
    };

    public static int Rank(string group, string kind) => Ranks.GetValueOrDefault((group, kind), Last);

    public static IReadOnlyList<Manifest> Sort(IEnumerable<Manifest> manifests) =>
        manifests.Select((m, i) => (m, i)).OrderBy(x => Rank(x.m.Group, x.m.Kind)).ThenBy(x => x.i).Select(x => x.m).ToList();
}
