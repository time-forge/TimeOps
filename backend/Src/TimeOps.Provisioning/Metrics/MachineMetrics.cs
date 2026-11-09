namespace TimeOps.Provisioning.Metrics;

/// <summary>Usage of one mounted filesystem (bytes).</summary>
public sealed record FilesystemUsage(string MountPoint, string Device, string FsType, long TotalBytes, long UsedBytes);

/// <summary>One sample of a machine's load. Sizes in bytes; CPU 0–100 over a 1 s window.</summary>
public sealed record MachineMetrics(
    double CpuPercent,
    double Load1,
    double Load5,
    double Load15,
    long MemoryUsedBytes,
    long MemoryTotalBytes,
    long DiskUsedBytes,
    long DiskTotalBytes,
    long UptimeSeconds,
    IReadOnlyList<FilesystemUsage> Filesystems);
