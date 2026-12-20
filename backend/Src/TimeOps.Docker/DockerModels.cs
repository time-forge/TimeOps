namespace TimeOps.Docker;

/// <summary>What a check found on the host. <see cref="UsesSudo"/>: the login user reaches the daemon only through <c>sudo -n</c>.</summary>
public sealed record DockerVersions(string DockerVersion, string ComposeVersion, bool UsesSudo);

/// <summary>What <c>compose config</c> accepted: the service names and the images (never the resolved config).</summary>
public sealed record ComposePlan(IReadOnlyList<string> Services, IReadOnlyList<string> Images);

/// <summary>
/// One container of a project (<c>compose ps --all</c>). <see cref="Health"/> is empty without a health check.
/// <see cref="Ports"/>: compose's <c>Publishers</c>, published and exposed ones. <see cref="Networks"/>: the networks it is
/// attached to (compose's <c>Networks</c>), built-in ones (<c>bridge</c>, <c>host</c>, <c>none</c>) left out, sorted.
/// </summary>
public sealed record ContainerInfo(string Service, string Name, string Image, string State, string Health, string Status)
{
    public IReadOnlyList<PortInfo> Ports { get; init; } = [];

    public IReadOnlyList<string> Networks { get; init; } = [];
}

/// <summary>
/// A container port. <see cref="HostPort"/> is null when the port is only exposed (compose prints 0);
/// <see cref="HostIp"/> is empty then.
/// </summary>
public sealed record PortInfo(string HostIp, int? HostPort, int ContainerPort, string Protocol);

public enum PlannedKind
{
    Container,
    Network,
    Volume,

    /// <summary>A service's image to pull (the name is the service).</summary>
    Image,
}

/// <summary>What an apply would do to one object, as <c>compose up --dry-run</c> reports it (strongest action wins).</summary>
public enum PlannedAction
{
    /// <summary>Running already with the same configuration.</summary>
    Unchanged,

    /// <summary>Exists but stopped: started again.</summary>
    Start,

    Pull,
    Create,

    /// <summary>Removed and created again (the service is interrupted).</summary>
    Recreate,

    /// <summary>No longer in the file: stopped and removed (<c>--remove-orphans</c>).</summary>
    Remove,
}

/// <summary>One object a plan would touch; <see cref="Service"/> is derived from the container name when compose named it.</summary>
public sealed record PlannedChange(PlannedKind Kind, string Name, string? Service, PlannedAction Action);

/// <summary>A compose project on the daemon (<c>compose ls --all</c>): its status and config files as compose reports them.</summary>
public sealed record ComposeProjectInfo(string Name, string Status, string ConfigFiles);

public enum DockerFailure
{
    /// <summary>No <c>docker</c> command on the host.</summary>
    DockerMissing,

    /// <summary>The login user cannot reach the daemon, neither directly nor with <c>sudo -n</c>.</summary>
    NoDaemonAccess,

    /// <summary>No <c>docker compose</c> plugin.</summary>
    ComposeMissing,

    /// <summary>Writing the compose file into the project directory failed.</summary>
    WriteFailed,

    /// <summary>A project of that name exists on the host and was not started from TimeOps' file.</summary>
    ForeignProject,

    /// <summary>A docker command failed (its exit code and last error line in the message).</summary>
    CommandFailed,

    /// <summary>
    /// The daemon has no address range left for a new network (Docker's default pools hold about 30 networks; every compose
    /// project adds one). Fixed on the host: prune unused networks or configure smaller <c>default-address-pools</c>.
    /// </summary>
    AddressPoolsExhausted,

    /// <summary>No container of that name or id on the host.</summary>
    ContainerMissing,

    /// <summary>The container exists but does not run (exec needs a running container).</summary>
    ContainerNotRunning,

    /// <summary>The daemon's API is older than <see cref="DockerApiConnection.MinApiVersion"/>.</summary>
    ApiTooOld,

    /// <summary>The output could not be read (an unexpected docker version).</summary>
    UnreadableOutput,

    /// <summary>The proxy's route directory is not writable by the login user (created as root) and <c>sudo -n</c> could not fix it.</summary>
    ProxyDirectoryUnwritable,

    /// <summary>The proxy's ACME store could not be moved aside (root-owned, no <c>sudo -n</c>).</summary>
    ProxyAcmeUnwritable,
}

/// <summary>
/// A docker operation failed. The engine never puts the compose file in the message; a failing command's last stderr line
/// is quoted (docker's own text, which may echo a line of the file, as the run log does).
/// </summary>
public sealed class DockerCommandException(DockerFailure failure, string message) : Exception(message)
{
    public DockerFailure Failure { get; } = failure;
}

/// <summary>What to read of a container's log: the last <see cref="TailLines"/>, optionally since <see cref="SinceSeconds"/> ago.</summary>
public sealed record ContainerLogOptions(int TailLines, int? SinceSeconds, bool Timestamps);

/// <summary>A container's log text; <see cref="Truncated"/> = longer than <see cref="DockerClient.MaxLogBytes"/>, the start was cut.</summary>
public sealed record ContainerLog(string Text, bool Truncated);

/// <summary>A Docker volume. <see cref="ComposeVolume"/>: its key in the compose file (label), when compose created it.</summary>
public sealed record VolumeInfo(string Name, string Driver, string? Mountpoint, DateTime? CreatedAt, string? Project, string? ComposeVolume);

