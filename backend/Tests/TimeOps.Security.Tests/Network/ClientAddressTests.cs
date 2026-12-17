using System.Net;
using TimeOps.Security.Network;
using Xunit;

namespace TimeOps.Security.Tests.Network;

[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class ClientAddressTests
{
    private static string Key(string address) => ClientAddress.Key(IPAddress.Parse(address));

    [Fact]
    public void Key_IPv4_IsTheAddress()
    {
        Assert.Equal("203.0.113.7", Key("203.0.113.7"));
        Assert.Equal(Key("203.0.113.7"), Key("::ffff:203.0.113.7"));
        Assert.NotEqual(Key("203.0.113.7"), Key("203.0.113.8"));
    }

    [Fact]
    public void Key_IPv6_IsTheNetworkOfACustomer()
    {
        Assert.Equal(Key("2001:db8:1:1::1"), Key("2001:db8:1:1:ffff:ffff:ffff:ffff"));
        Assert.NotEqual(Key("2001:db8:1:1::1"), Key("2001:db8:1:2::1"));
    }

    [Fact]
    public void Key_IPv6_IgnoresTheScopeId() => Assert.Equal(Key("fe80::1%1"), Key("fe80::1%2"));

    [Fact]
    public void Key_Unknown_IsOneSharedKey() => Assert.Equal(ClientAddress.Key(null), ClientAddress.Key(null));
}
