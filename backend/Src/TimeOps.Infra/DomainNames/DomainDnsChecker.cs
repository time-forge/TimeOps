using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.DomainNames;
using TimeOps.Application.Features.Settings;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.DomainNames;

/// <summary>Public A / AAAA records vs the expected addresses (spec "DNS check"); warns, never blocks.</summary>
public sealed class DomainDnsChecker(IDnsResolver resolver, ISettingsService settings) : IDomainDnsChecker
{
    public const string UnansweredHint = "No public DNS resolver answered in time: check again later.";
    public const string MissingHint = "No A record yet: create it at your DNS provider (see DNS entries).";
    public const string StaleAaaaHint = "Remove the AAAA record: the Docker host has no public IPv6, and Let's Encrypt prefers IPv6.";
    public const string NoAddressHint = "The Docker host's public IPv4 is unknown: detect it on the Docker host's proxy card.";
    public const string MismatchHint = "The records point elsewhere: change them to the Docker host's public address.";

    public async Task<DnsCheckResult> CheckAsync(Hostname host, PublicAddresses expected, CancellationToken ct)
    {
        if (host.IsSslip) return new DnsCheckResult(DomainDnsStatus.Skipped, [], null);
        var options = settings.GetDomains();
        var answer = await resolver.ResolveAsync(host.Value, options.Resolvers, options.DnsBudget, ct);
        IReadOnlyList<string> seen = [.. answer.A, .. answer.Aaaa];
        if (!answer.Answered) return new DnsCheckResult(DomainDnsStatus.NotChecked, [], UnansweredHint);
        return Evaluate(answer, expected, seen);
    }

    /// <summary>The rules, apart from the lookup (unit-tested).</summary>
    public static DnsCheckResult Evaluate(DnsAnswer answer, PublicAddresses expected, IReadOnlyList<string> seen)
    {
        if (answer.A.Count == 0 && answer.Aaaa.Count == 0) return new DnsCheckResult(DomainDnsStatus.Missing, seen, MissingHint);
        if (seen.All(CloudflareRanges.Contains)) return new DnsCheckResult(DomainDnsStatus.Proxied, seen, null);
        if (expected.Ipv4 is null && expected.Ipv6 is null) return new DnsCheckResult(DomainDnsStatus.Mismatch, seen, NoAddressHint);
        var aOk = answer.A.Count > 0 ? expected.Ipv4 is not null && answer.A.All(a => a == expected.Ipv4) : expected.Ipv4 is null;
        if (answer.Aaaa.Count > 0 && expected.Ipv6 is null)
            return new DnsCheckResult(DomainDnsStatus.Mismatch, seen, StaleAaaaHint);
        var aaaaOk = answer.Aaaa.All(a => Same(a, expected.Ipv6));
        return aOk && aaaaOk
            ? new DnsCheckResult(DomainDnsStatus.Ok, seen, null)
            : new DnsCheckResult(answer.A.Count == 0 && expected.Ipv4 is not null ? DomainDnsStatus.Missing : DomainDnsStatus.Mismatch, seen,
                answer.A.Count == 0 && expected.Ipv4 is not null ? MissingHint : MismatchHint);
    }

    private static bool Same(string address, string? expected) =>
        expected is not null && System.Net.IPAddress.TryParse(address, out var a) && System.Net.IPAddress.TryParse(expected, out var b) && a.Equals(b);
}
