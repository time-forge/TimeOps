using TimeOps.Domains.Share;
using TimeOps.EfCore.Extensions.Entities;

namespace TimeOps.Domains.Entities;

public enum ClusterStatus
{
    Unknown,
    Ready,
    Unreachable,
}

/// <summary>How TimeOps reaches the cluster.</summary>
public enum ClusterSource
{
    /// <summary>
    /// Created from a TimeOps server: its k3s kubeconfig is read over SSH once (create, backfill, refresh credentials),
    /// stored encrypted, and the API is reached directly at <see cref="Cluster.ApiServer"/> (<c>https://&lt;host&gt;:6443</c>).
    /// </summary>
    Server,

    /// <summary>Imported from a pasted kubeconfig (stored encrypted), reached directly at <see cref="Cluster.ApiServer"/>.</summary>
    Kubeconfig,
}

public enum ClusterNodeRole
{
    Server,
    Agent,
}

/// <summary>
/// A Kubernetes cluster built from TimeOps servers (roadmap 4) or imported from a kubeconfig. v1: a single-node k3s
/// cluster created from one server; the model holds N nodes. Every cluster is reached directly with its stored,
/// encrypted kubeconfig.
/// </summary>
public sealed class Cluster : AggregateRoot
{
    public const int NameMaxLength = 100;
    public const int KubeVersionMaxLength = 100;
    public const int StatusReasonMaxLength = 1000;
    /// <summary>Kubeconfig limit in UTF-8 bytes (bytes, not characters: the ciphertext grows with the bytes).</summary>
    public const int KubeconfigMaxBytes = 32000;
    /// <summary>Data Protection ciphertext of a <see cref="KubeconfigMaxBytes"/> kubeconfig (base64 + header).</summary>
    public const int KubeconfigCiphertextMaxLength = 64000;
    public const int ApiServerMaxLength = 500;
    /// <summary>Kubernetes object-name limit (contexts follow it in practice).</summary>
    public const int ContextNameMaxLength = 253;

    private readonly List<ClusterNode> _nodes = [];

    public Cluster(Guid workspaceId, string name, Guid serverId, string createdBy, DateTime now)
        : base(createdBy, now)
    {
        if (workspaceId == Guid.Empty) throw new ArgumentException("Workspace id is required.", nameof(workspaceId));
        if (serverId == Guid.Empty) throw new ArgumentException("Server id is required.", nameof(serverId));
        WorkspaceId = workspaceId;
        Name = ValidName(name);
        Source = ClusterSource.Server;
        Status = ClusterStatus.Unknown;
        _nodes.Add(new ClusterNode(workspaceId, Id, serverId, ClusterNodeRole.Server));
        NodeCount = _nodes.Count;
    }

    private Cluster()
    {
    }

    /// <summary>A cluster from a pasted kubeconfig (already validated and encrypted by the caller); no TimeOps nodes.</summary>
    public static Cluster Import(Guid workspaceId, string name, string kubeconfigCiphertext, string? apiServer, string contextName,
        bool insecureTls, string createdBy, DateTime now)
    {
        if (workspaceId == Guid.Empty) throw new ArgumentException("Workspace id is required.", nameof(workspaceId));
        var cluster = new Cluster(createdBy, now)
        {
            WorkspaceId = workspaceId,
            Name = ValidName(name),
            Source = ClusterSource.Kubeconfig,
            Status = ClusterStatus.Unknown,
        };
        cluster.SetKubeconfig(kubeconfigCiphertext, apiServer, contextName, insecureTls);
        return cluster;
    }

    private Cluster(string createdBy, DateTime now)
        : base(createdBy, now)
    {
    }

    public Guid WorkspaceId { get; private set; }

    public string Name { get; private set; } = null!;

    /// <summary>API server <c>gitVersion</c> from the last successful check.</summary>
    public string? KubeVersion { get; private set; }

    public int NodeCount { get; private set; }

    public ClusterSource Source { get; private set; }

    /// <summary>
    /// The kubeconfig, encrypted (<c>ISecretProtector</c>, purpose kubeconfig). Server clusters: null until it was read
    /// over SSH (clusters created before kubeconfigs were stored get it on first use).
    /// </summary>
    public string? KubeconfigCiphertext { get; private set; }

    /// <summary>Replaces the kubeconfig's server (imported: required for a loopback address; server clusters: the node's 6443).</summary>
    public string? ApiServer { get; private set; }

    public string? ContextName { get; private set; }

    /// <summary>The kubeconfig turns TLS verification off (shown as a warning).</summary>
    public bool InsecureTls { get; private set; }

    public ClusterStatus Status { get; private set; }

    public string? StatusReason { get; private set; }

    public DateTime? LastCheckedAt { get; private set; }

    public IReadOnlyList<ClusterNode> Nodes => _nodes;

