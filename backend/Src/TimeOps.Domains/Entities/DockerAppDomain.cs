using System.Text.RegularExpressions;
using TimeOps.EfCore.Extensions.Entities;

namespace TimeOps.Domains.Entities;

/// <summary>What the last DNS check of a domain found (public resolvers, compared with the host's public addresses).</summary>
public enum DomainDnsStatus
{
    NotChecked,
    Ok,
    Mismatch,
    Missing,

    /// <summary>Behind Cloudflare's proxy (orange cloud): the records point to Cloudflare; counts as OK.</summary>
    Proxied,

    /// <summary>Generated <c>sslip.io</c> domain: resolves by construction.</summary>
    Skipped,
}

/// <summary>Whether the proxy routes the domain (set by the route sync, never by an app run).</summary>
public enum DomainRouteStatus
{
    /// <summary>Saved, not routed yet: the route sync picks it up.</summary>
    Pending,

    /// <summary>In the route file of a running proxy.</summary>
    Active,

    Failed,

    /// <summary>No proxy installed or running on the Docker host.</summary>
    WaitingProxy,

    /// <summary>The application is not deployed.</summary>
    Inactive,
}

/// <summary>The certificate the proxy serves for the domain (from a TLS probe; never from the proxy's key store).</summary>
public enum DomainCertStatus
{
    /// <summary>HTTPS is off.</summary>
    None,
    Pending,
    Issued,

    /// <summary>Issued by Let's Encrypt's staging CA (not trusted by browsers).</summary>
    Staging,
    Failed,
    NotChecked,
}

/// <summary>
/// A hostname (+ path) routed by the Docker host's proxy to a service of a <see cref="DockerApp"/> (table
/// <c>docker_application_domains</c>; child of the application aggregate). Its state lives apart from the application's
/// runs: <see cref="RouteStatus"/> is written by the route sync only.
/// </summary>
public sealed partial class DockerAppDomain : AuditedEntity<Guid>
{
    public const int PathMaxLength = 200;
    public const int ServiceMaxLength = 63;
    public const int StatusMaxLength = 20;
    /// <summary>JSON list of the A / AAAA values seen last.</summary>
    public const int DnsAddressesMaxLength = 500;
    public const int RouteErrorMaxLength = 1000;
    public const string RootPath = "/";
    public const int MinPort = 1;
    public const int MaxPort = 65535;
    public const string EmptyList = "[]";

    internal DockerAppDomain(Guid workspaceId, Guid dockerAppId, Guid dockerHostId, Hostname hostname, string path, bool stripPath, string service,
        int port, bool https, Guid? redirectToId, bool generated, DomainRouteStatus routeStatus, string actor, DateTime now)
        : base(Guid.CreateVersion7())
    {
        WorkspaceId = workspaceId;
        DockerAppId = dockerAppId;
        DockerHostId = dockerHostId;
        Generated = generated;
        SetCreatedBy(actor, now);
        Set(hostname, path, stripPath, service, port, https, redirectToId);
        RouteStatus = routeStatus;
        DnsStatus = generated ? DomainDnsStatus.Skipped : DomainDnsStatus.NotChecked;
    }

    private DockerAppDomain()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid DockerAppId { get; private set; }

    /// <summary>Copied from the application (applications never move host): the per-host unique index.</summary>
    public Guid DockerHostId { get; private set; }

    public string Hostname { get; private set; } = null!;

    /// <summary>Starts with <c>/</c>; <see cref="RootPath"/> = the whole host.</summary>
    public string Path { get; private set; } = RootPath;

    /// <summary>Remove <see cref="Path"/> before forwarding (only with a non-root path).</summary>
    public bool StripPath { get; private set; }

    public string Service { get; private set; } = null!;

    /// <summary>The container port of <see cref="Service"/>.</summary>
    public int Port { get; private set; }

    public bool Https { get; private set; }

    /// <summary>Another domain of the same application this one redirects to (308); that one never redirects itself.</summary>
    public Guid? RedirectToId { get; private set; }

