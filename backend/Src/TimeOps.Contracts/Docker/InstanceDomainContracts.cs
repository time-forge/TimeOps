namespace TimeOps.Contracts.Docker;

/// <summary>Where the instance domain is served (spec 2026-12-07-instance-domain-design).</summary>
public enum InstanceDomainTargetKind
{
    /// <summary>The proxy of a Docker host that runs TimeOps (compose project <c>timeops</c>).</summary>
    DockerHost,

    /// <summary>A cluster's ingress: not supported yet.</summary>
    Cluster,
}

/// <summary>Gives TimeOps itself a domain on the proxy of the host it runs on.</summary>
/// <param name="TargetId">The Docker host id (cluster id later).</param>
/// <param name="Hostname">e.g. <c>timeops.example.com</c>; a name under a base domain is sent whole.</param>
/// <param name="Https">Let's Encrypt certificate + HTTP → HTTPS redirect; null = true.</param>
/// <param name="Hsts">Strict-Transport-Security (one year); needs HTTPS. Null = off.</param>
public sealed record SetInstanceDomainRequest(InstanceDomainTargetKind TargetKind, Guid TargetId, string Hostname, bool? Https = null,
    bool? Hsts = null);

/// <summary>A place the instance domain can be served from.</summary>
/// <param name="Name">The Docker host's name.</param>
public sealed record InstanceDomainTargetResponse(InstanceDomainTargetKind Kind, Guid Id, string Name, string? PublicIpv4, string? PublicIpv6);

/// <summary>Settings → Instance domain.</summary>
/// <param name="Targets">Docker hosts of the workspace whose proxy is installed.</param>
/// <param name="Target">Where the domain is served now; null without a domain.</param>
/// <param name="AppId">The <c>timeops</c> system application; null without a domain.</param>
/// <param name="Domain">The domain with its DNS, route and certificate status; null without one.</param>
public sealed record InstanceDomainResponse(IReadOnlyList<InstanceDomainTargetResponse> Targets, InstanceDomainTargetResponse? Target, Guid? AppId,
    DockerDomainResponse? Domain);
