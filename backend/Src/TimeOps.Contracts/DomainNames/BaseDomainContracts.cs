using TimeOps.Contracts.Docker;

namespace TimeOps.Contracts.DomainNames;

/// <summary>What a base domain's wildcard points at (<c>docker_host</c> now; <c>cluster</c> later).</summary>
public static class BaseDomainTargets
{
    public const string DockerHost = "docker_host";
}

/// <param name="Name">The suffix, e.g. <c>apps.example.com</c> (a hostname; no <c>*.</c>).</param>
/// <param name="DockerHostId">The Docker host whose proxy the wildcard points at.</param>
/// <param name="IsDefault">Offered first and used by "Generate domain"; the first base domain of a host is always the default.</param>
public sealed record CreateBaseDomainRequest(string Name, Guid DockerHostId, bool? IsDefault = null);

public sealed record UpdateBaseDomainRequest(bool IsDefault);

/// <param name="TargetType">A <see cref="BaseDomainTargets"/> value.</param>
/// <param name="DnsStatus">The wildcard check: a random label under <see cref="Name"/> against the target's public addresses.</param>
/// <param name="Records">The wildcard records to create while the check is not OK (empty when it is).</param>
public sealed record BaseDomainResponse(
    Guid Id,
    string Name,
    string TargetType,
    Guid TargetId,
    string TargetName,
    bool IsDefault,
    DomainDnsStatus DnsStatus,
    IReadOnlyList<string> DnsAddresses,
    DateTime? DnsCheckedAt,
    IReadOnlyList<DnsRecordResponse> Records,
    DateTime CreatedAt);

public sealed record BaseDomainListResponse(IReadOnlyList<BaseDomainResponse> Items);
