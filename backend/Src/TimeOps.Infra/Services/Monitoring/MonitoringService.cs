using FluentResults;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.ClusterResources;
using TimeOps.Application.Features.Monitoring;
using TimeOps.Application.Features.Servers;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.ClusterResources;
using TimeOps.Contracts.Monitoring;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using DomainServerStatus = TimeOps.Domains.Entities.ServerStatus;

namespace TimeOps.Infra.Services.Monitoring;

/// <summary>
/// Step 1 of the monitoring plan: assembles servers (their latest sample and history), clusters (nodes, pods, usage
/// from metrics-server) and applications (health from their pods) into one picture. Clusters are read one after another
/// (one DbContext per scope), each within <see cref="ClusterTimeout"/>, so one slow cluster cannot hang the page.
/// </summary>
public sealed class MonitoringService(
    IWorkspaceRepository workspaces,
    IServerRepository servers,
    IClusterRepository clusters,
    IAppRepository apps,
    IEnvironmentRepository environments,
    IClusterResourceService resources,
    IOptions<MonitoringOptions> options,
    TimeProvider time,
    ILogger<MonitoringService> logger) : IMonitoringService
{
    /// <summary>How long one cluster may take to answer before it is reported as unreachable.</summary>
    public static readonly TimeSpan ClusterTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Most servers and applications the page lists (lists beyond are cut, newest data first).</summary>
    public const int MaxItems = 500;

    private const string TimedOut = "No answer within 10 seconds.";
    private const string DiskLabel = "disk";
    private const string MemoryLabel = "memory";

    public async Task<Result<MonitoringOverviewResponse>> GetOverviewAsync(Guid workspaceId, CancellationToken ct)
    {
        if (await workspaces.FindAsync(workspaceId, ct) is null) return WorkspaceErrors.NotFound(workspaceId);
        var now = time.GetUtcNow().UtcDateTime;
        var issues = new List<MonitoringIssueResponse>();

        var serverItems = await ServersAsync(workspaceId, now, issues, ct);

        var clusterItems = new List<MonitoringClusterResponse>();
        var podsByCluster = new Dictionary<Guid, IReadOnlyList<PodSummary>?>();
        foreach (var cluster in await clusters.ListAsync(workspaceId, ct))
        {
            var (summary, pods) = await ClusterAsync(workspaceId, cluster, issues, ct);
            clusterItems.Add(summary);
            podsByCluster[cluster.Id] = pods;
        }

        var appItems = await ApplicationsAsync(workspaceId, clusterItems, podsByCluster, issues, ct);
        var ordered = issues.OrderBy(i => i.Severity).ThenBy(i => i.Kind).ThenBy(i => i.Title, StringComparer.Ordinal).ToList();
        return new MonitoringOverviewResponse(now, serverItems, clusterItems, appItems, ordered);
    }

    private async Task<IReadOnlyList<MonitoringServerResponse>> ServersAsync(Guid workspaceId, DateTime now, List<MonitoringIssueResponse> issues,
        CancellationToken ct)
    {
        var (items, _) = await servers.ListAsync(workspaceId, new ServerFilter(null, null), 0, MaxItems, ct);
        var since = now - options.Value.Retention;
        var result = new List<MonitoringServerResponse>();
        foreach (var server in items)
        {
            var history = await servers.ListSamplesAsync(workspaceId, server.Id, since, ct);
            var latest = server.LatestMetrics;
            double? memory = latest is null ? null : Percent(latest.MemoryUsedBytes, latest.MemoryTotalBytes);
            double? disk = latest is null ? null : Percent(latest.DiskUsedBytes, latest.DiskTotalBytes);
            result.Add(new MonitoringServerResponse(server.Id, server.Name, server.Host, server.Status.ToContract(), server.StatusReason,
                latest?.CpuPercent, memory, disk, server.LatestMetricsAt,
                [.. history.OrderBy(s => s.SampledAt).Select(s => new MonitoringPointResponse(s.SampledAt, s.CpuPercent,
                    Percent(s.MemoryUsedBytes, s.MemoryTotalBytes), Percent(s.DiskUsedBytes, s.DiskTotalBytes)))]));

            if (server.Status == DomainServerStatus.Unreachable) issues.Add(MonitoringIssues.ServerUnreachable(server.Id, server.Name, server.StatusReason));
            else if (server.Status == DomainServerStatus.Warning) issues.Add(MonitoringIssues.ServerWarning(server.Id, server.Name, server.StatusReason));
            if (disk >= MonitoringIssues.FullPercent) issues.Add(MonitoringIssues.ServerFull(server.Id, server.Name, DiskLabel, disk.Value));
            if (memory >= MonitoringIssues.FullPercent) issues.Add(MonitoringIssues.ServerFull(server.Id, server.Name, MemoryLabel, memory.Value));
        }
        return result;
    }

    /// <summary>The cluster's summary and its pods (null when it could not be read).</summary>
    private async Task<(MonitoringClusterResponse, IReadOnlyList<PodSummary>?)> ClusterAsync(Guid workspaceId, Cluster cluster,
        List<MonitoringIssueResponse> issues, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ClusterTimeout);
        try
        {
            var nodes = await resources.ListAsync<NodeSummary>(workspaceId, cluster.Id, null, timeout.Token);
            if (nodes.IsFailed) return Unreachable(cluster, Message(nodes), issues);
            var pods = await resources.ListAsync<PodSummary>(workspaceId, cluster.Id, null, timeout.Token);
            if (pods.IsFailed) return Unreachable(cluster, Message(pods), issues);

            var nodeList = nodes.Value.Items;
            foreach (var node in nodeList.Where(n => !n.Ready)) issues.Add(MonitoringIssues.NodeNotReady(cluster.Id, cluster.Name, node.Meta.Name));
            var podList = pods.Value.Items;
            var healths = podList.Select(p => (Pod: p, Health: PodHealth.Of(p))).ToList();
            foreach (var (pod, health) in healths)
            {
                if (health == MonitoringHealth.Degraded) issues.Add(MonitoringIssues.PodFailing(cluster.Id, cluster.Name, pod));
                else if (pod.Restarts >= PodHealth.RestartWarning) issues.Add(MonitoringIssues.PodRestarting(cluster.Id, cluster.Name, pod));
            }

            var metrics = nodes.Value.MetricsAvailable;
            var summary = new MonitoringClusterResponse(cluster.Id, cluster.Name, true, null, metrics,
                nodeList.Count(n => n.Ready), nodeList.Count,
                nodeList.Sum(n => n.CpuCapacityMillicores ?? 0), metrics ? nodeList.Sum(n => n.CpuUsageMillicores ?? 0) : null,
                nodeList.Sum(n => n.MemoryCapacityBytes ?? 0), metrics ? nodeList.Sum(n => n.MemoryUsageBytes ?? 0) : null,
                podList.Count, healths.Count(h => h.Health == MonitoringHealth.Progressing),
                healths.Count(h => h.Health == MonitoringHealth.Degraded), pods.Value.Truncated);
            return (summary, podList);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Monitoring: cluster {ClusterId} did not answer within {Timeout}", cluster.Id, ClusterTimeout);
            return Unreachable(cluster, TimedOut, issues);
        }
    }

    private static (MonitoringClusterResponse, IReadOnlyList<PodSummary>?) Unreachable(Cluster cluster, string error,
        List<MonitoringIssueResponse> issues)
    {
        issues.Add(MonitoringIssues.ClusterUnreachable(cluster.Id, cluster.Name, error));
        return (new MonitoringClusterResponse(cluster.Id, cluster.Name, false, error, false, 0, 0, 0, null, 0, null, 0, 0, 0, false), null);
    }

    private async Task<IReadOnlyList<MonitoringApplicationResponse>> ApplicationsAsync(Guid workspaceId,
        IReadOnlyList<MonitoringClusterResponse> clusterItems, IReadOnlyDictionary<Guid, IReadOnlyList<PodSummary>?> podsByCluster,
        List<MonitoringIssueResponse> issues, CancellationToken ct)
    {
        var (items, _) = await apps.ListAsync(workspaceId, new AppFilter(null, null), 0, MaxItems, ct);
        var labels = (await environments.ListAsync(workspaceId, ct)).ToDictionary(e => e.Id);
        var clusterNames = clusterItems.ToDictionary(c => c.Id, c => c.Name);
        var result = new List<MonitoringApplicationResponse>();
        foreach (var app in items)
        {
            var environment = (app.EnvironmentId is { } id ? labels.GetValueOrDefault(id) : null).ToAppEnvironment();
            var clusterName = clusterNames.GetValueOrDefault(app.ClusterId);
            // Pods carry the application's label (timeops.io/app), copied from the objects TimeOps applied.
            var pods = podsByCluster.GetValueOrDefault(app.ClusterId)?.Where(p => p.Meta.AppId == app.Id).ToList();
            MonitoringHealth health;
            if (app.InventoryCount == 0) health = MonitoringHealth.NotDeployed;
            else if (pods is null) health = MonitoringHealth.Unknown;
            else if (pods.Count == 0) health = MonitoringHealth.NoPods;
            else health = PodHealth.Worst(pods.Select(PodHealth.Of));

            var withUsage = pods?.Where(p => p.CpuUsageMillicores is not null).ToList();
            result.Add(new MonitoringApplicationResponse(app.Id, app.Name, app.Namespace, app.ClusterId, clusterName, environment, health,
                pods?.Count(p => PodHealth.Of(p) == MonitoringHealth.Healthy) ?? 0, pods?.Count ?? 0, pods?.Sum(p => p.Restarts) ?? 0,
                withUsage is { Count: > 0 } ? withUsage.Sum(p => p.CpuUsageMillicores ?? 0) : null,
                withUsage is { Count: > 0 } ? withUsage.Sum(p => p.MemoryUsageBytes ?? 0) : null));
            if (health == MonitoringHealth.Degraded)
                issues.Add(MonitoringIssues.AppDegraded(app.Id, app.Name, app.ClusterId, app.Namespace,
                    pods!.Count(p => PodHealth.Of(p) == MonitoringHealth.Degraded)));
        }
        return result;
    }

    private static double Percent(long used, long total) => total > 0 ? Math.Round(used * 100.0 / total, 1) : 0;

    private static string Message<T>(Result<T> failed) => failed.Errors.FirstOrDefault()?.Message ?? TimedOut;
}
