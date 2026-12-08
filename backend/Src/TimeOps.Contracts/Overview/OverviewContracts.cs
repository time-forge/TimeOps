using TimeOps.Contracts.Clusters;
using TimeOps.Contracts.Runs;
using TimeOps.Contracts.Settings;

namespace TimeOps.Contracts.Overview;

/// <summary>Where a recent run comes from (which run page opens it).</summary>
public enum OverviewRunKind
{
    /// <summary>A profile applied to a server (<c>/runs/{id}</c>).</summary>
    Provision,

    /// <summary>A Docker app plan / apply / uninstall (<c>/docker-app-runs/{id}</c>).</summary>
    DockerApp,

    /// <summary>A Kubernetes application plan / apply / uninstall (<c>/application-runs/{id}</c>).</summary>
    Application,
}

/// <summary>
/// The Overview page in one call (spec 2026-12-08-overview-by-runtime-design). <see cref="Docker"/> is null when the
/// workspace's runtime mode hides Docker, <see cref="Kubernetes"/> when it hides Kubernetes.
/// </summary>
public sealed record OverviewResponse(
    RuntimeMode RuntimeMode,
    OverviewServersResponse Servers,
    OverviewRunsResponse Runs,
    OverviewDockerResponse? Docker,
    OverviewKubernetesResponse? Kubernetes);

public sealed record OverviewServersResponse(int Total, int Ready);

/// <param name="Running">Runs running now, of the kinds the mode shows.</param>
/// <param name="Total">Every run of those kinds.</param>
/// <param name="Recent">The newest runs of those kinds, newest first.</param>
public sealed record OverviewRunsResponse(int Running, int Total, IReadOnlyList<OverviewRunResponse> Recent);

/// <param name="Action">Provision: the profile (<c>k3s-server</c>); Docker app / application: the mode (<c>apply</c>).</param>
/// <param name="Target">The server (provision) or the application's name.</param>
public sealed record OverviewRunResponse(OverviewRunKind Kind, Guid Id, string Action, string Target, RunStatus Status, DateTime QueuedAt);

/// <param name="Hosts">The first hosts by name (at most <see cref="OverviewLimits.Items"/>); counts cover all.</param>
public sealed record OverviewDockerResponse(int HostCount, int AppCount, int DeployedAppCount, IReadOnlyList<OverviewDockerHostResponse> Hosts);

/// <param name="CheckError">The last check's failure; null when it succeeded or never ran.</param>
public sealed record OverviewDockerHostResponse(Guid Id, string Name, string? DockerVersion, int AppCount, string? CheckError, DateTime? CheckedAt);

/// <param name="Clusters">The first clusters by name (at most <see cref="OverviewLimits.Items"/>); counts cover all.</param>
public sealed record OverviewKubernetesResponse(int ClusterCount, int ReadyClusterCount, int NodeCount, IReadOnlyList<OverviewClusterResponse> Clusters);

public sealed record OverviewClusterResponse(Guid Id, string Name, ClusterStatus Status, string? KubeVersion, int NodeCount);

public static class OverviewLimits
{
    /// <summary>Hosts / clusters listed on the page; the counts are always complete.</summary>
    public const int Items = 8;

    /// <summary>Recent runs listed.</summary>
    public const int RecentRuns = 5;
}
