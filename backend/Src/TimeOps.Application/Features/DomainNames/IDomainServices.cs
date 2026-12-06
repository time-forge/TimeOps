using FluentResults;
using TimeOps.Contracts.Docker;
using TimeOps.Domains.Entities;
using DomainDnsStatus = TimeOps.Domains.Entities.DomainDnsStatus;
using DomainCertStatus = TimeOps.Domains.Entities.DomainCertStatus;

namespace TimeOps.Application.Features.DomainNames;

/// <summary>Checks a hostname's public DNS records against the addresses they must point to (runtime-neutral).</summary>
public interface IDomainDnsChecker
{
    /// <summary>Never throws for DNS failures: an unreachable resolver is <see cref="DomainDnsStatus.NotChecked"/> with a hint.</summary>
    Task<DnsCheckResult> CheckAsync(Hostname host, PublicAddresses expected, CancellationToken ct);
}

/// <summary>The DNS records to create (the "DNS entries" dialog; later "configure automatically" with a DNS provider).</summary>
public interface IDnsRecordSuggester
{
    /// <summary>One A (and AAAA when the host has IPv6) per hostname whose DNS is not OK; generated domains are skipped.</summary>
    IReadOnlyList<DnsRecordSuggestion> Suggest(IEnumerable<(Hostname Host, DomainDnsStatus Status)> domains, PublicAddresses expected);

    /// <summary>BIND zone lines (<c>name. 300 IN A value</c>).</summary>
    string ToBind(IReadOnlyList<DnsRecordSuggestion> records);
}

/// <summary>Names for "Generate domain": <c>sslip.io</c> now, an app domain per host later (D2).</summary>
public interface IGeneratedDomainFactory
{
    /// <summary>Null when no name can be made (no public IPv4 for sslip.io).</summary>
    Hostname? Create(string appName, PublicAddresses addresses);
}

/// <summary>
/// How a routed domain gets its certificate. Now: Traefik's HTTP-01 resolver (<c>TraefikHttpChallengeIssuer</c>).
/// Later: DNS-01 with the token in the proxy (D4), or TimeOps' own ACME client uploading certificates (option B).
/// </summary>
public interface ICertificateIssuer
{
    /// <summary>The proxy's certificate resolver for the domain; null = no TLS router (HTTPS off or generated).</summary>
    string? ResolverFor(bool https, bool generated);
}

/// <summary>Served certificate per hostname, read by a TLS probe on the host (spec "Certificate status").</summary>
public interface ICertificateProbe
{
    /// <summary>hostname → status and expiry. TODO: the SSH TLS probe (<c>openssl s_client</c>); today every https domain is not_checked.</summary>
    Task<IReadOnlyDictionary<string, (DomainCertStatus Status, DateTime? NotAfter)>> ProbeAsync(Guid workspaceId, Guid dockerHostId,
        IReadOnlyList<string> hostnames, CancellationToken ct);
}

/// <summary>Use cases: DNS rechecks and the records to create, for a Docker application's domains.</summary>
public interface IDomainCheckService
{
    /// <summary>Rechecks every domain of the application (DNS now; the certificate once the probe exists).</summary>
    Task<Result<DockerDomainListResponse>> CheckAppAsync(Guid workspaceId, Guid appId, CancellationToken ct);

    Task<Result<DockerDomainResponse>> CheckDomainAsync(Guid workspaceId, Guid appId, Guid domainId, CancellationToken ct);

    Task<Result<DnsEntriesResponse>> DnsEntriesAsync(Guid workspaceId, Guid appId, CancellationToken ct);
}
