using TimeOps.Domains.Entities;
using ContractNodeRole = TimeOps.Contracts.Clusters.ClusterNodeRole;
using ContractStatus = TimeOps.Contracts.Clusters.ClusterStatus;
using ContractSource = TimeOps.Contracts.Clusters.ClusterSource;
using TimeOps.Contracts.Clusters;

namespace TimeOps.Application.Features.Clusters;

public static class ClusterMappings
{
    public static ContractStatus ToContract(this Domains.Entities.ClusterStatus status) => status switch
    {
        Domains.Entities.ClusterStatus.Ready => ContractStatus.Ready,
        Domains.Entities.ClusterStatus.Unreachable => ContractStatus.Unreachable,
        _ => ContractStatus.Unknown,
    };

    public static ContractNodeRole ToContract(this Domains.Entities.ClusterNodeRole role) =>
        role == Domains.Entities.ClusterNodeRole.Agent ? ContractNodeRole.Agent : ContractNodeRole.Server;

    /// <param name="servers">Node servers by id (missing = deleted elsewhere, shown without name).</param>
    public static ClusterResponse ToResponse(this Cluster cluster, IReadOnlyDictionary<Guid, Server> servers, int applicationCount) =>
        new(cluster.Id, cluster.Name, cluster.KubeVersion, cluster.NodeCount, cluster.Status.ToContract(), cluster.StatusReason,
            cluster.LastCheckedAt,
            cluster.Nodes.Select(n => new ClusterNodeResponse(n.ServerId, servers.GetValueOrDefault(n.ServerId)?.Name,
                servers.GetValueOrDefault(n.ServerId)?.Host, n.Role.ToContract())).ToList(),
            applicationCount, cluster.CreatedAt,
            cluster.Source == Domains.Entities.ClusterSource.Kubeconfig ? ContractSource.Kubeconfig : ContractSource.Server,
            cluster.ApiServer, cluster.ContextName, cluster.InsecureTls);
}
