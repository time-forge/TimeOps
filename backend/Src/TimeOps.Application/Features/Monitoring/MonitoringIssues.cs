using TimeOps.Contracts.ClusterResources;
using TimeOps.Contracts.Monitoring;

namespace TimeOps.Application.Features.Monitoring;

/// <summary>The "needs attention" entries of the Monitoring page: one factory per finding, texts in one place.</summary>
public static class MonitoringIssues
{
    /// <summary>Disk or memory use from which a server is reported.</summary>
    public const double FullPercent = 90;

    public static MonitoringIssueResponse ServerUnreachable(Guid id, string name, string? reason) =>
        new(MonitoringSeverity.Critical, MonitoringIssueKind.Server, $"Server {name} is unreachable", reason ?? "No answer over SSH.", id, null,
            null, null, null);

    public static MonitoringIssueResponse ServerWarning(Guid id, string name, string? reason) =>
        new(MonitoringSeverity.Warning, MonitoringIssueKind.Server, $"Server {name} has a warning", reason ?? "See the server page.", id, null,
            null, null, null);

    public static MonitoringIssueResponse ServerFull(Guid id, string name, string what, double percent) =>
        new(MonitoringSeverity.Warning, MonitoringIssueKind.Server, $"Server {name}: {what} at {percent:0}%",
            $"Above {FullPercent:0}%. Free space or add capacity before it fills up.", id, null, null, null, null);

    public static MonitoringIssueResponse ClusterUnreachable(Guid id, string name, string? error) =>
        new(MonitoringSeverity.Critical, MonitoringIssueKind.Cluster, $"Cluster {name} cannot be read", error ?? "No answer from its API.", null,
            id, null, null, null);

    public static MonitoringIssueResponse NodeNotReady(Guid clusterId, string cluster, string node) =>
        new(MonitoringSeverity.Critical, MonitoringIssueKind.Node, $"Node {node} is not ready", $"Cluster {cluster}.", null, clusterId, null,
            null, node);

    public static MonitoringIssueResponse PodFailing(Guid clusterId, string cluster, PodSummary pod) =>
        new(MonitoringSeverity.Critical, MonitoringIssueKind.Pod, $"Pod {pod.Meta.Name}: {pod.Status}",
            $"{cluster} / {pod.Meta.Namespace}, {pod.Restarts} restart(s).", null, clusterId, pod.Meta.AppId, pod.Meta.Namespace, pod.Meta.Name);

    public static MonitoringIssueResponse PodRestarting(Guid clusterId, string cluster, PodSummary pod) =>
        new(MonitoringSeverity.Warning, MonitoringIssueKind.Pod, $"Pod {pod.Meta.Name} restarted {pod.Restarts} times",
            $"{cluster} / {pod.Meta.Namespace}. Check its logs.", null, clusterId, pod.Meta.AppId, pod.Meta.Namespace, pod.Meta.Name);

    public static MonitoringIssueResponse AppDegraded(Guid appId, string name, Guid clusterId, string @namespace, int failing) =>
        new(MonitoringSeverity.Critical, MonitoringIssueKind.Application, $"Application {name} is degraded",
            $"{failing} pod(s) failing in {@namespace}.", null, clusterId, appId, @namespace, name);
}
