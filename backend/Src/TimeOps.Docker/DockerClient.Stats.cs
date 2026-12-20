using System.Text.Json;
using System.Text.Json.Serialization;

namespace TimeOps.Docker;

/// <summary>
/// A container's CPU and memory through the Docker API (<c>GET /containers/{name}/stats?stream=false</c>: one sample,
/// Docker waits for a second reading so the CPU delta is real). Only the counters below are deserialized.
/// </summary>
public sealed partial class DockerApiSession
{
    private const string StatsSuffix = "/stats?stream=false";
    private const double Percent = 100.0;

    /// <summary>The container's stats; null when there is no such container.</summary>
    public async Task<ContainerStats?> ContainerStatsAsync(string container, CancellationToken ct)
    {
        if (!ContainerRef.IsValid(container)) throw new ArgumentException("Not a container name or id.", nameof(container));
        var response = await _client.SendApiAsync(_connection, Get,
            $"{DockerApiConnection.ApiPrefix}{ContainersPath}/{Uri.EscapeDataString(container)}{StatsSuffix}", null, ct);
        if (response.Status == 404) return null;
        DockerClient.EnsureApiOk(response, DockerClient.Operations.ContainerStats);
        var body = JsonSerializer.Deserialize<StatsBody>(response.Body, Json) ?? throw DockerClient.ApiUnreadable(DockerClient.Operations.ContainerStats);

        var cpu = body.CpuStats;
        var cpuDelta = (double)((cpu?.CpuUsage?.TotalUsage ?? 0) - (body.PreCpuStats?.CpuUsage?.TotalUsage ?? 0));
        var preSystem = body.PreCpuStats?.SystemCpuUsage ?? 0;
        var systemDelta = (double)((cpu?.SystemCpuUsage ?? 0) - preSystem);
        var online = cpu?.OnlineCpus is > 0 ? cpu.OnlineCpus.Value : cpu?.CpuUsage?.PercpuUsage is { Count: > 0 } per ? per.Count : 1;
        var cpuPercent = preSystem > 0 && cpuDelta > 0 && systemDelta > 0 ? cpuDelta / systemDelta * online * Percent : 0;

        var memory = body.MemoryStats;
        var cache = memory?.Stats?.InactiveFile ?? memory?.Stats?.TotalInactiveFile ?? 0;
        var used = Math.Max(0, (memory?.Usage ?? 0) - cache);
        return new ContainerStats(cpuPercent, used, memory?.Limit is > 0 ? memory.Limit : null, ParseTime(body.Read) ?? DateTime.UtcNow);
    }

    private sealed record StatsBody(
        string? Read,
        [property: JsonPropertyName("cpu_stats")] CpuStatsBody? CpuStats,
        [property: JsonPropertyName("precpu_stats")] CpuStatsBody? PreCpuStats,
        [property: JsonPropertyName("memory_stats")] MemoryStatsBody? MemoryStats);

    private sealed record CpuStatsBody(
        [property: JsonPropertyName("cpu_usage")] CpuUsageBody? CpuUsage,
        [property: JsonPropertyName("system_cpu_usage")] long? SystemCpuUsage,
        [property: JsonPropertyName("online_cpus")] int? OnlineCpus);

    private sealed record CpuUsageBody(
        [property: JsonPropertyName("total_usage")] long? TotalUsage,
        [property: JsonPropertyName("percpu_usage")] List<long>? PercpuUsage);

    private sealed record MemoryStatsBody(long? Usage, long? Limit, MemoryCountersBody? Stats);

    private sealed record MemoryCountersBody(
        [property: JsonPropertyName("inactive_file")] long? InactiveFile,
        [property: JsonPropertyName("total_inactive_file")] long? TotalInactiveFile);
}
