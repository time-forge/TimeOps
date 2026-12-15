using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Settings;

namespace TimeOps.Api.Workers;

/// <summary>Closes the Files page's SFTP sessions nobody used for <c>ServerFiles:IdleTimeoutSeconds</c>.</summary>
public sealed class ServerFileIdleWorker(
    IServiceScopeFactory scopes,
    IServerFileSessions sessions,
    TimeProvider time,
    ILogger<ServerFileIdleWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await using var scope = scopes.CreateAsyncScope();
            var settings = scope.ServiceProvider.GetRequiredService<ISettingsService>().GetServerFiles();
            await Task.Delay(settings.IdleCheckInterval, time, stoppingToken);
            try
            {
                var closed = await sessions.CloseIdleAsync(time.GetUtcNow().UtcDateTime - settings.IdleTimeout);
                if (closed > 0) logger.LogInformation("Closed {Count} idle file session(s)", closed);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(error, "Idle check of file sessions failed");
            }
        }
    }
}
