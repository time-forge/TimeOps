namespace TimeOps.Contracts.Clusters;

public enum ClusterStatus
{
    Unknown,
    Ready,
    Unreachable,
}

/// <summary><c>server</c>: created from a TimeOps server (SSH tunnel). <c>kubeconfig</c>: imported, reached directly.</summary>
public enum ClusterSource
{
    Server,
    Kubeconfig,
}

public enum ClusterNodeRole
{
    Server,
    Agent,
}

public sealed record ClusterNodeResponse(Guid ServerId, string? ServerName, string? ServerHost, ClusterNodeRole Role);

public sealed record ClusterResponse(
    Guid Id,
    string Name,
    string? KubeVersion,
    int NodeCount,
    ClusterStatus Status,
    string? StatusReason,
    DateTime? LastCheckedAt,
    IReadOnlyList<ClusterNodeResponse> Nodes,
    int ApplicationCount,
    DateTime CreatedAt,
    ClusterSource Source,
    string? ApiServer,
    string? Context,
    bool InsecureTls);

/// <summary>A single-node cluster from a k3s server (status ready, k3s in its facts).</summary>
public sealed record CreateClusterFromServerRequest(Guid ServerId, string Name);

/// <summary>
/// A cluster from a pasted kubeconfig (e.g. <c>sudo cat /etc/rancher/k3s/k3s.yaml</c>), reached directly.
/// <see cref="ApiServer"/> (<c>https://host:port</c>) replaces the kubeconfig's server; required when that is a loopback
/// address. <see cref="Context"/>: null = <c>current-context</c>. The kubeconfig is stored encrypted and never returned.
/// </summary>
public sealed record ImportClusterRequest(string Name, string Kubeconfig, string? Context, string? ApiServer);

/// <summary>Replaces the kubeconfig of an imported cluster (same rules as import).</summary>
public sealed record ReplaceKubeconfigRequest(string Kubeconfig, string? Context, string? ApiServer);
