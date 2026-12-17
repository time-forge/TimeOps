using System.Net;
using System.Net.Sockets;

namespace TimeOps.Security.Network;

/// <summary>One spelling per client address, so a client cannot get a new counter or miss a rule by another one.</summary>
public static class ClientAddress
{
    /// <summary>Clients without an address (no TCP connection) share one key.</summary>
    private const string Unknown = "unknown";

    /// <summary>One customer usually holds a whole IPv6 /64: counting single addresses would limit nobody.</summary>
    private const int IPv6NetworkBytes = 8;

    /// <summary>A dual-stack socket reports IPv4 clients as <c>::ffff:a.b.c.d</c>; here they are IPv4.</summary>
    public static IPAddress Normalize(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    /// <summary>What a limit counts as one client: the IPv4 address, or the /64 network of an IPv6 address.</summary>
    public static string Key(IPAddress? address)
    {
        if (address is null) return Unknown;
        address = Normalize(address);
        if (address.AddressFamily != AddressFamily.InterNetworkV6) return address.ToString();

        var bytes = address.GetAddressBytes(); // without the scope id
        Array.Clear(bytes, IPv6NetworkBytes, bytes.Length - IPv6NetworkBytes);
        return new IPAddress(bytes).ToString();
    }

    /// <summary>
    /// An address (<c>/32</c> or <c>/128</c>) or a network in CIDR notation. Stricter than .NET, which reads <c>10.1</c> as
    /// 10.0.0.1, <c>010.0.0.1</c> as 8.0.0.1 and <c>10.0.0.1/8</c> as the whole 10.0.0.0/8. IPv4-mapped networks are refused: clients are compared as IPv4.
    /// </summary>
    public static bool TryParseNetwork(string value, out IPNetwork network)
    {
        network = default;
        var slash = value.IndexOf('/');
        var text = slash < 0 ? value : value[..slash];
        if (text.Contains('%') || !IPAddress.TryParse(text, out var address)) return false;
        if (address.AddressFamily == AddressFamily.InterNetwork && address.ToString() != text) return false;

        if (slash >= 0)
            return !address.IsIPv4MappedToIPv6 && IPNetwork.TryParse(value, out network) && network.BaseAddress.Equals(address);

        address = Normalize(address);
        network = new IPNetwork(address, address.GetAddressBytes().Length * 8);
        return true;
    }
}