/// <summary>A mount of a container: <see cref="Type"/> <c>volume</c> (<see cref="Name"/> set) or <c>bind</c> (<see cref="Source"/> = host path).</summary>
public sealed record ContainerMount(string Type, string? Name, string? Source, string Destination, bool ReadOnly)
{
    public const string VolumeType = "volume";
    public const string BindType = "bind";
}

/// <summary>A container of a compose project and its mounts (running or not).</summary>
public sealed record ProjectContainerMounts(string Container, string Service, IReadOnlyList<ContainerMount> Mounts);

public enum VolumeRemoval
{
    Removed,
    NotFound,
    /// <summary>A container (running or stopped) still uses it: Docker refuses.</summary>
    InUse,
}

/// <summary>A container of the host (any, running or not). <see cref="Project"/> / <see cref="Service"/>: its compose labels.</summary>
public sealed record HostContainer(
    string Id,
    string Name,
    string Image,
    string ImageId,
    string State,
    string Status,
    DateTime? CreatedAt,
    string? Project,
    string? Service,
    IReadOnlyList<PortInfo> Ports);

/// <summary>An image of the host. <see cref="Tags"/> empty = untagged; <see cref="Labels"/> as written at build time (empty = none).</summary>
public sealed record HostImage(string Id, IReadOnlyList<string> Tags, long SizeBytes, DateTime? CreatedAt, IReadOnlyDictionary<string, string> Labels);

public enum ContainerAction
{
    Start,
    Stop,
    Restart,
}

public enum ContainerActionResult
{
    Done,
    /// <summary>Already started (start) or stopped (stop): nothing to do.</summary>
    AlreadyDone,
    NotFound,
}

public enum ContainerRemoval
{
    Removed,
    NotFound,
}

public enum ImageRemoval
{
    Removed,
    NotFound,
    /// <summary>A container (running or stopped) uses it: Docker refuses.</summary>
    InUse,
}

/// <summary>What an image prune removed: <see cref="Deleted"/> images, <see cref="ReclaimedBytes"/> freed.</summary>
public sealed record ImagePrune(int Deleted, long ReclaimedBytes);

/// <summary>
/// One sample of a container's CPU and memory, computed as <c>docker stats</c> does. <see cref="MemoryUsedBytes"/>: usage
/// without the inactive page cache; <see cref="MemoryLimitBytes"/>: the container's limit, else the host's memory (Docker
/// reports that for an unlimited container); null only when Docker reports none.
/// </summary>
public sealed record ContainerStats(double CpuPercent, long MemoryUsedBytes, long? MemoryLimitBytes, DateTime ReadAt);

/// <summary>
/// One container's inspect, without what may hold secrets: environment, command, entrypoint, arguments and health-check
/// output are never read. <see cref="NanoCpus"/> / <see cref="MemoryLimitBytes"/>: null when unlimited.
/// </summary>
public sealed record ContainerDetails(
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
    string RestartPolicy,
    int RestartMaxRetries,
    string? HealthStatus,
    int? HealthFailingStreak,
    long? MemoryLimitBytes,
    long? NanoCpus,
    IReadOnlyList<PortInfo> Ports,
    IReadOnlyList<ContainerMount> Mounts,
    IReadOnlyList<ContainerNetworkEndpoint> Networks,
    IReadOnlyDictionary<string, string> Labels);

/// <summary>A container's place on a network: its address there and the names it answers to.</summary>
public sealed record ContainerNetworkEndpoint(string Network, string? IpAddress, IReadOnlyList<string> Aliases);

/// <summary>A network of the host with the containers attached (from the container list).</summary>
public sealed record HostNetwork(
    string Id,
    string Name,
    string Driver,
    string Scope,
    bool Internal,
    DateTime? CreatedAt,
    IReadOnlyList<string> Subnets,
    IReadOnlyDictionary<string, string> Labels,
    IReadOnlyList<HostNetworkMember> Containers);

public sealed record HostNetworkMember(string Container, string? IpAddress);

public enum NetworkRemoval
{
    Removed,
    NotFound,
    /// <summary>Containers are attached ("active endpoints"): Docker refuses.</summary>
    InUse,
    /// <summary>A built-in network (<c>bridge</c>, <c>host</c>, <c>none</c>): Docker refuses.</summary>
    Predefined,
}

/// <summary>The daemon's facts (<c>/info</c>); <see cref="DataRoot"/> = <c>DockerRootDir</c>.</summary>
public sealed record DaemonInfo(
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
    int Images,
    IReadOnlyList<AddressPool> AddressPools);

/// <summary>One kind of Docker's disk use: how many (<see cref="Active"/> in use), their size, what removing the unused frees.</summary>
public sealed record UsageKind(int Count, int Active, long SizeBytes, long ReclaimableBytes);

/// <summary>Docker's disk use; <see cref="Volumes"/> null when not measured.</summary>
public sealed record DiskUsage(UsageKind Images, UsageKind Containers, UsageKind? Volumes, UsageKind BuildCache);

public sealed record BuildCachePrune(int Deleted, long ReclaimedBytes);

/// <summary>
/// An image's details as inspect reports them, without its environment, command or entrypoint.
/// <see cref="ExposedPorts"/> as <c>80/tcp</c>; <see cref="Layers"/> the number of filesystem layers.
/// </summary>
public sealed record HostImageDetail(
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
    IReadOnlyDictionary<string, string> Labels);
