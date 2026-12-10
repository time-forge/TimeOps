using FluentResults;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Services;
using TimeOps.Contracts.Docker;
using TimeOps.Docker;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Docker;

namespace TimeOps.Infra.Services.Docker;

/// <summary>
/// A Docker host's overview over its SSH session (Docker API: <c>/info</c>, <c>/system/df</c> without volumes unless
/// asked) and the server's latest monitoring sample for the disk (no extra remote command); build cache removal.
/// </summary>
public sealed class DockerHostOverviewService(
    IDockerHostRepository hosts,
    IDockerAppRepository apps,
    IServerRepository servers,
    DockerHostSessions sessions,
    IAuditService audit) : IDockerHostOverviewService
{
    private const string RootMount = "/";

    public async Task<Result<DockerHostOverviewResponse>> GetAsync(Guid workspaceId, Guid dockerHostId, bool volumes, CancellationToken ct)
    {
        var host = await hosts.FindAsync(workspaceId, dockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(dockerHostId);
        var server = await servers.FindAsync(workspaceId, host.ServerId, ct);
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            await using var api = await session.Client.OpenApiSessionAsync(ct);
            var info = await api.DaemonInfoAsync(ct);
            var usage = await api.DiskUsageAsync(volumes, ct);
            DockerAddressPoolsResponse? pools = null;
            try
            {
                var networks = await api.ListNetworksAsync(ct);
                var counted = DockerAddressPools.Usage(info.AddressPools, networks.Select(n => n.Subnets));
                pools = new DockerAddressPoolsResponse(counted.Configured, counted.Subnets, counted.Used);
            }
            catch (DockerCommandException)
            {
                // The pools are a hint: an unreadable network list never hides the overview.
            }
            var volumeUsage = usage.Volumes is { } measured
                ? Usage(DockerUsageKind.Volumes, measured)
                : new DockerUsageResponse(DockerUsageKind.Volumes, (await api.ListVolumesAsync(null, ct)).Count, 0, null, null);
            return new DockerHostOverviewResponse(
                host.ServerId,
                new DockerDaemonResponse(info.Version, info.Os, info.Kernel, info.StorageDriver, info.DataRoot, info.Cpus, info.MemoryBytes,
                    info.ContainersRunning, info.ContainersPaused, info.ContainersStopped, info.Images),
                pools,
                [Usage(DockerUsageKind.Images, usage.Images), Usage(DockerUsageKind.Containers, usage.Containers), volumeUsage,
                    Usage(DockerUsageKind.BuildCache, usage.BuildCache)],
                Disk(server, info.DataRoot));
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
    }

    public async Task<Result<DockerBuildCachePruneResponse>> PruneBuildCacheAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct)
    {
        var host = await hosts.FindAsync(workspaceId, dockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(dockerHostId);
        // A run may be building: its cache stays until it ends.
        if (await apps.FindActiveRunOnHostAsync(workspaceId, dockerHostId, ct) is { } active)
            return DockerAppErrors.HostBusy(active.AppName, active.Mode.ToString().ToLowerInvariant());
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            await using var api = await session.Client.OpenApiSessionAsync(ct);
            var pruned = await api.PruneBuildCacheAsync(ct);
            await audit.RecordAsync(DockerAudit.BuildCachePrune(workspaceId, dockerHostId, host.Name, pruned.Deleted, pruned.ReclaimedBytes), ct);
            return new DockerBuildCachePruneResponse(pruned.Deleted, pruned.ReclaimedBytes);
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
    }

    private static DockerUsageResponse Usage(string kind, UsageKind usage) =>
        new(kind, usage.Count, usage.Active, usage.SizeBytes, usage.ReclaimableBytes);

    /// <summary>The sampled filesystem holding <paramref name="dataRoot"/>: the longest mount point that is a path prefix of it.</summary>
    private static DockerHostDiskResponse? Disk(Server? server, string dataRoot)
    {
        if (server?.LatestMetrics?.Filesystems is not { Count: > 0 } filesystems || server.LatestMetricsAt is not { } sampledAt) return null;
        var path = dataRoot.Length > 0 ? dataRoot : RootMount;
        var match = filesystems
            .Where(f => Contains(f.MountPoint, path))
            .MaxBy(f => f.MountPoint.TrimEnd('/').Length);
        return match is null ? null : new DockerHostDiskResponse(match.MountPoint, match.TotalBytes, match.UsedBytes, sampledAt);
    }

    private static bool Contains(string mountPoint, string path)
    {
        var mount = mountPoint.TrimEnd('/');
        return mount.Length == 0 || path == mount || path.StartsWith(mount + RootMount, StringComparison.Ordinal);
    }
}
