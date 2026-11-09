using TimeOps.Provisioning.Facts;
using Xunit;

namespace TimeOps.Provisioning.Tests;

public sealed class FactsParserTests
{
    private const string Ubuntu = """
        uname_s=Linux
        uname_m=x86_64
        kernel=6.8.0-45-generic
        hostname=web-1
        os_id=ubuntu
        os_name=Ubuntu
        os_version=24.04
        cpu_model= AMD EPYC 7B13
        cpu_cores=4
        mem_total_kb=8048216
        disk_total_kb=79133124
        k3s=k3s version v1.31.4+k3s1 (a562d090)
        docker=Docker version 27.3.1, build ce12230
        """;

    [Fact]
    public void Parse_Ubuntu_ReadsEveryFact()
    {
        var facts = FactsParser.Parse(Ubuntu);

        Assert.True(facts.IsLinux);
        Assert.Equal("web-1", facts.Hostname);
        Assert.Equal("Ubuntu", facts.Os);
        Assert.Equal("ubuntu", facts.OsId);
        Assert.Equal("24.04", facts.OsVersion);
        Assert.Equal("6.8.0-45-generic", facts.Kernel);
        Assert.Equal(CpuArchitectures.Amd64, facts.Arch);
        Assert.Equal("AMD EPYC 7B13", facts.CpuModel);
        Assert.Equal(4, facts.CpuCores);
        Assert.Equal(8048216L * 1024, facts.MemoryTotalBytes);
        Assert.Equal(79133124L * 1024, facts.DiskTotalBytes);
        Assert.Equal("v1.31.4+k3s1", facts.K3sVersion);
        Assert.Equal("27.3.1", facts.DockerVersion);
        Assert.True(facts.IsSupportedDistribution);
    }

    [Fact]
    public void Parse_DebianArmWithoutK3sOrDocker_LeavesToolsNull()
    {
        var facts = FactsParser.Parse("""
            uname_s=Linux
            uname_m=aarch64
            kernel=6.1.0-26-arm64
            hostname=pi
            os_id=debian
            os_name=Debian GNU/Linux
            os_version=12
            cpu_model=
            cpu_cores=4
            mem_total_kb=3884332
            disk_total_kb=30431968
            k3s=
            docker=
            """);

        Assert.Equal(CpuArchitectures.Arm64, facts.Arch);
        Assert.Equal("Debian GNU/Linux", facts.Os);
        Assert.Equal("unknown", facts.CpuModel);
        Assert.Null(facts.K3sVersion);
        Assert.Null(facts.DockerVersion);
        Assert.True(facts.IsSupportedDistribution);
    }

    [Fact]
    public void Parse_Alpine_IsLinuxButNotASupportedDistribution()
    {
        var facts = FactsParser.Parse("""
            uname_s=Linux
            uname_m=x86_64
            kernel=6.6.1
            hostname=box
            os_id=alpine
            os_name=Alpine Linux
            os_version=3.20.3
            cpu_model=Intel
            cpu_cores=2
            mem_total_kb=1000
            disk_total_kb=2000
            """);

        Assert.True(facts.IsLinux);
        Assert.False(facts.IsSupportedDistribution);
    }

    [Fact]
    public void Parse_NotLinux_IsReported()
    {
        var facts = FactsParser.Parse("uname_s=FreeBSD\nuname_m=amd64\nkernel=14.1\nhostname=bsd\ncpu_cores=2\nmem_total_kb=\ndisk_total_kb=\n");

        Assert.False(facts.IsLinux);
        Assert.Equal(0, facts.MemoryTotalBytes);
    }

    [Fact]
    public void Parse_WithoutOsRelease_FallsBackToLinux()
    {
        var facts = FactsParser.Parse("uname_s=Linux\nuname_m=x86_64\nkernel=5.15\nhostname=x\ncpu_cores=1\nmem_total_kb=10\ndisk_total_kb=20\n");

        Assert.Equal("Linux", facts.Os);
        Assert.Equal("", facts.OsVersion);
        Assert.False(facts.IsSupportedDistribution);
    }
}
