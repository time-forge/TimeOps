namespace TimeOps.Provisioning.Facts;

public static class DiskKinds
{
    public const string Ssd = "ssd";
    public const string Hdd = "hdd";
    public const string Unknown = "unknown";
}

/// <summary>A partition of a <see cref="MachineDisk"/>; <see cref="MountPoint"/> null when not mounted.</summary>
public sealed record MachinePartition(string Name, long SizeBytes, string? MountPoint, string? FsType);

/// <summary>
/// A physical (or virtual) block device from <c>/sys/block</c>, mounted or not: shows the whole picture, e.g. a
/// 75 GB SSD that is not mounted while the machine runs a rescue system.
/// </summary>
public sealed record MachineDisk(
    string Name,
    long SizeBytes,
    string Kind,
    string? Model,
    string? MountPoint,
    string? FsType,
    IReadOnlyList<MachinePartition> Partitions);

public static class CpuArchitectures
{
    public const string Amd64 = "amd64";
    public const string Arm64 = "arm64";
}

/// <summary>What a machine is: rarely changes. Sizes in bytes; tool versions null when not installed.</summary>
public sealed record MachineFacts(
    bool IsLinux,
    string Hostname,
    string Os,
    string OsId,
    string OsVersion,
    string Kernel,
    string Arch,
    string CpuModel,
    int CpuCores,
    long MemoryTotalBytes,
    long DiskTotalBytes,
    string? K3sVersion,
    string? DockerVersion,
    IReadOnlyList<MachineDisk> Disks)
{
    /// <summary>Distributions the built-in profiles support (roadmap 5.3 "supports").</summary>
    public static readonly IReadOnlySet<string> SupportedDistributions = new HashSet<string>(StringComparer.Ordinal) { "ubuntu", "debian" };

    public bool IsSupportedDistribution => IsLinux && SupportedDistributions.Contains(OsId);
}
