using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Settings;
using TimeOps.Domains.Repositories;

namespace TimeOps.Api.Workers;

/// <summary>
/// Certificate status of Docker domains (spec 2026-12-06-certificates-design "C1"): every
/// <see cref="CertificateSettings.CheckInterval"/>, probes the hosts with a certificate due (pending ones every round,
/// issued ones once per <see cref="CertificateSettings.RecheckInterval"/>). Observation only: no lease (the probe is
/// read-only and the save keeps a newer user change), no run lock, never writes to the proxy. A failing host is logged
/// and tried again next round.
/// </summary>
public sealed class DockerCertificateWorker(
    IServiceScopeFactory scopes,
    TimeProvider time,
    ILogger<DockerCertificateWorker> logger) : BackgroundService
{
    /// <summary>One host's probe (SSH + one handshake per domain) is bounded by this.</summary>
    private static readonly TimeSpan HostTimeout = TimeSpan.FromMinutes(2);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                CertificateSettings settings;
                await using (var scope = scopes.CreateAsyncScope())
                    settings = scope.ServiceProvider.GetRequiredService<ISettingsService>().GetCertificates();
                await Task.Delay(settings.CheckInterval, time, stoppingToken);
                if (settings.Enabled) await RunRoundAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error)
            {
                logger.LogError(error, "Certificate check round failed");
            }
        }
    }

    /// <summary>One pass over the hosts with a certificate due (tests call it directly).</summary>
    public async Task RunRoundAsync(CancellationToken ct)
    {
        IReadOnlyList<(Guid WorkspaceId, Guid HostId)> targets;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var settings = scope.ServiceProvider.GetRequiredService<ISettingsService>().GetCertificates();
            var now = time.GetUtcNow().UtcDateTime;
            targets = await scope.ServiceProvider.GetRequiredService<IDockerAppRepository>()
                .ListHostsWithDueCertificatesAsync(now - settings.RetryInterval, now - settings.RecheckInterval, ct);
        }

        foreach (var (workspaceId, hostId) in targets)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(HostTimeout);
                await scope.ServiceProvider.GetRequiredService<IDockerCertificateCheck>().CheckHostAsync(workspaceId, hostId, timeout.Token);
            }
            catch (Exception error) when (!ct.IsCancellationRequested)
            {
                logger.LogWarning(error, "Certificate check of Docker host {HostId} failed", hostId);
            }
        }
    }
}
