using System.Globalization;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Provisioning.Metrics;

/// <summary>Parses the output of <see cref="MetricsCollector.Script"/>; a missing or malformed value is a <see cref="FormatException"/>.</summary>
public static class MetricsParser
{
    private const int Kibibyte = 1024;
    private const int IdleField = 3;
    private const int IoWaitField = 4;
    private const string Root = "/";
    private const string DevPrefix = "/dev/";
    private const string LoopPrefix = "/dev/loop";
    public const int MaxFilesystems = 32;
    public const int MaxValueLength = 200;

    /// <summary>Filesystems without a block device that are still real storage.</summary>
    private static readonly HashSet<string> PoolFsTypes = new(StringComparer.Ordinal) { "zfs", "btrfs" };

    public static MachineMetrics Parse(string output)
    {
        var v = RemoteScript.KeyValues(output);
        string Get(string key) => v.TryGetValue(key, out var value) && value.Length > 0
            ? value
            : throw new FormatException($"Metrics output is missing '{key}'.");

        var load = Get("loadavg").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (load.Length < 3) throw new FormatException("Metrics output has a malformed 'loadavg'.");
        var memTotal = Kib(Get("mem_total_kb"), "mem_total_kb");
        var memAvailable = Kib(Get("mem_available_kb"), "mem_available_kb");

        return new MachineMetrics(
            CpuPercent: CpuPercent(Get("cpu_a"), Get("cpu_b")),
            Load1: Number(load[0], "loadavg"),
            Load5: Number(load[1], "loadavg"),
            Load15: Number(load[2], "loadavg"),
            MemoryUsedBytes: Math.Max(0, memTotal - memAvailable),
            MemoryTotalBytes: memTotal,
            DiskUsedBytes: Kib(Get("disk_used_kb"), "disk_used_kb"),
            DiskTotalBytes: Kib(Get("disk_total_kb"), "disk_total_kb"),
            UptimeSeconds: (long)Number(Get("uptime").Split(' ')[0], "uptime"),
            Filesystems: Filesystems(output));
    }

    /// <summary>
    /// Real filesystems from "df=device|total_kb|used_kb|mountpoint" joined with "/proc/mounts" lines ("mount=…"):
    /// block devices (no loop) and pool filesystems; "/" always (also a container's overlay root). A device mounted
    /// several times (bind mounts) is listed once, at its shortest mount point.
    /// </summary>
    private static IReadOnlyList<FilesystemUsage> Filesystems(string output)
    {
        var types = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in RemoteScript.Values(output, "mount"))
        {
            var f = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (f.Length >= 3) types.TryAdd(f[1], f[2]);
        }

        return RemoteScript.Values(output, "df")
            .Select(line => line.Split('|'))
            .Where(f => f.Length >= 4)
            .Select(f => new FilesystemUsage(
                RemoteScript.Bound(f[3], MaxValueLength),
                RemoteScript.Bound(f[0], MaxValueLength),
                RemoteScript.Bound(types.GetValueOrDefault(f[3], "unknown"), MaxValueLength),
                KibOrZero(f[1]), KibOrZero(f[2])))
            .Where(fs => fs.MountPoint == Root
                         || (fs.Device.StartsWith(DevPrefix, StringComparison.Ordinal) && !fs.Device.StartsWith(LoopPrefix, StringComparison.Ordinal))
                         || PoolFsTypes.Contains(fs.FsType))
            .GroupBy(fs => fs.Device, StringComparer.Ordinal)
            .Select(g => g.OrderBy(fs => fs.MountPoint.Length).First())
            .OrderBy(fs => fs.MountPoint == Root ? 0 : 1).ThenBy(fs => fs.MountPoint, StringComparer.Ordinal)
            .Take(MaxFilesystems)
            .ToList();
    }

    private static long KibOrZero(string value) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var kib) ? kib * Kibibyte : 0;

    /// <summary>Busy share between two "/proc/stat" cpu lines; idle = idle + iowait.</summary>
    private static double CpuPercent(string first, string second)
    {
        var (totalA, idleA) = Jiffies(first);
        var (totalB, idleB) = Jiffies(second);
        var total = totalB - totalA;
        if (total <= 0) return 0;
        return Math.Round(Math.Clamp((total - (idleB - idleA)) * 100.0 / total, 0, 100), 1);
    }

    private static (long Total, long Idle) Jiffies(string line)
    {
        var fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1)
            .Select(f => long.TryParse(f, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)
                ? n
                : throw new FormatException("Metrics output has a malformed 'cpu' line."))
            .ToArray();
        if (fields.Length <= IoWaitField) throw new FormatException("Metrics output has a malformed 'cpu' line.");
        return (fields.Sum(), fields[IdleField] + fields[IoWaitField]);
    }

    private static long Kib(string value, string key) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var kib)
            ? kib * Kibibyte
            : throw new FormatException($"Metrics output has a malformed '{key}'.");

    private static double Number(string value, string key) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            ? number
            : throw new FormatException($"Metrics output has a malformed '{key}'.");
}
