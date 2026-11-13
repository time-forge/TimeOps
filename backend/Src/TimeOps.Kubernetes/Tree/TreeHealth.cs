using System.Text.Json.Nodes;
using TimeOps.Kubernetes.Health;
using TimeOps.Kubernetes.Manifests;
using TimeOps.Kubernetes.Resources;
using ApplyHealth = TimeOps.Kubernetes.Health.Health;
using F = TimeOps.Kubernetes.Tree.TreeFields;

namespace TimeOps.Kubernetes.Tree;

/// <summary>Health of a node of an application's tree, ordered from best to worst (the application takes the worst).</summary>
public enum TreeHealth
{
    Healthy,
    Suspended,
    Progressing,
    Unknown,
    Missing,
    Degraded,
}

/// <summary>
/// Health of live objects for the application tree. Separate from <see cref="HealthChecks"/> (what an apply waits for),
/// which it reuses for the kinds it knows: adding a rule here never changes what an apply waits on.
/// </summary>
public static class TreeHealthChecks
{
    private const string CronJob = "CronJob";
    private const string LoadBalancerType = "LoadBalancer";
    private const string Succeeded = "Succeeded";
    private const string Failed = "Failed";
    private const string Running = "Running";
    private const string Pending = "Pending";
    private const char Slash = '/';

    public const string PausedMessage = "paused";
    public const string SuspendedMessage = "suspended";
    public const string CompletedMessage = "completed";
    public const string FailedMessage = "failed";
    public const string NoAddressMessage = "waiting for a load balancer address";

    /// <summary>Health of operator kinds the tree knows, by (group, kind). Others stay healthy once they exist.</summary>
    private static readonly Dictionary<(string Group, string Kind), Func<JsonObject, JsonObject, (TreeHealth, string?)>> CustomKinds = new()
    {
        [("postgresql.cnpg.io", "Cluster")] = CnpgClusterHealth,
    };

    /// <summary>CloudNativePG phases that need a person (the operator cannot reconcile on its own).</summary>
    private static readonly string[] CnpgStuckPhaseMarkers = ["cannot", "unrecoverable"];

    /// <summary>Container waiting reasons that will not fix themselves (kubectl shows them as the pod's status).</summary>
    private static readonly HashSet<string> BrokenReasons = new(StringComparer.Ordinal)
    {
        "CrashLoopBackOff", "ImagePullBackOff", "ErrImagePull", "CreateContainerConfigError", "CreateContainerError", "InvalidImageName",
    };

    public static (TreeHealth Health, string? Message) Evaluate(string apiVersion, string kind, JsonObject live)
    {
        var spec = live[F.Spec] as JsonObject ?? [];
        var status = live[F.Status] as JsonObject ?? [];
        if (Is(apiVersion, kind, ResourceKinds.Deployment) && True(spec[F.Paused])) return (TreeHealth.Suspended, PausedMessage);
        if (Is(apiVersion, kind, ResourceKinds.ReplicaSet))
        {
            var desired = Int(spec[F.Replicas], 1);
            var ready = Int(status[F.ReadyReplicas]);
            return (ready >= desired ? TreeHealth.Healthy : TreeHealth.Progressing, $"{ready}{Slash}{desired} ready");
        }
        if (Is(apiVersion, kind, ResourceKinds.Pod)) return PodHealth(status);
        if (Is(apiVersion, kind, ResourceKinds.Service))
            return (string?)spec[F.Type] == LoadBalancerType && status[F.LoadBalancer]?[F.Ingress] is not JsonArray { Count: > 0 }
                ? (TreeHealth.Progressing, NoAddressMessage)
                : (TreeHealth.Healthy, null);
        var group = apiVersion.Contains(Slash) ? apiVersion[..apiVersion.IndexOf(Slash)] : KnownKinds.CoreGroup;
        if (group == ResourceKinds.Job.Group && kind == CronJob)
            return True(spec[F.Suspend]) ? (TreeHealth.Suspended, SuspendedMessage) : (TreeHealth.Healthy, null);
        if (CustomKinds.TryGetValue((group, kind), out var custom)) return custom(spec, status);
        if (!HealthChecks.HasCheck(group, kind)) return (TreeHealth.Healthy, null);

        var withType = (JsonObject)live.DeepClone(); // items of a list carry no apiVersion / kind
        withType[F.ApiVersion] = apiVersion;
        withType[F.Kind] = kind;
        var (health, detail) = HealthChecks.Evaluate(withType);
        var message = string.IsNullOrEmpty(detail) ? null : detail;
        return health switch
        {
            ApplyHealth.Healthy => (TreeHealth.Healthy, message),
            ApplyHealth.Degraded => (TreeHealth.Degraded, message),
            _ => (TreeHealth.Progressing, message),
        };
    }

    /// <summary>The worst of <paramref name="healths"/>; <see cref="TreeHealth.Missing"/> when there is none (nothing deployed).</summary>
    public static TreeHealth Worst(IEnumerable<TreeHealth> healths) =>
        healths.Select(h => (TreeHealth?)h).Max() ?? TreeHealth.Missing;

    private static bool Is(string apiVersion, string kind, ResourceKind catalog) => apiVersion == catalog.ApiVersion && kind == catalog.Kind;

    private static (TreeHealth, string?) PodHealth(JsonObject status)
    {
        var phase = (string?)status[F.Phase] ?? Pending;
        if (phase == Succeeded) return (TreeHealth.Healthy, CompletedMessage);
        if (phase == Failed) return (TreeHealth.Degraded, (string?)status[F.Reason] ?? FailedMessage);
        var containers = status[F.ContainerStatuses] as JsonArray ?? [];
        foreach (var container in (status[F.InitContainerStatuses] as JsonArray ?? []).Concat(containers))
            if ((string?)container?[F.State]?[F.Waiting]?[F.Reason] is { } reason && BrokenReasons.Contains(reason))
                return (TreeHealth.Degraded, reason);
        var ready = containers.Count(c => True(c?[F.Ready]));
        var detail = $"{ready}{Slash}{containers.Count} ready";
        return phase == Running && containers.Count > 0 && ready == containers.Count
            ? (TreeHealth.Healthy, detail)
            : (TreeHealth.Progressing, phase == Running ? detail : phase.ToLowerInvariant());
    }

    /// <summary>
    /// A CloudNativePG Cluster: healthy when every instance is ready, degraded in a phase the operator cannot leave by
    /// itself, otherwise progressing (bootstrapping, failing over, scaling). The message is "ready/desired: phase".
    /// </summary>
    private static (TreeHealth, string?) CnpgClusterHealth(JsonObject spec, JsonObject status)
    {
        var desired = Int(spec[F.Instances], 1);
        var ready = Int(status[F.ReadyInstances]);
        var phase = (string?)status[F.Phase];
        var message = phase is null ? $"{ready}{Slash}{desired} ready" : $"{ready}{Slash}{desired} ready: {phase}";
        if (phase is not null && CnpgStuckPhaseMarkers.Any(m => phase.Contains(m, StringComparison.OrdinalIgnoreCase)))
            return (TreeHealth.Degraded, message);
        return ready >= desired ? (TreeHealth.Healthy, message) : (TreeHealth.Progressing, message);
    }

    private static bool True(JsonNode? node) => node is JsonValue value && value.TryGetValue<bool>(out var b) && b;

    private static long Int(JsonNode? node, long fallback = 0) => node is JsonValue value && value.TryGetValue<long>(out var n) ? n : fallback;
}
