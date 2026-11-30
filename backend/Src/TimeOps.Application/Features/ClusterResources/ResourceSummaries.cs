using System.Globalization;
using System.Text.Json.Nodes;
using TimeOps.Contracts.ClusterResources;
using TimeOps.Kubernetes.Apply;
using TimeOps.Kubernetes.Resources;

namespace TimeOps.Application.Features.ClusterResources;

/// <summary>Extra reads a list needs besides the objects themselves.</summary>
[Flags]
public enum ResourceExtrasNeeded
{
    None = 0,
    PodUsage = 1,
    NodeUsage = 2,
    PodsPerNode = 4,
}

/// <summary>Usage by pod key (<see cref="ResourceMetrics.PodKey"/>) / node name, pod count by node; null when not read or unavailable.</summary>
public sealed record ResourceExtras(
    IReadOnlyDictionary<string, ResourceUsage>? PodUsage,
    IReadOnlyDictionary<string, ResourceUsage>? NodeUsage,
    IReadOnlyDictionary<string, int>? PodsPerNode)
{
    public static ResourceExtras None { get; } = new(null, null, null);
}

/// <summary>How one kind becomes its summary contract.</summary>
public sealed class ResourceSummaryMap<T>(ResourceKind kind, ResourceExtrasNeeded needs, Func<SanitizedObject, ResourceExtras, T> map)
{
    public ResourceKind Kind { get; } = kind;

    public ResourceExtrasNeeded Needs { get; } = needs;

    public T Map(SanitizedObject obj, ResourceExtras extras) => map(obj, extras);
}

/// <summary>
/// Summary contract per kind of the catalog (the columns of the cluster pages), read from sanitized objects only, so a
/// Secret value can never reach a summary.
/// </summary>
public static class ResourceSummaries
{
    private static readonly Dictionary<Type, object> Maps = new()
    {
        [typeof(NodeSummary)] = new ResourceSummaryMap<NodeSummary>(ResourceKinds.Node, ResourceExtrasNeeded.NodeUsage | ResourceExtrasNeeded.PodsPerNode, Node),
        [typeof(NamespaceSummary)] = new ResourceSummaryMap<NamespaceSummary>(ResourceKinds.Namespace, ResourceExtrasNeeded.None,
            (o, _) => new NamespaceSummary(Meta(o.Body), Str(o.Body, F.Status, F.Phase))),
        [typeof(EventSummary)] = new ResourceSummaryMap<EventSummary>(ResourceKinds.Event, ResourceExtrasNeeded.None, Event),
        [typeof(PodSummary)] = new ResourceSummaryMap<PodSummary>(ResourceKinds.Pod, ResourceExtrasNeeded.PodUsage, Pod),
        [typeof(DeploymentSummary)] = new ResourceSummaryMap<DeploymentSummary>(ResourceKinds.Deployment, ResourceExtrasNeeded.None, Deployment),
        [typeof(StatefulSetSummary)] = new ResourceSummaryMap<StatefulSetSummary>(ResourceKinds.StatefulSet, ResourceExtrasNeeded.None,
            (o, _) => new StatefulSetSummary(Meta(o.Body), Int(o.Body, F.Spec, F.Replicas) ?? 1, Int(o.Body, F.Status, F.ReadyReplicas) ?? 0, Images(o.Body))),
        [typeof(DaemonSetSummary)] = new ResourceSummaryMap<DaemonSetSummary>(ResourceKinds.DaemonSet, ResourceExtrasNeeded.None,
            (o, _) => new DaemonSetSummary(Meta(o.Body), Int(o.Body, F.Status, F.DesiredNumberScheduled) ?? 0,
                Int(o.Body, F.Status, F.CurrentNumberScheduled) ?? 0, Int(o.Body, F.Status, F.NumberReady) ?? 0,
                Int(o.Body, F.Status, F.NumberAvailable) ?? 0, Images(o.Body))),
        [typeof(JobSummary)] = new ResourceSummaryMap<JobSummary>(ResourceKinds.Job, ResourceExtrasNeeded.None, Job),
        [typeof(ServiceSummary)] = new ResourceSummaryMap<ServiceSummary>(ResourceKinds.Service, ResourceExtrasNeeded.None, Service),
        [typeof(IngressSummary)] = new ResourceSummaryMap<IngressSummary>(ResourceKinds.Ingress, ResourceExtrasNeeded.None, Ingress),
        [typeof(ConfigMapSummary)] = new ResourceSummaryMap<ConfigMapSummary>(ResourceKinds.ConfigMap, ResourceExtrasNeeded.None, ConfigMap),
        [typeof(SecretSummary)] = new ResourceSummaryMap<SecretSummary>(ResourceKinds.Secret, ResourceExtrasNeeded.None,
            (o, _) => new SecretSummary(Meta(o.Body), Str(o.Body, F.Type),
                (o.SecretKeys ?? []).Select(k => new SecretKeySummary(k.Name, k.Bytes)).ToList())),
        [typeof(PvcSummary)] = new ResourceSummaryMap<PvcSummary>(ResourceKinds.Pvc, ResourceExtrasNeeded.None,
            (o, _) => new PvcSummary(Meta(o.Body), Str(o.Body, F.Status, F.Phase), Str(o.Body, F.Status, F.Capacity, F.Storage),
                Strings(o.Body, F.Spec, F.AccessModes), Str(o.Body, F.Spec, F.StorageClassName), Str(o.Body, F.Spec, F.VolumeName))),
    };

