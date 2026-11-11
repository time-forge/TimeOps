using TimeOps.Application.Services;
using TimeOps.Domains.Entities;
using TimeOps.Kubernetes.Resources;

namespace TimeOps.Application.Features.ClusterResources;

/// <summary>Audit entries of the cluster resource pages (target key <c>Kind/namespace/name</c>; never values).</summary>
public static class ResourceAudit
{
    public const string UidDetail = "uid";
    public const string ContainerDetail = "container";
    public const string KeysDetail = "keys";
    public const string SetDetail = "set";
    public const string RemovedDetail = "removed";
    public const string ReplicasDetail = "replicas";
    public const string ViaDetail = "via";
    public const string ViaYaml = "yaml";
    public const string ViaSheet = "sheet";
    private const char Separator = '/';

    public static AuditEntry Entry(Guid workspaceId, Guid clusterId, ResourceKind kind, string? ns, string name, string action,
        IReadOnlyDictionary<string, object?>? details = null) =>
        new(workspaceId, AuditCategory.ClusterResource, action, AuditOutcome.Succeeded, kind.Kind,
            ns is null ? $"{kind.Kind}{Separator}{name}" : $"{kind.Kind}{Separator}{ns}{Separator}{name}",
            ns is null ? name : $"{ns}{Separator}{name}", clusterId, details);
}
