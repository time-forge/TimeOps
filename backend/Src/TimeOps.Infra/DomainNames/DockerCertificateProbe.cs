using System.Net;
using System.Net.Sockets;
using TimeOps.Application.Features.DomainNames;
using TimeOps.Application.Features.Settings;
using TimeOps.Docker;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Docker;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Infra.DomainNames;

/// <summary>
/// <see cref="ICertificateProbe"/> for Docker hosts (spec 2026-12-06-certificates-design "C1"): one SSH session, one local
/// forward to the host's <c>127.0.0.1:443</c> (the proxy), one TLS handshake with SNI per hostname. Nothing is installed
/// on the host and no key is ever seen. Any failure to reach the host or the proxy is <see cref="DomainCertStatus.NotChecked"/>.
/// </summary>
public sealed class DockerCertificateProbe(
    IDockerHostRepository hosts,
    DockerHostSessions sessions,
    ITlsInspector inspector,
    ISettingsService settings,
    TimeProvider time) : ICertificateProbe
{
    public const int HttpsPort = 443;
    private const string HostGone = "The Docker host no longer exists.";

    public async Task<IReadOnlyDictionary<string, CertificateObservation>> ProbeAsync(Guid workspaceId, Guid dockerHostId,
        IReadOnlyList<string> hostnames, CancellationToken ct)
    {
        var names = hostnames.Distinct(StringComparer.Ordinal).ToList();
        if (names.Count == 0) return new Dictionary<string, CertificateObservation>(StringComparer.Ordinal);
        var host = await hosts.FindAsync(workspaceId, dockerHostId, ct);
        if (host is null) return NotChecked(names, HostGone);

        var timeout = settings.GetCertificates().ProbeTimeout;
        var results = new Dictionary<string, CertificateObservation>(StringComparer.Ordinal);
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            await using var forward = await session.ForwardLocalAsync(HttpsPort, ct);
            TlsDial dial = async token =>
            {
                var client = new TcpClient();
                try
                {
                    await client.ConnectAsync(IPAddress.Loopback, forward.LocalPort, token);
                    return client.GetStream(); // the stream owns the socket
                }
                catch
                {
                    client.Dispose();
                    throw;
                }
            };
            foreach (var name in names)
            {
                var (peer, error) = await inspector.InspectAsync(dial, name, timeout, ct);
                results[name] = CertificateClassifier.Classify(name, peer, error, time.GetUtcNow().UtcDateTime);
            }
        }
        catch (Exception error) when (error is DockerHostConnectException or SshConnectException or IOException or SocketException
                                          or TimeoutException or InvalidOperationException)
        {
            foreach (var name in names.Where(n => !results.ContainsKey(n))) results[name] = NotCheckedObservation(error.Message);
        }
        return results;
    }

    private static Dictionary<string, CertificateObservation> NotChecked(IEnumerable<string> names, string reason) =>
        names.ToDictionary(n => n, _ => NotCheckedObservation(reason), StringComparer.Ordinal);

    private static CertificateObservation NotCheckedObservation(string reason) => new(DomainCertStatus.NotChecked, null, null, reason);
}
