using TimeOps.Application.Features.Outbox;
using TimeOps.Application.Features.Settings;

namespace TimeOps.Api.Workers;

/// <summary>
/// Runs outbox rounds (docs/outbox.md): right away while groups were run, else waits for a save's wake-up
/// (<see cref="IOutboxSignal"/>) or the poll interval. A failing round is logged and retried.
/// </summary>
public sealed class OutboxWorker(
    IOutboxProcessor processor,
    IOutboxSignal signal,
    IServiceScopeFactory scopes,
    ILogger<OutboxWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (await processor.RunRoundAsync(stoppingToken) > 0) continue;
                TimeSpan poll;
                await using (var scope = scopes.CreateAsyncScope())
                    poll = scope.ServiceProvider.GetRequiredService<ISettingsService>().GetOutbox().PollInterval;
                await signal.WaitAsync(poll, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error)
            {
                logger.LogError(error, "Outbox round failed");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }
}