    public static ResourceSummaryMap<T> For<T>() =>
        Maps.TryGetValue(typeof(T), out var map) ? (ResourceSummaryMap<T>)map : throw new InvalidOperationException($"No summary for {typeof(T).Name}.");

    /// <summary>The application that deployed the object (label <c>timeops.io/app</c>), if any.</summary>
    public static Guid? AppId(JsonObject obj) =>
        Guid.TryParse(Str(obj, F.Metadata, F.Labels, Ownership.AppLabel), out var id) ? id : null;

    public static ResourceMeta Meta(JsonObject obj) =>
        new(Str(obj, F.Metadata, F.Name) ?? "", Str(obj, F.Metadata, F.Namespace), Str(obj, F.Metadata, F.Uid) ?? "",
            Time(Str(obj, F.Metadata, F.CreationTimestamp)), AppId(obj));

    private static NodeSummary Node(SanitizedObject o, ResourceExtras extras)
    {
        var body = o.Body;
        var name = Str(body, F.Metadata, F.Name) ?? "";
        var roles = (Node(body, F.Metadata, F.Labels) as JsonObject ?? [])
            .Select(l => l.Key)
            .Where(k => k.StartsWith(F.RoleLabelPrefix, StringComparison.Ordinal))
            .Select(k => k[F.RoleLabelPrefix.Length..])
            .Where(r => r.Length > 0)
            .Order(StringComparer.Ordinal)
            .ToList();
        var ready = (Node(body, F.Status, F.Conditions) as JsonArray ?? [])
            .Any(c => Str(c, F.Type) == F.Ready && Str(c, F.Status) == F.True);
        var internalIp = (Node(body, F.Status, F.Addresses) as JsonArray ?? [])
            .Where(a => Str(a, F.Type) == F.InternalIp).Select(a => Str(a, F.Address)).FirstOrDefault();
        var usage = extras.NodeUsage?.GetValueOrDefault(name);
        return new NodeSummary(Meta(body), ready, Bool(body, F.Spec, F.Unschedulable), roles,
            Str(body, F.Status, F.NodeInfo, F.KubeletVersion), internalIp, Str(body, F.Status, F.NodeInfo, F.OsImage),
            Quantities.Millicores(Str(body, F.Status, F.Capacity, F.Cpu)), Quantities.Bytes(Str(body, F.Status, F.Capacity, F.Memory)),
            (int?)Quantities.Parse(Str(body, F.Status, F.Capacity, F.Pods)),
            extras.PodsPerNode?.GetValueOrDefault(name) ?? 0, usage?.CpuMillicores, usage?.MemoryBytes);
    }

    private static EventSummary Event(SanitizedObject o, ResourceExtras _)
    {
        var body = o.Body;
        var lastSeen = Time(Str(body, F.LastTimestamp)) ?? Time(Str(body, F.EventTime)) ?? Time(Str(body, F.Series, F.LastObservedTime))
            ?? Time(Str(body, F.Metadata, F.CreationTimestamp));
        return new EventSummary(Meta(body), Str(body, F.Type), Str(body, F.Reason), Str(body, F.Message),
            Str(body, F.InvolvedObject, F.Kind), Str(body, F.InvolvedObject, F.Name),
            Int(body, F.Count) ?? Int(body, F.Series, F.Count) ?? 1, lastSeen);
    }

