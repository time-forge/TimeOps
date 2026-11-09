using TimeOps.Provisioning.Metrics;
using Xunit;

namespace TimeOps.Provisioning.Tests;

public sealed class MetricsParserTests
{
    // Second sample: +1000 jiffies in total, of which +750 idle (idle + iowait) → 25 % busy.
    private const string Sample = """
        cpu_a=cpu  1000 0 1000 7000 1000 0 0 0 0 0
        cpu_b=cpu  1150 0 1100 7700 1050 0 0 0 0 0
        loadavg=0.52 0.41 0.30 2/345 6789
        mem_total_kb=8000000
        mem_available_kb=6000000
        disk_total_kb=100000
        disk_used_kb=25000
        uptime=93784.21 300000.00
        """;

    [Fact]
    public void Parse_ComputesCpuPercentFromTwoStatSamples()
    {
        var metrics = MetricsParser.Parse(Sample);

        Assert.Equal(25.0, metrics.CpuPercent, precision: 1);
        Assert.Equal(0.52, metrics.Load1);
        Assert.Equal(0.41, metrics.Load5);
        Assert.Equal(0.30, metrics.Load15);
        Assert.Equal(8000000L * 1024, metrics.MemoryTotalBytes);
        Assert.Equal(2000000L * 1024, metrics.MemoryUsedBytes);
        Assert.Equal(100000L * 1024, metrics.DiskTotalBytes);
        Assert.Equal(25000L * 1024, metrics.DiskUsedBytes);
        Assert.Equal(93784, metrics.UptimeSeconds);
    }

    [Fact]
    public void Parse_IdleBetweenSamples_IsZeroPercent()
    {
        var metrics = MetricsParser.Parse(Sample.Replace("cpu_b=cpu  1150 0 1100 7700 1050", "cpu_b=cpu  1000 0 1000 7000 1000"));

        Assert.Equal(0, metrics.CpuPercent);
    }

    [Fact]
    public void Parse_MissingLine_ThrowsFormatExceptionNamingIt()
    {
        var error = Assert.Throws<FormatException>(() => MetricsParser.Parse(Sample.Replace("loadavg=", "x=")));

        Assert.Contains("loadavg", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_Garbage_ThrowsFormatException() =>
        Assert.Throws<FormatException>(() => MetricsParser.Parse("permission denied"));
}
