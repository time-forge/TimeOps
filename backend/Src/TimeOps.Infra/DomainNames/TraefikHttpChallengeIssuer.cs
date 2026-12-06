using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.DomainNames;

namespace TimeOps.Infra.DomainNames;

/// <summary>
/// Let's Encrypt HTTP-01 through the proxy's <c>letsencrypt</c> resolver (configured by the <c>timeops-proxy</c> template).
/// D4 adds a DNS-01 issuer (token in the proxy); option B, TimeOps' own ACME client, would replace this class.
/// </summary>
public sealed class TraefikHttpChallengeIssuer : ICertificateIssuer
{
    public string? ResolverFor(bool https, bool generated) => https && !generated ? DockerProxy.CertResolver : null;
}
