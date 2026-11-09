using TimeOps.EfCore.Extensions.Entities;

namespace TimeOps.Domains.Entities;

/// <summary>History of a server's metrics (child of <see cref="Server"/>, pruned after the retention window).</summary>
public sealed class ServerMetricSample : Entity<Guid>
{
    public ServerMetricSample(Guid workspaceId, Guid serverId, ServerMetrics metrics, DateTime sampledAt)
        : base(Guid.CreateVersion7())
    {
        WorkspaceId = workspaceId;
        ServerId = serverId;
        SampledAt = sampledAt;
        CpuPercent = metrics.CpuPercent;
        Load1 = metrics.Load1;
        Load5 = metrics.Load5;
        Load15 = metrics.Load15;
        MemoryUsedBytes = metrics.MemoryUsedBytes;
        MemoryTotalBytes = metrics.MemoryTotalBytes;
        DiskUsedBytes = metrics.DiskUsedBytes;
        DiskTotalBytes = metrics.DiskTotalBytes;
        UptimeSeconds = metrics.UptimeSeconds;
    }

    private ServerMetricSample()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid ServerId { get; private set; }

    public DateTime SampledAt { get; private set; }

    public double CpuPercent { get; private set; }

    public double Load1 { get; private set; }

    public double Load5 { get; private set; }

    public double Load15 { get; private set; }

    public long MemoryUsedBytes { get; private set; }

    public long MemoryTotalBytes { get; private set; }

    public long DiskUsedBytes { get; private set; }

    public long DiskTotalBytes { get; private set; }

    public long UptimeSeconds { get; private set; }

    /// <summary>History keeps the "/" totals only; per-filesystem usage is on the latest sample (server row).</summary>
    public ServerMetrics ToMetrics() =>
        new(CpuPercent, Load1, Load5, Load15, MemoryUsedBytes, MemoryTotalBytes, DiskUsedBytes, DiskTotalBytes, UptimeSeconds, null);
}
