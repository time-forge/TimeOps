namespace TimeOps.Contracts.ClusterResources;

/// <summary>
/// A whole list of one kind (optionally one namespace), capped. <see cref="Truncated"/>: more objects exist than were
/// returned. <see cref="MetricsAvailable"/>: CPU / memory usage was read (metrics-server answered; pods and nodes only).
/// The browser searches, sorts and pages it (the Kubernetes API cannot).
/// </summary>
public sealed record ResourceListResponse<T>(IReadOnlyList<T> Items, bool Truncated, bool MetricsAvailable);

/// <summary>
/// Common fields of every object. <see cref="AppId"/>: the TimeOps application that deployed it (label
/// <c>timeops.io/app</c>); edits are restored by its next deploy.
/// </summary>
public sealed record ResourceMeta(string Name, string? Namespace, string Uid, DateTime? CreatedAt, Guid? AppId);

public sealed record NodeSummary(
    ResourceMeta Meta,
    bool Ready,
    bool Unschedulable,
    IReadOnlyList<string> Roles,
    string? KubeletVersion,
    string? InternalIp,
    string? OsImage,
    long? CpuCapacityMillicores,
    long? MemoryCapacityBytes,
    int? PodCapacity,
    int PodCount,
    long? CpuUsageMillicores,
    long? MemoryUsageBytes);

public sealed record NamespaceSummary(ResourceMeta Meta, string? Phase);

public sealed record EventSummary(
    ResourceMeta Meta,
    string? Type,
    string? Reason,
    string? Message,
    string? ObjectKind,
    string? ObjectName,
    int Count,
    DateTime? LastSeenAt);

/// <summary>State of one container of a pod (the Lens "Containers" column: one circle each).</summary>
public enum ContainerState
{
    Running,
    Waiting,
    Terminated,
    Unknown,
}

/// <summary>
/// One (non-init) container: <see cref="Reason"/> is the waiting / terminated reason (<c>CrashLoopBackOff</c>,
/// <c>Completed</c>, …), <see cref="ExitCode"/> set when terminated.
/// </summary>
public sealed record PodContainerSummary(string Name, ContainerState State, bool Ready, string? Reason, int? ExitCode, int RestartCount);

/// <summary>
/// <see cref="Status"/> reads like <c>kubectl get pods</c> (a waiting / terminated reason wins over the phase).
/// <see cref="QosClass"/>: <c>Guaranteed</c>, <c>Burstable</c> or <c>BestEffort</c>.
/// </summary>
public sealed record PodSummary(
    ResourceMeta Meta,
    string Status,
    int ReadyContainers,
    int TotalContainers,
    int Restarts,
    string? PodIp,
    string? NodeName,
    IReadOnlyList<string> Containers,
    IReadOnlyList<PodContainerSummary> ContainerStates,
    string? OwnerKind,
    string? OwnerName,
    string? QosClass,
    long? CpuUsageMillicores,
    long? MemoryUsageBytes);

public sealed record DeploymentSummary(
    ResourceMeta Meta,
    int Replicas,
    int ReadyReplicas,
    int UpdatedReplicas,
    int AvailableReplicas,
    IReadOnlyList<string> Images,
    string? Strategy);

public sealed record StatefulSetSummary(ResourceMeta Meta, int Replicas, int ReadyReplicas, IReadOnlyList<string> Images);

public sealed record DaemonSetSummary(ResourceMeta Meta, int Desired, int Current, int Ready, int Available, IReadOnlyList<string> Images);

/// <summary><see cref="Status"/>: Complete, Failed, Suspended or Running.</summary>
public sealed record JobSummary(
    ResourceMeta Meta,
    int? Completions,
    int Succeeded,
    int Failed,
    int Active,
    string Status,
    DateTime? StartedAt,
    DateTime? CompletedAt);

public sealed record ServicePortSummary(string? Name, int Port, string? TargetPort, string Protocol, int? NodePort);

public sealed record ServiceSummary(
    ResourceMeta Meta,
    string? Type,
    string? ClusterIp,
    IReadOnlyList<string> ExternalIps,
    IReadOnlyList<ServicePortSummary> Ports);

public sealed record IngressSummary(ResourceMeta Meta, string? ClassName, IReadOnlyList<string> Hosts, IReadOnlyList<string> Addresses, bool Tls);

/// <summary>Text data as stored; binary keys are named only.</summary>
public sealed record ConfigMapSummary(ResourceMeta Meta, IReadOnlyDictionary<string, string> Data, IReadOnlyList<string> BinaryKeys);

/// <summary>A Secret key: its name and decoded size, never its value.</summary>
public sealed record SecretKeySummary(string Name, int Bytes);

