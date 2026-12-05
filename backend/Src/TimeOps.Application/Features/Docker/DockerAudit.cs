using TimeOps.Application.Services;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Docker;

/// <summary>Audit entries of Docker hosts' containers. Details name things, never values (no input or output).</summary>
public static class DockerAudit
{
    public const string ContainerTargetType = "DockerContainer";
    public const string ContainerIdDetail = "containerId";
    private const char Separator = '/';

    /// <summary>A shell opened in a container: target <c>DockerContainer/&lt;hostId&gt;/&lt;container&gt;</c>.</summary>
    public static AuditEntry Exec(Guid workspaceId, Guid dockerHostId, string container, string containerId) =>
        new(workspaceId, AuditCategory.Docker, AuditActions.DockerExec, AuditOutcome.Succeeded, ContainerTargetType,
            $"{ContainerTargetType}{Separator}{dockerHostId}{Separator}{container}", container,
            Details: new Dictionary<string, object?> { [ContainerIdDetail] = containerId });
}
