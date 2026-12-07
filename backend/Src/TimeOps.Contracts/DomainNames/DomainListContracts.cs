using TimeOps.Contracts.Common;
using TimeOps.Contracts.Docker;

namespace TimeOps.Contracts.DomainNames;

/// <summary>Where a domain is routed (<c>docker</c> now; clusters later).</summary>
public static class DomainRuntimes
{
    public const string Docker = "docker";
}

/// <summary>
/// The workspace's domains list (every runtime). <see cref="CertStatus"/> as the API writes it (<c>not_checked</c>);
/// <see cref="ExpiringWithinDays"/>: issued or staging certificates ending within that many days.
/// <see cref="RenewalOverdue"/>: true = only issued or staging certificates the proxy should have renewed by now.
/// <see cref="SortBy"/>: <c>hostname</c> (default), <c>certNotAfter</c>, <c>certStatus</c>, <c>dnsStatus</c>, <c>routeStatus</c>, <c>createdAt</c>.
/// </summary>
public sealed record DomainListRequest(int? Page, int? PageSize, string? Search, string? CertStatus = null, int? ExpiringWithinDays = null,
    string? SortBy = null, bool? SortDesc = null, bool? RenewalOverdue = null)
{
    public const int MaxExpiringWithinDays = 365;
    private const string WordSeparator = "_";

    /// <summary>The certificate status named by <see cref="CertStatus"/> (snake_case or PascalCase), or null.</summary>
    public DomainCertStatus? ParsedCertStatus => Paging.ParseName<DomainCertStatus>(CertStatus?.Replace(WordSeparator, string.Empty));
}

/// <param name="Runtime">A <see cref="DomainRuntimes"/> value: which page manages the domain.</param>
/// <param name="AppId">The application routing the domain (a Docker application for <c>docker</c>).</param>
/// <param name="TargetId">Where it is routed (a Docker host for <c>docker</c>; a cluster later).</param>
/// <param name="CertHint">What to do about a certificate that is not issued; null when there is nothing to do.</param>
/// <param name="CertRenewBy">As on <c>DockerDomainResponse</c>.</param>
/// <param name="CertRenewalOverdue">As on <c>DockerDomainResponse</c>.</param>
public sealed record DomainListItemResponse(
    Guid Id,
    string Hostname,
    string Path,
    string Runtime,
    Guid AppId,
    string AppName,
    Guid TargetId,
    string TargetName,
    bool Https,
    bool Generated,
    DomainRouteStatus RouteStatus,
    DomainDnsStatus DnsStatus,
    DomainCertStatus CertStatus,
    string? CertIssuer,
    DateTime? CertNotAfter,
    DateTime? CertCheckedAt,
    string? CertError,
    string? CertHint,
    DateTime? CertRenewBy = null,
    bool CertRenewalOverdue = false);