    private static PodSummary Pod(SanitizedObject o, ResourceExtras extras)
    {
        var body = o.Body;
        var statuses = Node(body, F.Status, F.ContainerStatuses) as JsonArray ?? [];
        var containers = (Node(body, F.Spec, F.Containers) as JsonArray ?? []).Select(c => Str(c, F.Name)).OfType<string>().ToList();
        var owner = (Node(body, F.Metadata, F.OwnerReferences) as JsonArray ?? []).FirstOrDefault();
        var meta = Meta(body);
        var usage = extras.PodUsage?.GetValueOrDefault(ResourceMetrics.PodKey(meta.Namespace, meta.Name));
        // In spec order; a container without a status yet (pod just scheduled) is Unknown.
        var states = containers.Select(name => ContainerOf(name,
            statuses.FirstOrDefault(s => Str(s, F.Name) == name))).ToList();
        return new PodSummary(meta, PodStatus(body), statuses.Count(s => Bool(s, F.ReadyField)), containers.Count,
            statuses.Sum(s => Int(s, F.RestartCount) ?? 0), Str(body, F.Status, F.PodIp), Str(body, F.Spec, F.NodeName), containers,
            states, Str(owner, F.Kind), Str(owner, F.Name), Str(body, F.Status, F.QosClass), usage?.CpuMillicores, usage?.MemoryBytes);
    }

    private static PodContainerSummary ContainerOf(string name, JsonNode? status)
    {
        var ready = Bool(status, F.ReadyField);
        var restarts = Int(status, F.RestartCount) ?? 0;
        if (Node(status, F.State, F.RunningState) is JsonObject)
            return new PodContainerSummary(name, ContainerState.Running, ready, null, null, restarts);
        if (Node(status, F.State, F.Waiting) is JsonObject)
            return new PodContainerSummary(name, ContainerState.Waiting, ready, Str(status, F.State, F.Waiting, F.Reason), null, restarts);
        if (Node(status, F.State, F.Terminated) is JsonObject)
            return new PodContainerSummary(name, ContainerState.Terminated, ready, Str(status, F.State, F.Terminated, F.Reason),
                Int(status, F.State, F.Terminated, F.ExitCode), restarts);
        return new PodContainerSummary(name, ContainerState.Unknown, ready, null, null, restarts);
    }

    /// <summary>The STATUS column of <c>kubectl get pods</c>, simplified.</summary>
    public static string PodStatus(JsonObject pod)
    {
        if (Str(pod, F.Metadata, F.DeletionTimestamp) is not null) return F.Terminating;
        var reason = Str(pod, F.Status, F.Reason) ?? Str(pod, F.Status, F.Phase) ?? F.Unknown;

        // Native sidecars (init containers with restartPolicy Always, e.g. CNPG plugins) keep running: once started
        // they count as done, like kubectl.
        var sidecars = (Node(pod, F.Spec, F.InitContainers) as JsonArray ?? [])
            .Where(c => Str(c, F.RestartPolicy) == F.Always).Select(c => Str(c, F.Name)).OfType<string>()
            .ToHashSet(StringComparer.Ordinal);
        var inits = Node(pod, F.Status, F.InitContainerStatuses) as JsonArray ?? [];
        for (var i = 0; i < inits.Count; i++)
        {
            var init = inits[i];
            if (Int(init, F.State, F.Terminated, F.ExitCode) == 0) continue;
            if (Str(init, F.Name) is { } name && sidecars.Contains(name) && Bool(init, F.Started)) continue;
            var initReason = Str(init, F.State, F.Terminated, F.Reason) ?? Str(init, F.State, F.Waiting, F.Reason);
            return initReason is not null && initReason != F.PodInitializing
                ? F.InitPrefix + initReason
                : $"{F.InitPrefix}{i}/{inits.Count}";
        }

        foreach (var status in Node(pod, F.Status, F.ContainerStatuses) as JsonArray ?? [])
        {
            if (Str(status, F.State, F.Waiting, F.Reason) is { } waiting) reason = waiting;
            else if (Str(status, F.State, F.Terminated, F.Reason) is { } terminated) reason = terminated;
        }
        return reason;
    }

    private static DeploymentSummary Deployment(SanitizedObject o, ResourceExtras _)
    {
        var body = o.Body;
        return new DeploymentSummary(Meta(body), Int(body, F.Spec, F.Replicas) ?? 1, Int(body, F.Status, F.ReadyReplicas) ?? 0,
            Int(body, F.Status, F.UpdatedReplicas) ?? 0, Int(body, F.Status, F.AvailableReplicas) ?? 0, Images(body),
            Str(body, F.Spec, F.Strategy, F.Type));
    }

