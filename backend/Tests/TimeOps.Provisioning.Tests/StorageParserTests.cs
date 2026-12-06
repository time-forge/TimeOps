using TimeOps.Provisioning.Facts;
using TimeOps.Provisioning.Metrics;
using Xunit;

namespace TimeOps.Provisioning.Tests;

/// <summary>Filesystems (metrics) and physical disks (facts).</summary>
public sealed class StorageParserTests
{
    private const string MetricsBase = """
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
    public void Metrics_Filesystems_KeepsRealOnes_SkipsVirtual_DedupesBindMounts()
    {
        var metrics = MetricsParser.Parse(MetricsBase + "\n" + """
            mount=/dev/sda1 / ext4 rw,relatime 0 0
            mount=tmpfs /run tmpfs rw 0 0
            mount=/dev/sda2 /var xfs rw 0 0
            mount=/dev/sda2 /var/lib/kubelet xfs rw 0 0
            mount=overlay /var/lib/docker/overlay2/x/merged overlay rw 0 0
            mount=/dev/loop0 /snap/core/1 squashfs ro 0 0
            df=/dev/sda1|20000000|5000000|/
            df=tmpfs|800000|1000|/run
            df=/dev/sda2|60000000|51000000|/var
            df=/dev/sda2|60000000|51000000|/var/lib/kubelet
            df=overlay|20000000|5000000|/var/lib/docker/overlay2/x/merged
            df=/dev/loop0|60000|60000|/snap/core/1
            """);

        Assert.Equal(["/", "/var"], metrics.Filesystems.Select(f => f.MountPoint));
        var var = metrics.Filesystems[1];
        Assert.Equal("/dev/sda2", var.Device);
        Assert.Equal("xfs", var.FsType);
        Assert.Equal(60000000L * 1024, var.TotalBytes);
        Assert.Equal(51000000L * 1024, var.UsedBytes);
    }

    [Fact]
    public void Metrics_ContainerRootOnOverlay_StillListsRoot()
    {
        var metrics = MetricsParser.Parse(MetricsBase + "\n" + """
            mount=overlay / overlay rw 0 0
            df=overlay|82000000|30000000|/
            """);

        var root = Assert.Single(metrics.Filesystems);
        Assert.Equal("/", root.MountPoint);
        Assert.Equal("overlay", root.FsType);
    }

    [Fact]
    public void Metrics_WithoutFilesystemLines_IsEmpty() =>
        Assert.Empty(MetricsParser.Parse(MetricsBase).Filesystems);

    [Fact]
    public void Facts_RescueSystem_ShowsTheUnmountedDisk()
    {
        // Hosting-provider rescue mode: the rescue system runs from a small disk; the real 75 GB SSD is not mounted.
        var facts = FactsParser.Parse("""
            uname_s=Linux
            disk=sda|3145728000|0|QEMU HARDDISK
            part=sda|sda1|3144679424
            disk=sdb|80530636800|0|QEMU HARDDISK
            part=sdb|sdb1|80529588224
            mount=/dev/sda1|/|ext4
            """);

        Assert.Equal(["sda", "sdb"], facts.Disks.Select(d => d.Name));
        var rescue = facts.Disks[0];
        Assert.Equal(DiskKinds.Ssd, rescue.Kind);
        Assert.Equal("QEMU HARDDISK", rescue.Model);
        Assert.Equal("/", Assert.Single(rescue.Partitions).MountPoint);
        var real = facts.Disks[1];
        Assert.Equal(80530636800, real.SizeBytes);
        Assert.Null(Assert.Single(real.Partitions).MountPoint);
    }

    [Fact]
    public void Facts_NvmeHddAndWholeDiskMount()
    {
        var facts = FactsParser.Parse("""
            disk=nvme0n1|512110190592|0|Samsung SSD 980
            part=nvme0n1|nvme0n1p1|536870912
            part=nvme0n1|nvme0n1p2|511572271104
            disk=sdb|4000787030016|1|
            mount=/dev/nvme0n1p1|/boot/efi|vfat
            mount=/dev/nvme0n1p2|/|ext4
            mount=/dev/sdb|/data|xfs
            """);

        var nvme = facts.Disks[0];
        Assert.Equal(["/boot/efi", "/"], nvme.Partitions.Select(p => p.MountPoint));
        Assert.Equal("ext4", nvme.Partitions[1].FsType);
        var hdd = facts.Disks[1];
        Assert.Equal(DiskKinds.Hdd, hdd.Kind);
        Assert.Null(hdd.Model);
        Assert.Equal("/data", hdd.MountPoint);
        Assert.Empty(hdd.Partitions);
    }

    [Fact]
    public void Facts_HugeOrHostileValues_AreBounded()
    {
        var lines = string.Join('\n', Enumerable.Range(0, 100).Select(i => $"disk=sd{i}|1|0|{new string('x', 5000)}"));

        var facts = FactsParser.Parse("uname_s=Linux\nhostname=" + new string('h', 5000) + "\n" + lines);

        Assert.Equal(FactsParser.MaxDisks, facts.Disks.Count);
        Assert.All(facts.Disks, d => Assert.True(d.Model!.Length <= FactsParser.MaxValueLength));
        Assert.True(facts.Hostname.Length <= FactsParser.MaxValueLength);
    }
}
