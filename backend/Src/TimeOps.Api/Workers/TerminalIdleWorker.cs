using Microsoft.Extensions.Options;
using TimeOps.Application.Features.Terminal;

namespace TimeOps.Api.Workers;

/// <summary>Closes terminal sessions without input for <see cref="TerminalOptions.IdleTimeoutMinutes"/>.</summary>
public sealed class TerminalIdleWorker(
    IServiceScopeFactory scopes,
    IOptions<TerminalOptions> options,
    TimeProvider time,
    ILogger<TerminalIdleWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.Value.IdleCheckInterval, time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var closed = await scope.ServiceProvider.GetRequiredService<ITerminalService>().CloseIdleAsync(time.GetUtcNow().UtcDateTime);
                if (closed > 0) logger.LogInformation("Closed {Count} idle terminal session(s)", closed);
            }
            catch (Exception error) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(error, "Terminal idle check failed");
            }
        }
    }
}