    private static JobSummary Job(SanitizedObject o, ResourceExtras _)
    {
        var body = o.Body;
        var conditions = Node(body, F.Status, F.Conditions) as JsonArray ?? [];
        bool Has(string type) => conditions.Any(c => Str(c, F.Type) == type && Str(c, F.Status) == F.True);
        var status = Has(F.Complete) ? F.Complete : Has(F.Failed) ? F.Failed : Bool(body, F.Spec, F.Suspend) ? F.Suspended : F.Running;
        return new JobSummary(Meta(body), Int(body, F.Spec, F.Completions), Int(body, F.Status, F.Succeeded) ?? 0,
            Int(body, F.Status, F.FailedCount) ?? 0, Int(body, F.Status, F.Active) ?? 0, status,
            Time(Str(body, F.Status, F.StartTime)), Time(Str(body, F.Status, F.CompletionTime)));
    }

    private static ServiceSummary Service(SanitizedObject o, ResourceExtras _)
    {
        var body = o.Body;
        var external = Strings(body, F.Spec, F.ExternalIPs).Concat(LoadBalancer(body)).Distinct(StringComparer.Ordinal).ToList();
        var ports = (Node(body, F.Spec, F.Ports) as JsonArray ?? [])
            .Select(p => new ServicePortSummary(Str(p, F.Name), Int(p, F.Port) ?? 0, Scalar(Node(p, F.TargetPort)), Str(p, F.Protocol) ?? F.Tcp,
                Int(p, F.NodePort)))
            .ToList();
        return new ServiceSummary(Meta(body), Str(body, F.Spec, F.Type), Str(body, F.Spec, F.ClusterIp), external, ports);
    }

    private static IngressSummary Ingress(SanitizedObject o, ResourceExtras _)
    {
        var body = o.Body;
        var hosts = (Node(body, F.Spec, F.Rules) as JsonArray ?? []).Select(r => Str(r, F.Host)).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var tls = (Node(body, F.Spec, F.Tls) as JsonArray)?.Count > 0;
        return new IngressSummary(Meta(body), Str(body, F.Spec, F.IngressClassName), hosts, LoadBalancer(body).ToList(), tls);
    }

    private static ConfigMapSummary ConfigMap(SanitizedObject o, ResourceExtras _)
    {
        var body = o.Body;
        var data = (Node(body, F.Data) as JsonObject ?? []).ToDictionary(d => d.Key, d => Scalar(d.Value) ?? "", StringComparer.Ordinal);
        var binary = (Node(body, F.BinaryData) as JsonObject ?? []).Select(d => d.Key).Order(StringComparer.Ordinal).ToList();
        return new ConfigMapSummary(Meta(body), data, binary);
    }

    private static IEnumerable<string> LoadBalancer(JsonObject obj) =>
        (Node(obj, F.Status, F.LoadBalancer, F.Ingress) as JsonArray ?? [])
        .Select(i => Str(i, F.Ip) ?? Str(i, F.Hostname)).OfType<string>();

    /// <summary>Container images of the pod template.</summary>
    private static List<string> Images(JsonObject obj) =>
        (Node(obj, F.Spec, F.Template, F.Spec, F.Containers) as JsonArray ?? [])
        .Select(c => Str(c, F.Image)).OfType<string>().Distinct(StringComparer.Ordinal).ToList();

    private static JsonNode? Node(JsonNode? node, params string[] path)
    {
        foreach (var segment in path)
        {
            if (node is not JsonObject obj) return null;
            node = obj[segment];
        }
        return node;
    }

    private static string? Str(JsonNode? node, params string[] path) =>
        Node(node, path) is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>A string or a number as text (e.g. a target port that is a name or a number).</summary>
    private static string? Scalar(JsonNode? node) =>
        node is JsonValue value ? value.TryGetValue<string>(out var text) ? text : value.ToJsonString() : null;

    private static int? Int(JsonNode? node, params string[] path) =>
        Node(node, path) is JsonValue value && value.TryGetValue<long>(out var number) ? (int)Math.Clamp(number, int.MinValue, int.MaxValue)
        : Node(node, path) is JsonValue other && other.TryGetValue<int>(out var small) ? small
        : Node(node, path) is JsonValue real && real.TryGetValue<double>(out var d) ? (int)d
        : null;

    private static bool Bool(JsonNode? node, params string[] path) =>
        Node(node, path) is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;

