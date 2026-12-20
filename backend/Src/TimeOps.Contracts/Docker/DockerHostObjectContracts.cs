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
    /// <summary>Docker itself: its built-in networks (<c>bridge</c>, <c>host</c>, <c>none</c>).</summary>
    Docker,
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

/// <summary>One container to read (name or id).</summary>
public sealed record GetDockerContainerRequest(string Container);

/// <summary>A container's restart policy (<c>no</c>, <c>always</c>, <c>unless-stopped</c>, <c>on-failure</c>).</summary>
public sealed record DockerRestartPolicyResponse(string Name, int MaximumRetryCount);

/// <summary>The container's health check, when it has one: <c>starting</c>, <c>healthy</c>, <c>unhealthy</c>.</summary>
public sealed record DockerContainerHealthResponse(string Status, int FailingStreak);

/// <summary>A mount: <paramref name="Type"/> <c>volume</c> (<paramref name="Name"/>), <c>bind</c> (<paramref name="Source"/> = host path) or <c>tmpfs</c>.</summary>
public sealed record DockerContainerMountResponse(string Type, string? Name, string? Source, string Destination, bool ReadOnly);

/// <summary>
/// One sample of a running container (spec 2026-12-20-docker-app-resource-view-design): CPU as <c>docker stats</c> shows it
/// (100 = one full CPU), memory without the inactive page cache. <paramref name="MemoryLimitBytes"/>: null = no limit.
/// </summary>
public sealed record DockerContainerStatsResponse(string Container, double CpuPercent, long MemoryUsedBytes, long? MemoryLimitBytes, DateTime ReadAt);

/// <summary>The running containers of a Docker application (from its stored snapshot), each read at most every 15 s.</summary>
public sealed record DockerAppStatsResponse(IReadOnlyList<DockerContainerStatsResponse> Containers);

public sealed record DockerContainerNetworkResponse(string Name, string? IpAddress, IReadOnlyList<string> Aliases);

/// <summary>
/// One container in detail (Docker's inspect). Environment variables, command, entrypoint, arguments and health-check
/// output are never read: they may hold secrets. <paramref name="ExitCode"/>: only for an exited container.
/// <paramref name="MemoryLimitBytes"/> / <paramref name="NanoCpus"/>: null = no limit.
/// </summary>
public sealed record DockerContainerDetailResponse(
    string Id,
    string Name,
    string Image,
    string ImageId,
    string State,
    int? ExitCode,
    int RestartCount,
    DateTime? CreatedAt,
    DateTime? StartedAt,
    DateTime? FinishedAt,
    DockerRestartPolicyResponse RestartPolicy,
    DockerContainerHealthResponse? Health,
    long? MemoryLimitBytes,
    long? NanoCpus,
    IReadOnlyList<DockerPortResponse> Ports,
    IReadOnlyList<DockerContainerMountResponse> Mounts,
    IReadOnlyList<DockerContainerNetworkResponse> Networks,
    IReadOnlyDictionary<string, string> Labels,
    string? Project,
    string? Service,
    DockerManagedBy ManagedBy);

public sealed record DockerNetworkMemberResponse(string Container, string? IpAddress);

/// <summary>
/// A network of the host and the containers attached to it (running or not). <paramref name="Protected"/>: never deleted
/// (Docker's built-in networks, TimeOps' own); <paramref name="Unused"/>: no container attached and not protected, so
/// "Remove unused networks" deletes it.
/// </summary>
public sealed record DockerHostNetworkResponse(
    string Id,
    string Name,
    string Driver,
    string Scope,
    bool Internal,
    DateTime? CreatedAt,
    IReadOnlyList<string> Subnets,
    DockerManagedBy ManagedBy,
    IReadOnlyList<DockerNetworkMemberResponse> Containers,
    bool Unused,
    bool Protected);

/// <summary>
/// How much of the daemon's default address pools is used: <paramref name="Subnets"/> networks fit, <paramref name="Used"/>
/// networks have a subnet from them. <paramref name="Configured"/> false = Docker's built-in pools (31 subnets).
/// </summary>
public sealed record DockerAddressPoolsResponse(bool Configured, int Subnets, int Used);

