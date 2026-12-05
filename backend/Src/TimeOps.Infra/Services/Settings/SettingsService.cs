using Microsoft.Extensions.Options;
using TimeOps.Application.Features.Servers;
using TimeOps.Application.Features.Settings;
using TimeOps.Contracts.Servers;

namespace TimeOps.Infra.Services.Settings;

public sealed class SettingsService(IOptions<MonitoringOptions> monitoring, IOptions<HealthCheckOptions> healthCheck) : ISettingsService
{
    /// <summary>The UI polls as often as the Api samples: faster would only re-read the same numbers.</summary>
    public UiSettingsResponse GetUiSettings() => new(monitoring.Value.SampleIntervalSeconds);

    // TODO: read the database first once settings can be edited (admin page, validated, audited settings.update).
    public HealthCheckSettings GetHealthCheck()
    {
        var o = healthCheck.Value;
        return new HealthCheckSettings(o.Enabled, TimeSpan.FromSeconds(o.IntervalSeconds), o.MaxParallelism, TimeSpan.FromSeconds(o.AppTimeoutSeconds));
    }
}