    private static List<string> Strings(JsonNode? node, params string[] path) =>
        (Node(node, path) as JsonArray ?? []).Select(i => Scalar(i)).OfType<string>().ToList();

    private static DateTime? Time(string? text) =>
        DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var time)
            ? DateTime.SpecifyKind(time, DateTimeKind.Utc)
            : null;

    /// <summary>Kubernetes field names and values read here.</summary>
    private static class F
    {
        public const string Metadata = "metadata";
        public const string Name = "name";
        public const string Namespace = "namespace";
        public const string Uid = "uid";
        public const string Labels = "labels";
        public const string CreationTimestamp = "creationTimestamp";
        public const string DeletionTimestamp = "deletionTimestamp";
        public const string OwnerReferences = "ownerReferences";
        public const string Kind = "kind";
        public const string Spec = "spec";
        public const string Status = "status";
        public const string Phase = "phase";
        public const string Reason = "reason";
        public const string Message = "message";
        public const string Type = "type";
        public const string Conditions = "conditions";
        public const string Ready = "Ready";
        public const string ReadyField = "ready";
        public const string True = "True";
        public const string Replicas = "replicas";
        public const string ReadyReplicas = "readyReplicas";
        public const string UpdatedReplicas = "updatedReplicas";
        public const string AvailableReplicas = "availableReplicas";
        public const string Strategy = "strategy";
        public const string Template = "template";
        public const string Containers = "containers";
        public const string Image = "image";
        public const string DesiredNumberScheduled = "desiredNumberScheduled";
        public const string CurrentNumberScheduled = "currentNumberScheduled";
        public const string NumberReady = "numberReady";
        public const string NumberAvailable = "numberAvailable";
        public const string Completions = "completions";
        public const string Succeeded = "succeeded";
        public const string FailedCount = "failed";
        public const string Active = "active";
        public const string Suspend = "suspend";
        public const string StartTime = "startTime";
        public const string CompletionTime = "completionTime";
        public const string Complete = "Complete";
        public const string Failed = "Failed";
        public const string Suspended = "Suspended";
        public const string Running = "Running";
        public const string ExternalIPs = "externalIPs";
        public const string ClusterIp = "clusterIP";
        public const string Ports = "ports";
        public const string Port = "port";
        public const string TargetPort = "targetPort";
        public const string Protocol = "protocol";
        public const string Tcp = "TCP";
        public const string NodePort = "nodePort";
        public const string LoadBalancer = "loadBalancer";
        public const string Ingress = "ingress";
        public const string Ip = "ip";
        public const string Hostname = "hostname";
        public const string Rules = "rules";
        public const string Host = "host";
        public const string Tls = "tls";
        public const string IngressClassName = "ingressClassName";
        public const string Data = "data";
        public const string BinaryData = "binaryData";
        public const string Capacity = "capacity";
        public const string Storage = "storage";
        public const string AccessModes = "accessModes";
        public const string StorageClassName = "storageClassName";
        public const string VolumeName = "volumeName";
        public const string Cpu = "cpu";
        public const string Memory = "memory";
        public const string Pods = "pods";
        public const string Unschedulable = "unschedulable";
        public const string NodeInfo = "nodeInfo";
        public const string KubeletVersion = "kubeletVersion";
        public const string OsImage = "osImage";
        public const string Addresses = "addresses";
        public const string Address = "address";
        public const string InternalIp = "InternalIP";
        public const string RoleLabelPrefix = "node-role.kubernetes.io/";
        public const string ContainerStatuses = "containerStatuses";
        public const string InitContainerStatuses = "initContainerStatuses";
        public const string InitContainers = "initContainers";
        public const string RestartPolicy = "restartPolicy";
        public const string Always = "Always";
        public const string Started = "started";
        public const string RestartCount = "restartCount";
        public const string PodIp = "podIP";
        public const string NodeName = "nodeName";
        public const string State = "state";
        public const string Waiting = "waiting";
        public const string RunningState = "running";
        public const string QosClass = "qosClass";
        public const string Terminated = "terminated";
        public const string ExitCode = "exitCode";
        public const string PodInitializing = "PodInitializing";
        public const string InitPrefix = "Init:";
        public const string Terminating = "Terminating";
        public const string Unknown = "Unknown";
        public const string LastTimestamp = "lastTimestamp";
        public const string EventTime = "eventTime";
        public const string Series = "series";
        public const string LastObservedTime = "lastObservedTime";
        public const string Count = "count";
        public const string InvolvedObject = "involvedObject";
    }
}