/// <param name="AddressPools">Null when the daemon's info could not be read.</param>
public sealed record DockerHostNetworkListResponse(IReadOnlyList<DockerHostNetworkResponse> Items, DockerAddressPoolsResponse? AddressPools);

/// <summary>Removes a network by id; refused for a protected network or one with containers attached.</summary>
public sealed record DeleteDockerNetworkRequest(string Id);

/// <summary>What "Remove unused networks" removed (names).</summary>
public sealed record DockerNetworkPruneResponse(IReadOnlyList<string> Deleted);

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
/// <param name="Labels">The image's labels (its config's, as built); an image TimeOps built has <c>io.timeops.build</c> (the build id).</param>
public sealed record DockerImageResponse(string Id, IReadOnlyList<string> Tags, long SizeBytes, DateTime? CreatedAt, IReadOnlyList<string> Containers,
    IReadOnlyDictionary<string, string> Labels);

public sealed record DockerImageListResponse(IReadOnlyList<DockerImageResponse> Items);

/// <summary>Removes an image by id (<c>sha256:…</c>), every tag of it.</summary>
public sealed record DeleteDockerImageRequest(string Id);

/// <summary>An image by id (<c>sha256:…</c>), for reading it.</summary>
public sealed record GetDockerImageRequest(string Id);

/// <summary>A tag to add to an image, or to remove from it: <c>[registry[:port]/]name:tag</c>.</summary>
public sealed record DockerImageTagRequest(string Reference);

/// <summary>
/// One image as inspect reports it, never its environment, command or entrypoint (a Dockerfile <c>ENV</c> may hold a
/// value). <see cref="ExposedPorts"/> as <c>80/tcp</c>; <see cref="Layers"/> the number of filesystem layers;
/// <see cref="Containers"/> the containers (running or stopped) made from it.
/// </summary>
public sealed record DockerImageDetailResponse(
    string Id,
    IReadOnlyList<string> Tags,
    IReadOnlyList<string> Digests,
    DateTime? CreatedAt,
    string Architecture,
    string? Variant,
    string Os,
    long SizeBytes,
    int Layers,
    IReadOnlyList<string> ExposedPorts,
    string? User,
    string? WorkingDirectory,
    IReadOnlyDictionary<string, string> Labels,
    IReadOnlyList<string> Containers);

/// <summary>What "Remove unused images" removed.</summary>
public sealed record DockerImagePruneResponse(int Deleted, long ReclaimedBytes);

/// <summary>The daemon's facts (<c>docker info</c>); <see cref="DataRoot"/> = Docker's data directory.</summary>
public sealed record DockerDaemonResponse(
    string Version,
    string Os,
    string Kernel,
    string StorageDriver,
    string DataRoot,
    int Cpus,
    long MemoryBytes,
    int ContainersRunning,
    int ContainersPaused,
    int ContainersStopped,
    int Images);

/// <summary>Kinds of Docker's disk use on the overview.</summary>
public static class DockerUsageKind
{
    public const string Images = "images";
    public const string Containers = "containers";
    public const string Volumes = "volumes";
    public const string BuildCache = "build_cache";
}

/// <summary>One kind of Docker's disk use; sizes null when not measured (volumes unless asked).</summary>
/// <param name="Kind">A <see cref="DockerUsageKind"/> value.</param>
/// <param name="Active">How many are in use (images used by a container, running containers, volumes used, cache in use).</param>
public sealed record DockerUsageResponse(string Kind, int Count, int Active, long? SizeBytes, long? ReclaimableBytes);

/// <summary>The server filesystem holding Docker's data, from the server's latest monitoring sample.</summary>
public sealed record DockerHostDiskResponse(string MountPoint, long TotalBytes, long UsedBytes, DateTime SampledAt);

/// <param name="AddressPools">Null when the daemon's pools could not be read.</param>
/// <param name="Disk">Null when the server has no monitoring sample yet.</param>
public sealed record DockerHostOverviewResponse(
    Guid ServerId,
    DockerDaemonResponse Daemon,
    DockerAddressPoolsResponse? AddressPools,
    IReadOnlyList<DockerUsageResponse> Usage,
    DockerHostDiskResponse? Disk);

public sealed record DockerBuildCachePruneResponse(int Deleted, long ReclaimedBytes);
