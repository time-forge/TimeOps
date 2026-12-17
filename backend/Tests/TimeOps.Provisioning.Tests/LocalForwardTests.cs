using TimeOps.Provisioning.Ssh;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Provisioning.Tests;

public sealed class LocalForwardTests
{
    [Theory]
    [InlineData("127.0.0.1", 6443)]
    [InlineData("localhost", 1)]
    [InlineData("127.0.0.1", 65535)]
    public void Validate_LoopbackAndValidPort_IsAccepted(string host, int port) => LocalForward.Validate(host, port);

    [Theory]
    [InlineData("10.0.0.5", 6443)]
    [InlineData("example.com", 6443)]
    [InlineData("0.0.0.0", 6443)]
    [InlineData("", 6443)]
    [InlineData("127.0.0.1", 0)]
    [InlineData("127.0.0.1", 65536)]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public void Validate_NonLoopbackOrBadPort_Throws(string host, int port) =>
        Assert.ThrowsAny<ArgumentException>(() => LocalForward.Validate(host, port));
}
