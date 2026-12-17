using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TimeOps.Security.Rules;

namespace TimeOps.Security.AspNetCore.Rules;

/// <summary>
/// Loads the rules before the server accepts requests, then again every <see cref="SecurityRulesOptions.RefreshInterval"/>
/// for changes made by another process. Hosted services start in the order they are registered: register what prepares the
/// source (migrations) first.
/// </summary>
internal sealed class RuleRefresher(Snapshot<RuleSet> rules, SecurityRulesOptions options, ILogger<RuleRefresher> logger) : BackgroundService
{
    public override async Task StartAsync(CancellationToken cancellationToken)
    {
        await ReloadAsync(cancellationToken);
        await base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(options.RefreshInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken)) await ReloadAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The application stops.
        }
    }

    private async Task ReloadAsync(CancellationToken ct)
    {
        try
        {
            await rules.ReloadAsync(ct);
        }
        catch (Exception exception) when (!ct.IsCancellationRequested)
        {
            logger.LogError(exception, "Could not load the security rules; the last loaded ones stay in use.");
        }
    }
}
