using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Servers;

namespace TimeOps.Contracts.Monitoring;

/// <summary>Health of an application, from its pods (read live).</summary>
public enum MonitoringHealth
{
    /// <summary>Every pod running and ready (or completed).</summary>
    Healthy,

    /// <summary>Pods starting, pending or not ready yet.</summary>
    Progressing,

    /// <summary>A pod is failing (CrashLoopBackOff, ImagePullBackOff, Error…).</summary>
    Degraded,

    /// <summary>Never applied (nothing in the cluster).</summary>
    NotDeployed,

    /// <summary>Applied, but it runs no pods (ConfigMaps, CRDs…).</summary>
    NoPods,

    /// <summary>Its cluster could not be read.</summary>
    Unknown,
}

public enum MonitoringSeverity
{
    Critical,
    Warning,
}

public enum MonitoringIssueKind
{
    Server,
    Cluster,
    Node,
    Pod,
    Application,
}

/// <summary>One point of a server's recent history (the monitoring worker's samples).</summary>
public sealed record MonitoringPointResponse(DateTime At, double CpuPercent, double MemoryPercent, double DiskPercent);

/// <param name="History">Samples within the server monitoring retention (default one hour), oldest first.</param>
public sealed record MonitoringServerResponse(
    Guid Id,
    string Name,
    string Host,
    ServerStatus Status,
    string? StatusReason,
    double? CpuPercent,
    double? MemoryPercent,
    double? DiskPercent,
    DateTime? SampledAt,
    IReadOnlyList<MonitoringPointResponse> History);

/// <param name="Reachable">False when the cluster's API could not be read in time (<see cref="Error"/> says why).</param>
/// <param name="MetricsAvailable">metrics-server answered: usage fields are set.</param>
/// <param name="Truncated">The pod list hit its cap: counts are a lower bound.</param>
public sealed record MonitoringClusterResponse(
    Guid Id,
    string Name,
    bool Reachable,
    string? Error,
    bool MetricsAvailable,
    int NodesReady,
    int NodesTotal,
    long CpuCapacityMillicores,
    long? CpuUsageMillicores,
    long MemoryCapacityBytes,
    long? MemoryUsageBytes,
    int PodsTotal,
    int PodsProgressing,
    int PodsFailing,
    bool Truncated);

public sealed record MonitoringApplicationResponse(
    Guid Id,
    string Name,
    string Namespace,
    Guid ClusterId,
    string? ClusterName,
    AppEnvironmentResponse? Environment,
    MonitoringHealth Health,
    int PodsReady,
    int PodsTotal,
    int Restarts,
    long? CpuUsageMillicores,
    long? MemoryUsageBytes);

/// <summary>Something that needs attention, most severe first. Ids point at the page to open.</summary>
public sealed record MonitoringIssueResponse(
    MonitoringSeverity Severity,
    MonitoringIssueKind Kind,
    string Title,
    string Detail,
    Guid? ServerId,
    Guid? ClusterId,
    Guid? AppId,
    string? Namespace,
    string? Name);

/// <summary>A picture of now (step 1 of the monitoring plan, docs/roadmap.md): nothing is stored besides server samples.</summary>
public sealed record MonitoringOverviewResponse(
    DateTime GeneratedAt,
    IReadOnlyList<MonitoringServerResponse> Servers,
    IReadOnlyList<MonitoringClusterResponse> Clusters,
    IReadOnlyList<MonitoringApplicationResponse> Applications,
    IReadOnlyList<MonitoringIssueResponse> Issues);
