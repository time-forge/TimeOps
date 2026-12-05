namespace TimeOps.Application.Features.Settings;

/// <summary>Background health checks of applications (read through <see cref="ISettingsService.GetHealthCheck"/>).</summary>
public sealed record HealthCheckSettings(bool Enabled, TimeSpan Interval, int MaxParallelism, TimeSpan AppTimeout);

/// <summary>Fields and validation shared by the health check sections (one per application kind).</summary>
public abstract class HealthCheckOptionsBase
{
    public const int DefaultIntervalSeconds = 300;
    public const int MinIntervalSeconds = 60;
    public const int DefaultMaxParallelism = 4;
    public const int MaxParallelismLimit = 16;
    public const int DefaultAppTimeoutSeconds = 30;
    public const int MinAppTimeoutSeconds = 5;
    public const int MaxAppTimeoutSeconds = 300;

    /// <summary>Background checks on/off (tests turn them off and call the services directly).</summary>
    public bool Enabled { get; set; } = true;

    public int IntervalSeconds { get; set; } = DefaultIntervalSeconds;

    public int MaxParallelism { get; set; } = DefaultMaxParallelism;

    public int AppTimeoutSeconds { get; set; } = DefaultAppTimeoutSeconds;

    public bool IsValid() =>
        IntervalSeconds >= MinIntervalSeconds
        && MaxParallelism is >= 1 and <= MaxParallelismLimit
        && AppTimeoutSeconds is >= MinAppTimeoutSeconds and <= MaxAppTimeoutSeconds;
}

/// <summary>The <c>HealthCheck</c> section (cluster applications); the defaults apply when it is absent. Validated at start.</summary>
public sealed class HealthCheckOptions : HealthCheckOptionsBase
{
    public const string SectionName = "HealthCheck";
}

/// <summary>
/// The <c>DockerHealthCheck</c> section: Docker applications, checked over SSH (one connection per application), so a
/// longer per-application timeout by default.
/// </summary>
public sealed class DockerHealthCheckOptions : HealthCheckOptionsBase
{
    public const string SectionName = "DockerHealthCheck";
    public const int DefaultDockerAppTimeoutSeconds = 60;

    public DockerHealthCheckOptions() => AppTimeoutSeconds = DefaultDockerAppTimeoutSeconds;
}
