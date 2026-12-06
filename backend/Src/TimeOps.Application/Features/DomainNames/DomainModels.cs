using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.DomainNames;

/// <summary>The addresses a domain's records must point to (a Docker host's public addresses; later a cluster's ingress).</summary>
public sealed record PublicAddresses(string? Ipv4, string? Ipv6);

/// <param name="Addresses">A then AAAA values seen.</param>
/// <param name="Hint">A user-facing note (e.g. remove a stale AAAA record); null when none.</param>
public sealed record DnsCheckResult(DomainDnsStatus Status, IReadOnlyList<string> Addresses, string? Hint);

/// <summary>A record to create at the DNS provider.</summary>
public sealed record DnsRecordSuggestion(string Type, string Name, string Value);

/// <summary>DNS record types the checks and suggestions use.</summary>
public static class DnsRecordTypes
{
    public const string A = "A";
    public const string Aaaa = "AAAA";
}
