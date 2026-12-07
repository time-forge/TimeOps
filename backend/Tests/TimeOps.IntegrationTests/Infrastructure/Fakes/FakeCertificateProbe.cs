using System.Collections.Concurrent;
using TimeOps.Application.Features.DomainNames;
using TimeOps.Domains.Entities;

namespace TimeOps.IntegrationTests.Infrastructure.Fakes;

/// <summary>
/// <see cref="ICertificateProbe"/> without SSH or TLS: answers per hostname from <see cref="Served"/> (default: not checked,
/// like an unreachable proxy) and records every probed hostname.
/// </summary>
public sealed class FakeCertificateProbe : ICertificateProbe
{
    public ConcurrentDictionary<string, CertificateObservation> Served { get; } = new(StringComparer.Ordinal);

    public ConcurrentQueue<string> Probed { get; } = new();

    /// <summary>Called before answering (e.g. to change a domain while the probe "runs").</summary>
    public Func<Task>? BeforeAnswer { get; set; }

    public async Task<IReadOnlyDictionary<string, CertificateObservation>> ProbeAsync(Guid workspaceId, Guid dockerHostId,
        IReadOnlyList<string> hostnames, CancellationToken ct)
    {
        if (BeforeAnswer is { } before) await before();
        var result = new Dictionary<string, CertificateObservation>(StringComparer.Ordinal);
        foreach (var name in hostnames.Distinct(StringComparer.Ordinal))
        {
            Probed.Enqueue(name);
            result[name] = Served.TryGetValue(name, out var served) ? served : new CertificateObservation(DomainCertStatus.NotChecked, null, null, null);
        }
        return result;
    }
}