    /// <summary>A generated <c>sslip.io</c> name: HTTP only, no DNS check.</summary>
    public bool Generated { get; private set; }

    public DomainDnsStatus DnsStatus { get; private set; }

    public string? DnsAddressesJson { get; private set; }

    public DateTime? DnsCheckedAt { get; private set; }

    public DomainRouteStatus RouteStatus { get; private set; }

    public string? RouteError { get; private set; }

    public DateTime? RouteSyncedAt { get; private set; }

    public DomainCertStatus CertStatus { get; private set; }

    public DateTime? CertNotAfter { get; private set; }

    public DateTime? CertCheckedAt { get; private set; }

    /// <summary>
    /// Concurrency token: changes on every user-side change (save, sync now, apply), never by the route sync, so a sync that
    /// read the domain before such a change cannot overwrite its pending status.
    /// </summary>
    public Guid ChangeToken { get; private set; } = Guid.NewGuid();

    public static bool IsValidPath(string? path) => path is { Length: > 0 and <= PathMaxLength } && PathRegex().IsMatch(path) && !path.Contains("..", StringComparison.Ordinal);

    internal void Update(Hostname hostname, string path, bool stripPath, string service, int port, bool https, Guid? redirectToId, string actor, DateTime now)
    {
        Set(hostname, path, stripPath, service, port, https, redirectToId);
        ChangeToken = Guid.NewGuid();
        SetUpdatedBy(actor, now);
    }

    internal void MarkRoute(DomainRouteStatus status)
    {
        RouteStatus = status;
        ChangeToken = Guid.NewGuid();
        if (status == DomainRouteStatus.Pending) RouteError = null;
    }

    public void RecordRoute(DomainRouteStatus status, string? error, DateTime now)
    {
        RouteStatus = status;
        RouteError = error is null ? null : error.Length <= RouteErrorMaxLength ? error : error[..RouteErrorMaxLength];
        RouteSyncedAt = now;
    }

    public void RecordDns(DomainDnsStatus status, string addressesJson, DateTime now)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(addressesJson.Length, DnsAddressesMaxLength, nameof(addressesJson));
        DnsStatus = Generated ? DomainDnsStatus.Skipped : status;
        DnsAddressesJson = addressesJson;
        DnsCheckedAt = now;
    }

    public void RecordCert(DomainCertStatus status, DateTime? notAfter, DateTime now)
    {
        CertStatus = Https ? status : DomainCertStatus.None;
        CertNotAfter = notAfter;
        CertCheckedAt = now;
    }

    private void Set(Hostname hostname, string path, bool stripPath, string service, int port, bool https, Guid? redirectToId)
    {
        if (string.IsNullOrEmpty(hostname.Value)) throw new ArgumentException("Hostname is required.", nameof(hostname));
        if (!IsValidPath(path)) throw new ArgumentException("The path must start with '/' and hold no '..', query or fragment.", nameof(path));
        ArgumentException.ThrowIfNullOrWhiteSpace(service);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(service.Length, ServiceMaxLength, nameof(service));
        ArgumentOutOfRangeException.ThrowIfLessThan(port, MinPort, nameof(port));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, MaxPort, nameof(port));
        if (redirectToId is { } target && target == Id) throw new ArgumentException("A domain cannot redirect to itself.", nameof(redirectToId));
        var secure = !Generated && https;
        // A new domain, or HTTPS switched: the last probe no longer says anything.
        if (CertCheckedAt is null || Https != secure)
        {
            CertStatus = secure ? DomainCertStatus.NotChecked : DomainCertStatus.None;
            CertNotAfter = null;
        }
        if (Hostname != hostname.Value) DnsStatus = Generated ? DomainDnsStatus.Skipped : DomainDnsStatus.NotChecked;
        Hostname = hostname.Value;
        Path = path;
        StripPath = stripPath && path != RootPath;
        Service = service;
        Port = port;
        Https = secure;
        RedirectToId = redirectToId;
    }

    [GeneratedRegex(@"^/[A-Za-z0-9._~!$&'()*+,;=:@%/-]*$")]
    private static partial Regex PathRegex();
}
