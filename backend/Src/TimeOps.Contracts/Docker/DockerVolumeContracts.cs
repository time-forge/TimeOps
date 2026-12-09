namespace TimeOps.Contracts.Docker;

/// <summary>
/// The volumes of a compose project on a Docker host; <paramref name="Project"/> null = every volume of the host.
/// <paramref name="Sizes"/>: also measure them (slow on large volumes).
/// </summary>
public sealed record DockerVolumeListRequest(string? Project, bool? Sizes);

/// <summary>Removes a Docker volume (its data is gone).</summary>
public sealed record DeleteDockerVolumeRequest(string Name);

/// <summary>A compose project's named volumes (kept ones included) and its containers' bind mounts.</summary>
public sealed record DockerVolumeListResponse(string? Project, IReadOnlyList<DockerVolumeResponse> Volumes, IReadOnlyList<DockerBindMountResponse> Binds);

/// <param name="Volume">Its key in the compose file (e.g. <c>data</c>); null when compose did not create it.</param>
/// <param name="Mountpoint">Where Docker keeps it on the host (root only).</param>
/// <param name="SizeBytes">Set when sizes were asked for and Docker reports one.</param>
/// <param name="Mounts">The containers (running or stopped) mounting it; empty for a volume kept after an uninstall.</param>
/// <param name="Deletable">No container uses it, and it is not TimeOps' own (its database).</param>
/// <param name="ManagedBy">Who owns it, by its compose project label.</param>
public sealed record DockerVolumeResponse(
    string Name,
    string? Volume,
    string Driver,
    DateTime? CreatedAt,
    string? Mountpoint,
    long? SizeBytes,
    IReadOnlyList<DockerVolumeMountResponse> Mounts,
    bool Deletable,
    DockerManagedBy ManagedBy);

public sealed record DockerVolumeMountResponse(string Service, string Container, string Destination, bool ReadOnly);

/// <summary>A host directory or file mounted into a container (<paramref name="Source"/> = the host path). Shown only, never removed.</summary>
public sealed record DockerBindMountResponse(string Service, string Container, string Source, string Destination, bool ReadOnly);
