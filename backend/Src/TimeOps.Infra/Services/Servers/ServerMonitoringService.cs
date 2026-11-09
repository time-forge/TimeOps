using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TimeOps.Application.Features.Servers;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Infra.Services.Servers;

/// <summary>One scheduled visit per server: pinned host key only, metrics sample or a status explaining why not.</summary>
public sealed class ServerMonitoringService(
    IServerRepository servers,
    ICredentialRepository credentials,
    ServerSsh ssh,
    IOptions<MonitoringOptions> options,
    TimeProvider time,
    ILogger<ServerMonitoringService> logger) : IServerMonitoringService
{
    public async Task SampleAsync(Guid workspaceId, Guid serverId, CancellationToken ct)
    {
        var server = await servers.FindAsync(workspaceId, serverId, ct);
        if (server is null) return; // deleted since the worker listed it
        var credential = (await credentials.FindAsync(workspaceId, server.CredentialId, ct))!;

        try
        {
            var target = new SshTarget(server.Host, server.Port, server.Username, ssh.Decrypt(credential));
            // Facts come from create/update; a sample only refreshes metrics (and clears earlier failures).
            var probe = await ssh.ProbeAsync(target, server.HostKeyFingerprint, facts: false, metrics: true, ct);
            var now = time.GetUtcNow().UtcDateTime;
            var metrics = ServerSsh.ToDomain(probe.Metrics!);
            server.RecordSample(metrics, now, ServerSsh.Warning(server.Facts));
            credential.MarkUsed(now);
            await servers.AddSampleAsync(new ServerMetricSample(workspaceId, serverId, metrics, now), ct);
        }
        catch (SshConnectException error) when (error.Failure == SshFailure.HostKeyMismatch)
        {
            logger.LogWarning("Server {ServerId} presented host key {Fingerprint}, not the pinned one; not sampled",
                serverId, error.PresentedHostKey?.Fingerprint);
            server.MarkHostKeyChanged(ServerStatusReasons.HostKeyChanged(error.PresentedHostKey!.Fingerprint));
        }
        catch (SshConnectException error)
        {
            server.MarkUnreachable(error.Message);
        }
        catch (FormatException error)
        {
            server.RecordSampleFailure(ServerStatusReasons.MetricsUnreadable(error.Message), time.GetUtcNow().UtcDateTime);
        }
        catch (Exception error) when (!ct.IsCancellationRequested)
        {
            // Library failures, an unreadable stored secret, ...: never leave the server "Ready" with frozen metrics.
            logger.LogError(error, "Sampling server {ServerId} failed", serverId);
            server.MarkUnreachable(ServerStatusReasons.SampleFailed);
        }

        // The user may have changed or deleted the server during the visit: then this result is dropped.
        if (!await servers.TrySaveChangesAsync(ct))
            logger.LogDebug("Server {ServerId} changed while being sampled; sample discarded", serverId);
    }

    public Task<int> PruneAsync(CancellationToken ct) =>
        servers.DeleteSamplesBeforeAsync(time.GetUtcNow().UtcDateTime - options.Value.Retention, ct);
}
