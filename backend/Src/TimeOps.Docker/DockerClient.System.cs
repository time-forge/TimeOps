using System.Text.Json;

namespace TimeOps.Docker;

/// <summary>
/// The daemon's facts (<c>/info</c>), its disk use by kind (<c>/system/df</c>, volumes only when asked: measuring them
/// can take minutes) and build cache removal. Reclaimable sizes follow Docker's own <c>system df</c>.
/// </summary>
public sealed partial class DockerApiSession
{
    private const string DiskUsagePath = "/system/df?type=image&type=container&type=build-cache";
    private const string VolumeTypeQuery = "&type=volume";
    private const string BuildPrunePath = "/build/prune?all=true";
    private const string RunningState = "running";
    /// <summary>Docker's "not computed" size.</summary>
    private const long UnknownSize = -1;

    /// <summary>The daemon's facts and its default address pools (empty = none configured).</summary>
    public async Task<DaemonInfo> DaemonInfoAsync(CancellationToken ct)
    {
        var response = await _client.SendApiAsync(_connection, Get, $"{DockerApiConnection.ApiPrefix}{InfoPath}", null, ct);
        DockerClient.EnsureApiOk(response, DockerClient.Operations.Info);
        var body = JsonSerializer.Deserialize<DaemonInfoBody>(response.Body, Json) ?? throw DockerClient.ApiUnreadable(DockerClient.Operations.Info);
        return new DaemonInfo(body.ServerVersion ?? "", body.OperatingSystem ?? "", body.KernelVersion ?? "", body.Driver ?? "",
            body.DockerRootDir ?? "", body.NCPU ?? 0, body.MemTotal ?? 0, body.ContainersRunning ?? 0, body.ContainersPaused ?? 0,
            body.ContainersStopped ?? 0, body.Images ?? 0,
            [.. (body.DefaultAddressPools ?? []).Where(p => p.Base is { Length: > 0 } && p.Size is > 0).Select(p => new AddressPool(p.Base!, p.Size!.Value))]);
    }

    /// <summary>Docker's disk use by kind; <see cref="DiskUsage.Volumes"/> null unless <paramref name="volumes"/>.</summary>
    public async Task<DiskUsage> DiskUsageAsync(bool volumes, CancellationToken ct)
    {
        var response = await _client.SendApiAsync(_connection, Get,
            $"{DockerApiConnection.ApiPrefix}{DiskUsagePath}{(volumes ? VolumeTypeQuery : "")}", null, ct);
        DockerClient.EnsureApiOk(response, DockerClient.Operations.DiskUsage);
        var body = JsonSerializer.Deserialize<SystemDfBody>(response.Body, Json) ?? throw DockerClient.ApiUnreadable(DockerClient.Operations.DiskUsage);

        var images = body.Images ?? [];
        var imagesSize = body.LayersSize ?? images.Sum(i => Math.Max(i.Size ?? 0, 0));
        var imagesUsed = images.Where(i => i.Containers is > 0 && i.Size is >= 0 && i.SharedSize is >= 0).Sum(i => i.Size!.Value - i.SharedSize!.Value);
        var containers = body.Containers ?? [];
        var cache = body.BuildCache ?? [];
        UsageKind? volumeUsage = null;
        if (volumes)
        {
            var list = body.Volumes ?? [];
            var measured = list.Where(v => v.UsageData?.Size is > UnknownSize).ToList();
            volumeUsage = new UsageKind(list.Count, list.Count(v => v.UsageData?.RefCount is > 0),
                measured.Sum(v => v.UsageData!.Size!.Value), measured.Where(v => v.UsageData!.RefCount is 0).Sum(v => v.UsageData!.Size!.Value));
        }
        return new DiskUsage(
            new UsageKind(images.Count, images.Count(i => i.Containers is > 0), imagesSize, Math.Max(imagesSize - imagesUsed, 0)),
            new UsageKind(containers.Count, containers.Count(c => c.State == RunningState), containers.Sum(c => Math.Max(c.SizeRw ?? 0, 0)),
                containers.Where(c => c.State != RunningState).Sum(c => Math.Max(c.SizeRw ?? 0, 0))),
            volumeUsage,
            new UsageKind(cache.Count, cache.Count(c => c.InUse == true), cache.Where(c => c.Shared != true).Sum(c => Math.Max(c.Size ?? 0, 0)),
                cache.Where(c => c.Shared != true && c.InUse != true).Sum(c => Math.Max(c.Size ?? 0, 0))));
    }

    /// <summary>Removes every build cache entry not in use (<c>docker builder prune -a</c>).</summary>
    public async Task<BuildCachePrune> PruneBuildCacheAsync(CancellationToken ct)
    {
        var response = await _client.SendApiAsync(_connection, Post, $"{DockerApiConnection.ApiPrefix}{BuildPrunePath}", null, ct);
        DockerClient.EnsureApiOk(response, DockerClient.Operations.BuildCachePrune);
        var body = JsonSerializer.Deserialize<BuildPruneBody>(response.Body, Json) ?? throw DockerClient.ApiUnreadable(DockerClient.Operations.BuildCachePrune);
        return new BuildCachePrune(body.CachesDeleted?.Count ?? 0, body.SpaceReclaimed ?? 0);
    }

    private sealed record DaemonInfoBody(string? ServerVersion, string? OperatingSystem, string? KernelVersion, string? Driver, string? DockerRootDir,
        int? NCPU, long? MemTotal, int? ContainersRunning, int? ContainersPaused, int? ContainersStopped, int? Images, List<PoolBody>? DefaultAddressPools);

    private sealed record SystemDfBody(long? LayersSize, List<DfImage>? Images, List<DfContainer>? Containers, List<DfVolume>? Volumes,
        List<DfBuildCache>? BuildCache);

    private sealed record DfImage(long? Size, long? SharedSize, int? Containers);

    private sealed record DfContainer(string? State, long? SizeRw);

    private sealed record DfVolume(DfVolumeUsage? UsageData);

    private sealed record DfVolumeUsage(long? Size, int? RefCount);

    private sealed record DfBuildCache(long? Size, bool? InUse, bool? Shared);

    private sealed record BuildPruneBody(List<string>? CachesDeleted, long? SpaceReclaimed);
}
