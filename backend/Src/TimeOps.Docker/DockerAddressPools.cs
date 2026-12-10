using System.Net;
using System.Net.Sockets;

namespace TimeOps.Docker;

/// <summary>
/// The daemon's default address pools: where local (bridge) networks get their subnets. With none configured Docker uses
/// its built-in pools (<see cref="BuiltIn"/>, 31 subnets); when they are used up every new network, and so every
/// <c>compose up</c> of a new project, fails (<see cref="DockerFailure.AddressPoolsExhausted"/>).
/// </summary>
public static class DockerAddressPools
{
    /// <summary>Docker's built-in pools (moby's defaults): 172.17–172.31 as 15 /16 networks, 192.168.0.0/16 as 16 /20 networks.</summary>
    public static readonly IReadOnlyList<AddressPool> BuiltIn =
    [
        new("172.17.0.0/16", 16), new("172.18.0.0/16", 16), new("172.19.0.0/16", 16),
        new("172.20.0.0/14", 16), new("172.24.0.0/14", 16), new("172.28.0.0/14", 16),
        new("192.168.0.0/16", 20),
    ];

    /// <summary>
    /// How many subnets the pools hold and how many of the networks (<paramref name="networkSubnets"/>: each network's
    /// subnets) have one inside them. IPv4 only; pools that do not parse are left out.
    /// </summary>
    public static AddressPoolUsage Usage(IReadOnlyList<AddressPool> configured, IEnumerable<IReadOnlyList<string>> networkSubnets)
    {
        var pools = (configured.Count > 0 ? configured : BuiltIn)
            .Select(p => (Ok: IPNetwork.TryParse(p.Base, out var network), Network: network, p.Size))
            .Where(p => p.Ok && p.Network.BaseAddress.AddressFamily == AddressFamily.InterNetwork
                && p.Size >= p.Network.PrefixLength && p.Size <= 32)
            .ToList();
        var capacity = pools.Sum(p => 1L << (p.Size - p.Network.PrefixLength));
        var used = networkSubnets.Count(subnets => subnets.Any(s => IPNetwork.TryParse(s, out var subnet)
            && pools.Any(p => p.Network.Contains(subnet.BaseAddress) && subnet.PrefixLength >= p.Network.PrefixLength)));
        return new AddressPoolUsage(configured.Count > 0, (int)Math.Min(capacity, int.MaxValue), used);
    }
}

/// <summary>A pool: <see cref="Base"/> (CIDR) split into networks of prefix <see cref="Size"/>.</summary>
public sealed record AddressPool(string Base, int Size);

/// <summary><see cref="Configured"/>: pools set in the daemon (else the built-in ones were counted).</summary>
public sealed record AddressPoolUsage(bool Configured, int Subnets, int Used);
