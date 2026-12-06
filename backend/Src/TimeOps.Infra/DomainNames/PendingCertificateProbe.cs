using TimeOps.Application.Features.DomainNames;
using TimeOps.Domains.Entities;

namespace TimeOps.Infra.DomainNames;

/// <summary>
/// TODO (D1 follow-up): the SSH TLS probe of the spec ("Certificate status": <c>openssl s_client -connect 127.0.0.1:443
/// -servername &lt;host&gt;</c> on the host, issuer / not-after, Traefik's default certificate = pending). Until then every
/// HTTPS domain reads <see cref="DomainCertStatus.NotChecked"/>; replace this registration only.
/// </summary>
public sealed class PendingCertificateProbe : ICertificateProbe
{
    public Task<IReadOnlyDictionary<string, (DomainCertStatus Status, DateTime? NotAfter)>> ProbeAsync(Guid workspaceId, Guid dockerHostId,
        IReadOnlyList<string> hostnames, CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<string, (DomainCertStatus, DateTime?)>>(
            hostnames.Distinct(StringComparer.Ordinal).ToDictionary(h => h, _ => (DomainCertStatus.NotChecked, (DateTime?)null), StringComparer.Ordinal));
}
