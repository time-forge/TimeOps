using TimeOps.Domains.Entities;
using Xunit;

namespace TimeOps.UnitTests.Features.Docker;

/// <summary>The invariants <see cref="DockerHost"/> keeps by itself, behind the validators.</summary>
public sealed class DockerHostGuardTests
{
    private static readonly DateTime Now = new(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);

    private static DockerHost New(Guid? workspace = null, Guid? server = null) =>
        new(workspace ?? Guid.NewGuid(), "docker-1", server ?? Guid.NewGuid(), "tester", Now);

    [Fact]
    public void New_MissingIds_Throws()
    {
        Assert.Throws<ArgumentException>(() => New(workspace: Guid.Empty));
        Assert.Throws<ArgumentException>(() => New(server: Guid.Empty));
    }

    [Theory]
    [InlineData("2001:db8::10", null)]
    [InlineData("example.com", null)]
    [InlineData(null, "203.0.113.10")]
    public void SetPublicAddresses_OfTheOtherFamilyOrNoAddress_Throws(string? ipv4, string? ipv6) =>
        Assert.Throws<ArgumentException>(() => New().SetPublicAddresses(ipv4, ipv6));

    [Fact]
    public void RecordCheckFailed_LongError_IsCut_AndKeepsTheVersions()
    {
        var host = New();
        host.RecordCheck("27.5.1", "2.30.0", usesSudo: false, Now);

        host.RecordCheckFailed(new string('e', DockerHost.CheckErrorMaxLength + 1), Now);

        Assert.Equal(("27.5.1", DockerHost.CheckErrorMaxLength), (host.DockerVersion, host.CheckError!.Length));
    }
}
