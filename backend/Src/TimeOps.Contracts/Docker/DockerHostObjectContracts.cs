namespace TimeOps.Contracts.Docker;

/// <summary>Who owns a container, image or volume of a Docker host (by its compose project label).</summary>
public enum DockerManagedKind
{
    /// <summary>No compose project: made by hand or by another tool.</summary>
    None,
    /// <summary>A Docker application of this workspace (<c>AppId</c>, <c>AppName</c>).</summary>
    App,
    /// <summary>The host's proxy (a system application).</summary>
    Proxy,
    /// <summary>TimeOps itself (project <c>timeops</c>): protected.</summary>
    Instance,
    /// <summary>A compose project TimeOps does not manage (<c>Project</c>).</summary>
    Project,
}

public sealed record DockerManagedBy(DockerManagedKind Kind, Guid? AppId, string? AppName, string? Project);

/// <summary>A container of the host, running or not. <paramref name="State"/>: Docker's (<c>running</c>, <c>exited</c>, …).</summary>
public sealed record DockerHostContainerResponse(
    string Id,
    string Name,
    string Image,
    string ImageId,
    string State,
    string Status,
    DateTime? CreatedAt,
    IReadOnlyList<DockerPortResponse> Ports,
    string? Project,
    string? Service,
    DockerManagedBy ManagedBy);

public sealed record DockerHostContainerListResponse(IReadOnlyList<DockerHostContainerResponse> Items);

public enum DockerContainerAction
{
    Start,
    Stop,
    Restart,
}

/// <summary>Runs <paramref name="Action"/> on each container, in the order given (an application passes dependency order).</summary>
public sealed record DockerContainerActionRequest(DockerContainerAction Action, IReadOnlyList<string> Containers);

/// <summary>Removes a container, running or not; its named volumes stay.</summary>
public sealed record DeleteDockerContainerRequest(string Name);

/// <param name="Tags">Empty = untagged.</param>
/// <param name="Containers">The containers (running or stopped) using it.</param>
public sealed record DockerImageResponse(string Id, IReadOnlyList<string> Tags, long SizeBytes, DateTime? CreatedAt, IReadOnlyList<string> Containers);

public sealed record DockerImageListResponse(IReadOnlyList<DockerImageResponse> Items);

/// <summary>Removes an image by id (<c>sha256:…</c>), every tag of it.</summary>
public sealed record DeleteDockerImageRequest(string Id);

/// <summary>What "Remove unused images" removed.</summary>
public sealed record DockerImagePruneResponse(int Deleted, long ReclaimedBytes);
