using TimeOps.Provisioning.Ssh;

namespace TimeOps.Provisioning.Metrics;

/// <summary>Samples <see cref="MachineMetrics"/> with one read-only script (takes about one second).</summary>
public static class MetricsCollector
{
    public const string Script = """
        LC_ALL=C; export LC_ALL
        echo "cpu_a=$(head -n1 /proc/stat)"
        sleep 1
        echo "cpu_b=$(head -n1 /proc/stat)"
        echo "loadavg=$(cat /proc/loadavg)"
        echo "mem_total_kb=$(awk '/^MemTotal:/{print $2}' /proc/meminfo)"
        echo "mem_available_kb=$(awk '/^MemAvailable:/{print $2}' /proc/meminfo)"
        df -Pk / | awk 'NR==2{print "disk_total_kb=" $2; print "disk_used_kb=" $3}'
        echo "uptime=$(cat /proc/uptime)"
        sed 's/^/mount=/' /proc/mounts
        df -Pk 2>/dev/null | awk 'NR>1 {print "df=" $1 "|" $2 "|" $3 "|" $6}'
        """;

    public static async Task<MachineMetrics> SampleAsync(IRemoteShell shell, TimeSpan timeout, CancellationToken ct)
    {
        var result = await shell.RunAsync(RemoteScript.Command(Script), timeout, ct);
        return MetricsParser.Parse(result.StdOut);
    }
}
