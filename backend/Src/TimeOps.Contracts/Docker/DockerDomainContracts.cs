namespace TimeOps.Contracts.Docker;

/// <summary>What the last DNS check found (public resolvers vs the Docker host's public addresses).</summary>
public enum DomainDnsStatus
{
    NotChecked,
    Ok,
    Mismatch,
    Missing,
    /// <summary>Behind Cloudflare's proxy: counts as OK.</summary>
    Proxied,
    /// <summary>Generated sslip.io domain.</summary>
    Skipped,
}

/// <summary>Whether the host's proxy routes the domain.</summary>
public enum DomainRouteStatus
{
    Pending,
    Active,
    Failed,
    /// <summary>No proxy installed or running on the Docker host.</summary>
    WaitingProxy,
    /// <summary>The application is not deployed.</summary>
    Inactive,
}

/// <summary>The certificate the proxy serves (TLS probe; <c>not_checked</c> = not probed yet, or the host / proxy was unreachable).</summary>
public enum DomainCertStatus
{
    None,
    Pending,
    Issued,
    Staging,
    Failed,
    NotChecked,
}

/// <summary>State of a Docker host's proxy (Traefik system app).</summary>
public enum DockerProxyStatus
{
    NotInstalled,
    Running,
    Stopped,
    Unhealthy,
}

/// <summary>Add or change a domain of a Docker application.</summary>
/// <param name="Hostname">e.g. <c>shop.example.com</c>; lowercased, IDN converted to punycode; no scheme, port or path.</param>
/// <param name="Path">Starts with <c>/</c>; null = <c>/</c> (the whole host).</param>
/// <param name="StripPath">Remove <paramref name="Path"/> before forwarding (non-root path only); null = false.</param>
/// <param name="Service">A service of the application's compose file.</param>
/// <param name="Port">The service's container port; null = the template's port, else the first exposed one, else 80.</param>
/// <param name="Https">Let's Encrypt certificate + HTTP → HTTPS redirect; null = true. Always off for generated domains.</param>
/// <param name="RedirectToId">Redirect (308) to another domain of the same application, e.g. apex → www.</param>
/// <param name="Hsts">Tell browsers to use HTTPS only (<c>Strict-Transport-Security</c>, one year); needs HTTPS. Null = off.</param>
public sealed record SaveDockerDomainRequest(string Hostname, string? Path, bool? StripPath, string Service, int? Port, bool? Https,
    Guid? RedirectToId, bool? Hsts = null);

/// <param name="DnsAddresses">The A / AAAA values seen by the last check.</param>
/// <param name="RouteError">Why the last sync failed (no secret).</param>
/// <param name="Warnings">Non-blocking notes, e.g. the same hostname used on another Docker host of the workspace.</param>
/// <param name="CertIssuer">Issuer of the served certificate.</param>
/// <param name="CertError">Why the certificate is not issued (handshake error or the proxy's ACME error), or why it could not be checked.</param>
/// <param name="CertHint">What to do about a certificate that is not issued; null when there is nothing to do.</param>
/// <param name="CertRenewBy">The proxy should have renewed the served certificate before this; null without an issued or staging certificate.</param>
/// <param name="CertRenewalOverdue">Past <paramref name="CertRenewBy"/> with the same certificate: the proxy's renewal fails (<paramref name="CertError"/> says why when its log does).</param>
public sealed record DockerDomainResponse(
    Guid Id,
    string Hostname,
    string Path,
    bool StripPath,
    string Service,
    int Port,
    bool Https,
    Guid? RedirectToId,
    bool Generated,
    DomainRouteStatus RouteStatus,
    string? RouteError,
    DateTime? RouteSyncedAt,
    DomainDnsStatus DnsStatus,
    IReadOnlyList<string> DnsAddresses,
    DateTime? DnsCheckedAt,
    DomainCertStatus CertStatus,
    DateTime? CertNotAfter,
    DateTime CreatedAt,
    IReadOnlyList<string> Warnings,
    string? CertIssuer = null,
    string? CertError = null,
    string? CertHint = null,
    DateTime? CertCheckedAt = null,
    bool Hsts = false,
    DateTime? CertRenewBy = null,
    bool CertRenewalOverdue = false);

/// <summary>The Domains tab of a Docker application.</summary>
/// <param name="Services">The compose services a domain may target.</param>
/// <param name="Proxy">The host's proxy, from stored state.</param>
/// <param name="PublicIpv4">The address A records must point to; null = unknown (detect it on the Docker host).</param>
/// <param name="DefaultPorts">Per service, the container port a domain saved without one targets.</param>
public sealed record DockerDomainListResponse(
    IReadOnlyList<DockerDomainResponse> Domains,
    IReadOnlyList<string> Services,
    DockerProxyStateResponse Proxy,
    string? PublicIpv4,
    string? PublicIpv6,
    int MaxDomains,
    IReadOnlyDictionary<string, int> DefaultPorts);

/// <param name="AppId">The proxy application (open it for logs, runs, version); null when none exists.</param>
/// <param name="Version">The Traefik version input.</param>
public sealed record DockerProxyStateResponse(DockerProxyStatus Status, Guid? AppId, string? AppName, string? Version, DateTime? CheckedAt);

/// <summary>A DNS record to create at the DNS provider.</summary>
/// <param name="Type"><c>A</c> or <c>AAAA</c>.</param>
/// <param name="Name">The full hostname.</param>
public sealed record DnsRecordResponse(string Type, string Name, string Value);

/// <param name="Records">Only domains whose DNS is not OK (and not generated).</param>
/// <param name="Bind">The same records as BIND zone lines (copy all).</param>
/// <param name="Hint">A note, e.g. no public IPv4 known yet.</param>
public sealed record DnsEntriesResponse(IReadOnlyList<DnsRecordResponse> Records, string Bind, string? Hint);

/// <summary>The proxy card of a Docker host.</summary>
/// <param name="AcmeEmail">The Let's Encrypt account email input.</param>
/// <param name="Staging">Certificates come from Let's Encrypt's staging CA (not trusted; for tests).</param>
/// <param name="DomainCount">Domains of the host's applications.</param>
public sealed record DockerProxyResponse(
    Guid DockerHostId,
    DockerProxyStateResponse State,
    string? AcmeEmail,
    bool Staging,
    string? PublicIpv4,
    string? PublicIpv6,
    int DomainCount);

/// <param name="AcmeEmail">Let's Encrypt account email (expiry notices); null = none.</param>
/// <param name="Staging">Use Let's Encrypt's staging CA (tests; avoids rate limits); null = false.</param>
/// <param name="Version">Traefik image tag; null = the template's default.</param>
public sealed record InstallDockerProxyRequest(string? AcmeEmail, bool? Staging, string? Version);

/// <param name="RunId">The apply run that installs the proxy (watch it like any Docker application run).</param>
public sealed record DockerProxyInstallResponse(Guid AppId, Guid RunId, DockerProxyResponse Proxy);

/// <param name="Staging">True: Let's Encrypt's staging CA (untrusted test certificates); false: production. Required.</param>
public sealed record SetDockerProxyCaRequest(bool? Staging);

/// <param name="RunId">The proxy's apply run that switches the CA; null when the proxy already used that CA (nothing changed).</param>
public sealed record DockerProxyCaResponse(Guid? RunId, DockerProxyResponse Proxy);

/// <summary>Null or empty clears an address.</summary>
public sealed record SetDockerHostAddressesRequest(string? PublicIpv4, string? PublicIpv6);
