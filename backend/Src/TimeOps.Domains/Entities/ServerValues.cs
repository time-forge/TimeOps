namespace TimeOps.Domains.Entities;

public enum ServerStatus
{
    /// <summary>Saved, not sampled yet.</summary>
    Unverified,
    Ready,
    /// <summary>Reachable, but something needs attention (unsupported distribution, host key changed, unreadable metrics).</summary>
    Warning,
    Unreachable,
}

public sealed record ServerPartition(string Name, long SizeBytes, string? MountPoint, string? FsType);

/// <summary>A block device (mounted or not); kind "ssd" | "hdd" | "unknown".</summary>
public sealed record ServerDisk(
    string Name,
    long SizeBytes,
    string Kind,
    string? Model,
    string? MountPoint,
    string? FsType,
    IReadOnlyList<ServerPartition> Partitions);

/// <summary>Usage of one mounted filesystem.</summary>
public sealed record ServerFilesystem(string MountPoint, string Device, string FsType, long TotalBytes, long UsedBytes);

/// <summary>What the machine is; stored as JSON on the server row (bounded text column).</summary>
public sealed record ServerFacts(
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
    IReadOnlyList<ServerDisk>? Disks)
{
    /// <summary>Bound of the JSON column: up to 32 disks × 32 partitions with 200-character values fit.</summary>
    public const int JsonMaxLength = 32000;
}

/// <summary>One metrics sample's values; the latest is stored as JSON on the server row, history in samples.</summary>
public sealed record ServerMetrics(
    double CpuPercent,
    double Load1,
    double Load5,
    double Load15,
    long MemoryUsedBytes,
    long MemoryTotalBytes,
    long DiskUsedBytes,
    long DiskTotalBytes,
    long UptimeSeconds,
    IReadOnlyList<ServerFilesystem>? Filesystems)
{
    /// <summary>Bound of the latest-metrics JSON column: up to 32 filesystems with 200-character values fit.</summary>
    public const int JsonMaxLength = 16000;
}