public sealed record SecretSummary(ResourceMeta Meta, string? Type, IReadOnlyList<SecretKeySummary> Keys);

public sealed record PvcSummary(
    ResourceMeta Meta,
    string? Phase,
    string? Capacity,
    IReadOnlyList<string> AccessModes,
    string? StorageClass,
    string? VolumeName);

/// <summary>
/// The object for the YAML editor: without <c>managedFields</c>, <c>status</c> and the last-applied annotation; Secret
/// values replaced by "(hidden, N bytes)". <see cref="ReadOnly"/>: the kind cannot be edited from TimeOps (Secret,
/// Node, Namespace, Event). <see cref="AppName"/> is set with <see cref="AppId"/> when the application still exists.
/// </summary>
public sealed record ResourceYamlResponse(string Yaml, string ResourceVersion, bool ReadOnly, Guid? AppId, string? AppName);

/// <summary>The edited YAML and the <see cref="ResourceYamlResponse.ResourceVersion"/> it was based on.</summary>
public sealed record ReplaceResourceRequest(string Yaml, string ResourceVersion);

public sealed record ScaleWorkloadRequest(int Replicas);

/// <summary>Log read options (no follow: the UI polls). <c>TailLines</c> 1–5000 (default 500).</summary>
public sealed record PodLogRequest(string? Container, int? TailLines, int? SinceSeconds, bool Previous, bool Timestamps);

/// <summary>The last lines of a container's log (at most 1 MiB). Never stored or logged by TimeOps.</summary>
public sealed record PodLogResponse(string Text);

/// <summary>A Secret key a TimeOps application fills from a workspace secret: the next apply writes that value again.</summary>
public sealed record SecretStoreKey(string Key, string SecretName);

/// <summary>Secret part of a detail: key names and sizes, never values.</summary>
public sealed record SecretDetail(string? Type, IReadOnlyList<SecretKeySummary> Keys, IReadOnlyList<SecretStoreKey> StoreKeys);

/// <summary>
/// The detail sheet of one object (Lens "Properties" + "Events"). <see cref="Secret"/> is set for Secrets only and
/// holds no values (they come from the audited data endpoint). <see cref="ConfigMap"/> is set for ConfigMaps only, with
/// their values (not secret: the list shows them too). <see cref="AppName"/> is set when the application exists.
/// </summary>
public sealed record ResourceDetailResponse(
    ResourceMeta Meta,
    string ResourceVersion,
    IReadOnlyDictionary<string, string> Labels,
    IReadOnlyDictionary<string, string> Annotations,
    string? OwnerKind,
    string? OwnerName,
    string? AppName,
    IReadOnlyList<EventSummary> Events,
    SecretDetail? Secret,
    ConfigMapDetail? ConfigMap);

/// <summary>One value, decoded. <see cref="Value"/> is null for a binary (non UTF-8) value, shown by size only.</summary>
public sealed record SecretValueResponse(string Name, string? Value, int Bytes, bool Binary);

/// <summary>Every value of a Secret, decoded (an audited reveal). Never cached by the browser (<c>no-store</c>).</summary>
public sealed record SecretDataResponse(string ResourceVersion, IReadOnlyList<SecretValueResponse> Values);

/// <summary>
/// Changes values of a Secret based on the version the sheet loaded. <see cref="Set"/>: key → new text value (added or
/// replaced); <see cref="Remove"/>: keys to delete.
/// </summary>
public sealed record UpdateSecretDataRequest(string ResourceVersion, IReadOnlyDictionary<string, string>? Set, IReadOnlyList<string>? Remove);

/// <summary>One ConfigMap key. <see cref="Value"/> is null for a <c>binaryData</c> key, shown by size only.</summary>
public sealed record ConfigMapValueResponse(string Name, string? Value, int Bytes, bool Binary);

/// <summary>ConfigMap part of a detail: every key (<c>data</c> and <c>binaryData</c>), sorted by name.</summary>
public sealed record ConfigMapDetail(IReadOnlyList<ConfigMapValueResponse> Values);

/// <summary>A ConfigMap's values after a change, with the version to base the next change on.</summary>
public sealed record ConfigMapDataResponse(string ResourceVersion, IReadOnlyList<ConfigMapValueResponse> Values);

/// <summary>
/// Changes values of a ConfigMap based on the version the sheet loaded. <see cref="Set"/>: key → new text value (added or
/// replaced); <see cref="Remove"/>: keys to delete (text or binary).
/// </summary>
public sealed record UpdateConfigMapDataRequest(string ResourceVersion, IReadOnlyDictionary<string, string>? Set, IReadOnlyList<string>? Remove);
