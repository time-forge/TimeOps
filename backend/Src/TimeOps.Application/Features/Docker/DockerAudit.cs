using TimeOps.Application.Services;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Docker;

/// <summary>Audit entries of Docker hosts' containers. Details name things, never values (no input or output).</summary>
public static class DockerAudit
{
    public const string ContainerTargetType = "DockerContainer";
    public const string ContainerIdDetail = "containerId";
    public const string VolumeTargetType = "DockerVolume";
    public const string ProjectDetail = "project";
    public const string ImageTargetType = "DockerImage";
    public const string HostTargetType = "DockerHost";
    public const string NetworkTargetType = "DockerNetwork";
    public const string NetworkIdDetail = "networkId";
    public const string TagsDetail = "tags";
    public const string TagDetail = "tag";
    public const string DeletedDetail = "deleted";
    public const string ReclaimedBytesDetail = "reclaimedBytes";
    private const char Separator = '/';

    /// <summary>A shell opened in a container: target <c>DockerContainer/&lt;hostId&gt;/&lt;container&gt;</c>.</summary>
    public static AuditEntry Exec(Guid workspaceId, Guid dockerHostId, string container, string containerId) =>
        new(workspaceId, AuditCategory.Docker, AuditActions.DockerExec, AuditOutcome.Succeeded, ContainerTargetType,
            $"{ContainerTargetType}{Separator}{dockerHostId}{Separator}{container}", container,
            Details: new Dictionary<string, object?> { [ContainerIdDetail] = containerId });

    /// <summary>A volume removed: target <c>DockerVolume/&lt;hostId&gt;/&lt;volume&gt;</c>; details: its compose project.</summary>
    public static AuditEntry VolumeDelete(Guid workspaceId, Guid dockerHostId, string volume, string? project) =>
        new(workspaceId, AuditCategory.Docker, AuditActions.DockerVolumeDelete, AuditOutcome.Succeeded, VolumeTargetType,
            $"{VolumeTargetType}{Separator}{dockerHostId}{Separator}{volume}", volume,
            Details: new Dictionary<string, object?> { [ProjectDetail] = project });

    /// <summary>A container started, stopped, restarted or deleted (<paramref name="action"/>): target <c>DockerContainer/&lt;hostId&gt;/&lt;name&gt;</c>.</summary>
    public static AuditEntry Container(Guid workspaceId, Guid dockerHostId, string action, string container, string? project) =>
        new(workspaceId, AuditCategory.Docker, action, AuditOutcome.Succeeded, ContainerTargetType,
            $"{ContainerTargetType}{Separator}{dockerHostId}{Separator}{container}", container,
            Details: new Dictionary<string, object?> { [ProjectDetail] = project });

    /// <summary>An image deleted: target <c>DockerImage/&lt;hostId&gt;/&lt;id&gt;</c>; details: its tags.</summary>
    public static AuditEntry ImageDelete(Guid workspaceId, Guid dockerHostId, string image, IReadOnlyList<string> tags) =>
        new(workspaceId, AuditCategory.Docker, AuditActions.DockerImageDelete, AuditOutcome.Succeeded, ImageTargetType,
            $"{ImageTargetType}{Separator}{dockerHostId}{Separator}{image}", tags.FirstOrDefault() ?? image,
            Details: new Dictionary<string, object?> { [TagsDetail] = tags });

    /// <summary>A tag added to an image (moved from another image when it had it): target <c>DockerImage/&lt;hostId&gt;/&lt;id&gt;</c>; details: the tag.</summary>
    public static AuditEntry ImageTag(Guid workspaceId, Guid dockerHostId, string image, string reference) => ImageTagEntry(
        AuditActions.DockerImageTag, workspaceId, dockerHostId, image, reference);

    /// <summary>A tag removed from an image (the image keeps its other tags): target and details as <see cref="ImageTag"/>.</summary>
    public static AuditEntry ImageUntag(Guid workspaceId, Guid dockerHostId, string image, string reference) => ImageTagEntry(
        AuditActions.DockerImageUntag, workspaceId, dockerHostId, image, reference);

    private static AuditEntry ImageTagEntry(string action, Guid workspaceId, Guid dockerHostId, string image, string reference) =>
        new(workspaceId, AuditCategory.Docker, action, AuditOutcome.Succeeded, ImageTargetType,
            $"{ImageTargetType}{Separator}{dockerHostId}{Separator}{image}", reference,
            Details: new Dictionary<string, object?> { [TagDetail] = reference });

    /// <summary>Unused images removed: target <c>DockerHost/&lt;hostId&gt;</c>; details: how many, bytes reclaimed.</summary>
    public static AuditEntry ImagePrune(Guid workspaceId, Guid dockerHostId, string hostName, int deleted, long reclaimedBytes) =>
        new(workspaceId, AuditCategory.Docker, AuditActions.DockerImagePrune, AuditOutcome.Succeeded, HostTargetType,
            $"{HostTargetType}{Separator}{dockerHostId}", hostName,
            Details: new Dictionary<string, object?> { [DeletedDetail] = deleted, [ReclaimedBytesDetail] = reclaimedBytes });

    /// <summary>Build cache removed: target <c>DockerHost/&lt;hostId&gt;</c>; details: how many entries, bytes reclaimed.</summary>
    public static AuditEntry BuildCachePrune(Guid workspaceId, Guid dockerHostId, string hostName, int deleted, long reclaimedBytes) =>
        new(workspaceId, AuditCategory.Docker, AuditActions.DockerBuildCachePrune, AuditOutcome.Succeeded, HostTargetType,
            $"{HostTargetType}{Separator}{dockerHostId}", hostName,
            Details: new Dictionary<string, object?> { [DeletedDetail] = deleted, [ReclaimedBytesDetail] = reclaimedBytes });

    /// <summary>A network deleted (alone or by "remove unused"): target <c>DockerNetwork/&lt;hostId&gt;/&lt;name&gt;</c>; details: id, project.</summary>
    public static AuditEntry NetworkDelete(Guid workspaceId, Guid dockerHostId, string network, string id, string? project) =>
        new(workspaceId, AuditCategory.Docker, AuditActions.DockerNetworkDelete, AuditOutcome.Succeeded, NetworkTargetType,
            $"{NetworkTargetType}{Separator}{dockerHostId}{Separator}{network}", network,
            Details: new Dictionary<string, object?> { [NetworkIdDetail] = id, [ProjectDetail] = project });
}
