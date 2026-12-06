using System.Security.Cryptography;
using TimeOps.Application.Features.DomainNames;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.DomainNames;

/// <summary><c>&lt;app&gt;-&lt;6 random&gt;.&lt;a-b-c-d&gt;.sslip.io</c>: resolves to the host's IPv4 with no DNS setup (HTTP only).</summary>
public sealed class SslipDomainFactory : IGeneratedDomainFactory
{
    private const string Alphabet = "abcdefghijklmnopqrstuvwxyz0123456789";
    private const int SuffixLength = 6;
    private const int AppPartMaxLength = 40;

    public Hostname? Create(string appName, PublicAddresses addresses)
    {
        if (addresses.Ipv4 is not { } ip || !System.Net.IPAddress.TryParse(ip, out var parsed)
            || parsed.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return null;
        var app = appName.Length <= AppPartMaxLength ? appName : appName[..AppPartMaxLength].TrimEnd('-');
        var suffix = RandomNumberGenerator.GetString(Alphabet, SuffixLength);
        var name = $"{app}-{suffix}.{parsed.ToString().Replace('.', '-')}{Hostname.SslipSuffix}";
        return Hostname.TryParse(name, out var host, out _) ? host : null;
    }
}
