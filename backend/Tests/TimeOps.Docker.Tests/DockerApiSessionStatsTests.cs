using System.Text;
using Xunit;

namespace TimeOps.Docker.Tests;

/// <summary>A container's CPU and memory through the Docker API (<c>GET /containers/{name}/stats?stream=false</c>).</summary>
public sealed class DockerApiSessionStatsTests : IDisposable
{
    private const long MiB = 1024 * 1024;
    private readonly LocalDockerHost _host = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Answer(int status, string body = "") =>
        $"HTTP/1.1 {status} X\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\n\r\n{body}";

    private (DockerApiSession Session, ScriptedStream Stream) Session(params string[] answers)
    {
        var stream = new ScriptedStream(answers);
        return (new DockerApiSession(new DockerClient(_host, TimeSpan.FromSeconds(30)), new DockerApiConnection(stream)), stream);
    }

    private static string Body(long total = 400_000_000, long preTotal = 200_000_000, long system = 12_000_000_000, long? preSystem = 10_000_000_000,
        int? online = 4, long usage = 300 * MiB, string memoryStats = """{"inactive_file":104857600}""", long limit = 1024 * MiB) =>
        $$$"""
        {"read":"2026-12-20T08:00:01.5Z",
         "cpu_stats":{"cpu_usage":{"total_usage":{{{total}}}},"system_cpu_usage":{{{system}}}{{{(online is { } o ? $",\"online_cpus\":{o}" : "")}}}},
         "precpu_stats":{"cpu_usage":{"total_usage":{{{preTotal}}}}{{{(preSystem is { } p ? $",\"system_cpu_usage\":{p}" : "")}}}},
         "memory_stats":{"usage":{{{usage}}},"limit":{{{limit}}},"stats":{{{memoryStats}}}}}
        """;

    [Fact]
    public async Task ContainerStats_ComputesCpuLikeDockerStats()
    {
        var (session, _) = Session(Answer(200, Body()));

        var stats = await session.ContainerStatsAsync("shop-db-1", Ct);

        Assert.NotNull(stats);
        Assert.Equal(40.0, stats.CpuPercent, 3);
        Assert.Equal(new DateTime(2026, 12, 20, 8, 0, 1, 500, DateTimeKind.Utc), stats.ReadAt);
        Assert.Equal(DateTimeKind.Utc, stats.ReadAt.Kind);
    }

    [Fact]
    public async Task ContainerStats_MemoryUsedSubtractsInactiveFile()
    {
        var (session, _) = Session(Answer(200, Body()));

        var stats = await session.ContainerStatsAsync("shop-db-1", Ct);

        Assert.Equal(200 * MiB, stats!.MemoryUsedBytes);
        Assert.Equal(1024 * MiB, stats.MemoryLimitBytes);
    }

    [Fact]
    public async Task ContainerStats_CgroupV1_UsesTotalInactiveFile()
    {
        var (session, _) = Session(Answer(200, Body(memoryStats: """{"total_inactive_file":52428800}""")));

        var stats = await session.ContainerStatsAsync("shop-db-1", Ct);

        Assert.Equal(250 * MiB, stats!.MemoryUsedBytes);
    }

    [Fact]
    public async Task ContainerStats_NoOnlineCpus_CountsPerCpuUsage()
    {
        var body = Body(online: null).Replace("\"cpu_usage\":{\"total_usage\":400000000}",
            "\"cpu_usage\":{\"total_usage\":400000000,\"percpu_usage\":[1,2]}", StringComparison.Ordinal);
        var (session, _) = Session(Answer(200, body));

        var stats = await session.ContainerStatsAsync("shop-db-1", Ct);

        Assert.Equal(20.0, stats!.CpuPercent, 3);
    }

    [Fact]
    public async Task ContainerStats_NoPreviousSample_CpuIsZero()
    {
        var (session, _) = Session(Answer(200, Body(preSystem: null)));

        var stats = await session.ContainerStatsAsync("shop-db-1", Ct);

        Assert.Equal(0.0, stats!.CpuPercent);
    }

    [Fact]
    public async Task ContainerStats_NoLimit_IsNull()
    {
        var (session, _) = Session(Answer(200, Body(limit: 0)));

        var stats = await session.ContainerStatsAsync("shop-db-1", Ct);

        Assert.Null(stats!.MemoryLimitBytes);
    }

    [Fact]
    public async Task ContainerStats_MissingContainer_ReturnsNull()
    {
        var (session, _) = Session(Answer(404, """{"message":"No such container: shop-db-1"}"""));

        Assert.Null(await session.ContainerStatsAsync("shop-db-1", Ct));
    }

    [Fact]
    public async Task ContainerStats_SendsEncodedPathWithStreamFalse()
    {
        var (session, stream) = Session(Answer(200, Body()));

        await session.ContainerStatsAsync("shop-db-1", Ct);

        Assert.Contains("GET /v1.41/containers/shop-db-1/stats?stream=false HTTP/1.1", stream.Written, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ContainerStats_InvalidName_Throws()
    {
        var (session, stream) = Session(Answer(200, Body()));

        await Assert.ThrowsAsync<ArgumentException>(() => session.ContainerStatsAsync("../x", Ct));
        Assert.Equal("", stream.Written);
    }

    public void Dispose() => _host.Dispose();
}
