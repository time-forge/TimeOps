using System.Globalization;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Provisioning.Facts;

/// <summary>Parses the output of <see cref="FactsCollector.Script"/>. Missing optional values become defaults or null.</summary>
public static class FactsParser
{
    private const string Linux = "Linux";
    private const string Unknown = "unknown";
    private const int Kibibyte = 1024;
    private const char Field = '|';
    private const string DevPrefix = "/dev/";

    /// <summary>Bounds for values from the remote side (a hostile or odd machine cannot overflow our columns).</summary>
    public const int MaxValueLength = 200;
    public const int MaxDisks = 32;
    public const int MaxPartitions = 32;

    public static MachineFacts Parse(string output)
    {
        var v = RemoteScript.KeyValues(output);
        string Get(string key) => v.TryGetValue(key, out var value) ? RemoteScript.Bound(value, MaxValueLength) : "";

        var kernelName = Get("uname_s");
        var osName = Get("os_name");
        return new MachineFacts(
            IsLinux: string.Equals(kernelName, Linux, StringComparison.Ordinal),
            Hostname: Get("hostname"),
            Os: osName.Length > 0 ? osName : (kernelName.Length > 0 ? kernelName : Unknown),
            OsId: Get("os_id").ToLowerInvariant(),
            OsVersion: Get("os_version"),
            Kernel: Get("kernel"),
            Arch: Arch(Get("uname_m")),
            CpuModel: Get("cpu_model") is { Length: > 0 } model ? model : Unknown,
            CpuCores: int.TryParse(Get("cpu_cores"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var cores) ? cores : 0,
            MemoryTotalBytes: Kib(Get("mem_total_kb")),
            DiskTotalBytes: Kib(Get("disk_total_kb")),
            K3sVersion: K3s(Get("k3s")),
            DockerVersion: Docker(Get("docker")),
            Disks: Disks(output));
    }

    /// <summary>"disk=name|bytes|rotational|model", "part=disk|name|bytes", "mount=device|mountpoint|fstype".</summary>
    private static IReadOnlyList<MachineDisk> Disks(string output)
    {
        var mounts = new Dictionary<string, (string MountPoint, string FsType)>(StringComparer.Ordinal);
        foreach (var line in RemoteScript.Values(output, "mount"))
        {
            var f = line.Split(Field);
            if (f.Length >= 3 && f[0].StartsWith(DevPrefix, StringComparison.Ordinal))
                mounts.TryAdd(f[0][DevPrefix.Length..], (RemoteScript.Bound(f[1], MaxValueLength), RemoteScript.Bound(f[2], MaxValueLength)));
        }

        var partitions = RemoteScript.Values(output, "part")
            .Select(line => line.Split(Field))
            .Where(f => f.Length >= 3)
            .GroupBy(f => f[0], StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Take(MaxPartitions).Select(f =>
            {
                var name = RemoteScript.Bound(f[1], MaxValueLength);
                var mount = mounts.TryGetValue(name, out var m) ? m : default;
                return new MachinePartition(name, Long(f[2]), mount.MountPoint, mount.FsType);
            }).ToList(), StringComparer.Ordinal);

        return RemoteScript.Values(output, "disk")
            .Select(line => line.Split(Field))
            .Where(f => f.Length >= 2)
            .Take(MaxDisks)
            .Select(f =>
            {
                var name = RemoteScript.Bound(f[0], MaxValueLength);
                var model = f.Length > 3 ? RemoteScript.Bound(f[3].Trim(), MaxValueLength) : "";
                var mount = mounts.TryGetValue(name, out var m) ? m : default;
                return new MachineDisk(name, Long(f[1]),
                    (f.Length > 2 ? f[2] : "") switch { "0" => DiskKinds.Ssd, "1" => DiskKinds.Hdd, _ => DiskKinds.Unknown },
                    model.Length > 0 ? model : null, mount.MountPoint, mount.FsType,
                    partitions.TryGetValue(f[0], out var parts) ? parts : []);
            })
            .ToList();
    }

    private static long Long(string value) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : 0;

    internal static string Arch(string machine) => machine switch
    {
        "x86_64" or "amd64" => CpuArchitectures.Amd64,
        "aarch64" or "arm64" => CpuArchitectures.Arm64,
        "" => Unknown,
        _ => machine,
    };

    private static long Kib(string value) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var kib) ? kib * Kibibyte : 0;

    /// <summary>"k3s version v1.31.4+k3s1 (a562d090)" → "v1.31.4+k3s1".</summary>
    private static string? K3s(string line)
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 3 ? parts[2] : null;
    }

    /// <summary>"Docker version 27.3.1, build ce12230" → "27.3.1".</summary>
    private static string? Docker(string line)
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 3 ? parts[2].TrimEnd(',') : null;
    }
}