    /// <summary>The node TimeOps connects through: the first <see cref="ClusterNodeRole.Server"/> node.</summary>
    public Guid? PrimaryServerId => _nodes.Where(n => n.Role == ClusterNodeRole.Server).OrderBy(n => n.Id).FirstOrDefault()?.ServerId;

    public void Rename(string name, string actor, DateTime now)
    {
        Name = ValidName(name);
        SetUpdatedBy(actor, now);
    }

    /// <summary>Replaces the kubeconfig of an imported cluster; its status is unknown until the next check.</summary>
    public void ReplaceKubeconfig(string kubeconfigCiphertext, string? apiServer, string contextName, bool insecureTls, string actor, DateTime now)
    {
        if (Source != ClusterSource.Kubeconfig) throw new InvalidOperationException("Only imported clusters have a kubeconfig.");
        SetKubeconfig(kubeconfigCiphertext, apiServer, contextName, insecureTls);
        Status = ClusterStatus.Unknown;
        StatusReason = null;
        SetUpdatedBy(actor, now);
    }

    /// <summary>
    /// Stores the k3s kubeconfig of a server cluster (read over SSH, inspected and encrypted by the caller). The status
    /// is left to the next check.
    /// </summary>
    public void StoreServerKubeconfig(string kubeconfigCiphertext, string apiServer, string contextName, bool insecureTls, string actor, DateTime now)
    {
        if (Source != ClusterSource.Server) throw new InvalidOperationException("Only server clusters read their kubeconfig over SSH.");
        ArgumentException.ThrowIfNullOrWhiteSpace(apiServer);
        SetKubeconfig(kubeconfigCiphertext, apiServer, contextName, insecureTls);
        SetUpdatedBy(actor, now);
    }

    /// <summary>Server clusters: the node's host changed, so its API address follows (the kubeconfig stays).</summary>
    public void MoveServerApi(string apiServer)
    {
        if (Source != ClusterSource.Server) throw new InvalidOperationException("Only server clusters follow their node's address.");
        ArgumentException.ThrowIfNullOrWhiteSpace(apiServer);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(apiServer.Length, ApiServerMaxLength, nameof(apiServer));
        ApiServer = apiServer;
    }

    /// <param name="nodeCount">Imported clusters: the API's node count (server clusters count their TimeOps nodes).</param>
    public void RecordReachable(string kubeVersion, DateTime now, int? nodeCount = null)
    {
        if (nodeCount is { } count) NodeCount = count;
        ArgumentException.ThrowIfNullOrWhiteSpace(kubeVersion);
        KubeVersion = kubeVersion.Length > KubeVersionMaxLength ? kubeVersion[..KubeVersionMaxLength] : kubeVersion;
        Status = ClusterStatus.Ready;
        StatusReason = null;
        LastCheckedAt = now;
    }

    public void RecordUnreachable(string reason, DateTime now)
    {
        Status = ClusterStatus.Unreachable;
        StatusReason = reason.Length > StatusReasonMaxLength ? reason[..StatusReasonMaxLength] : reason;
        LastCheckedAt = now;
    }

    private void SetKubeconfig(string kubeconfigCiphertext, string? apiServer, string contextName, bool insecureTls)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(kubeconfigCiphertext);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(kubeconfigCiphertext.Length, KubeconfigCiphertextMaxLength, nameof(kubeconfigCiphertext));
        if (apiServer is not null) ArgumentOutOfRangeException.ThrowIfGreaterThan(apiServer.Length, ApiServerMaxLength, nameof(apiServer));
        ArgumentException.ThrowIfNullOrWhiteSpace(contextName);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(contextName.Length, ContextNameMaxLength, nameof(contextName));
        KubeconfigCiphertext = kubeconfigCiphertext;
        ApiServer = string.IsNullOrWhiteSpace(apiServer) ? null : apiServer.Trim();
        ContextName = contextName;
        InsecureTls = insecureTls;
    }

    private static string ValidName(string name)
    {
        var trimmed = name.Trim();
        ArgumentException.ThrowIfNullOrWhiteSpace(trimmed, nameof(name));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmed.Length, NameMaxLength, nameof(name));
        return trimmed;
    }
}

/// <summary>A server that is part of a cluster (child of <see cref="Cluster"/>; the server cannot be deleted while it is one).</summary>
public sealed class ClusterNode : Entity<Guid>
{
    internal ClusterNode(Guid workspaceId, Guid clusterId, Guid serverId, ClusterNodeRole role)
        : base(Guid.CreateVersion7())
    {
        WorkspaceId = workspaceId;
        ClusterId = clusterId;
        ServerId = serverId;
        Role = role;
    }

    private ClusterNode()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid ClusterId { get; private set; }

    public Guid ServerId { get; private set; }

    public ClusterNodeRole Role { get; private set; }
}
