namespace TimeOps.Application.Features.Servers;

/// <summary>Server monitoring (<c>Monitoring</c> section). Validated on start.</summary>
public sealed class MonitoringOptions
{
    public const string SectionName = "Monitoring";
    public const int DefaultSampleIntervalSeconds = 30;
    public const int MinSampleIntervalSeconds = 10;
    public const int MinRetentionMinutes = 5;
    public const int MaxParallelismLimit = 16;
    public const int MinConnectTimeoutSeconds = 3;
    public const int MaxConnectTimeoutSeconds = 60;

    /// <summary>Background sampling on/off (tests turn it off and call the monitoring service directly).</summary>
    public bool Enabled { get; set; } = true;

    public int SampleIntervalSeconds { get; set; } = DefaultSampleIntervalSeconds;

    public int RetentionMinutes { get; set; } = 60;

    public int MaxParallelism { get; set; } = 4;

    public int ConnectTimeoutSeconds { get; set; } = 10;

    public int CommandTimeoutSeconds { get; set; } = 20;

    public TimeSpan ConnectTimeout => TimeSpan.FromSeconds(ConnectTimeoutSeconds);

    public TimeSpan CommandTimeout => TimeSpan.FromSeconds(CommandTimeoutSeconds);

    public TimeSpan Retention => TimeSpan.FromMinutes(RetentionMinutes);

    public bool IsValid() =>
        SampleIntervalSeconds >= MinSampleIntervalSeconds
        && RetentionMinutes >= MinRetentionMinutes
        && MaxParallelism is >= 1 and <= MaxParallelismLimit
        && ConnectTimeoutSeconds is >= MinConnectTimeoutSeconds and <= MaxConnectTimeoutSeconds
        && CommandTimeoutSeconds >= ConnectTimeoutSeconds;
}
