namespace TimeOps.Application.Features.Settings;

/// <summary>The outbox worker (read through <see cref="ISettingsService.GetOutbox"/>; docs/outbox.md).</summary>
/// <param name="PollInterval">The worker reads due messages this often when nothing wakes it.</param>
/// <param name="Lease">A claim's lease; renewed every third of it while the handler runs. Past it, the worker counts as dead.</param>
/// <param name="RetryBase">First backoff after a failure; doubles per attempt up to <paramref name="RetryMax"/>.</param>
/// <param name="Retention">Processed messages are deleted after this (failed ones are kept).</param>
/// <param name="BatchSize">Groups run per round.</param>
public sealed record OutboxSettings(TimeSpan PollInterval, TimeSpan Lease, TimeSpan RetryBase, TimeSpan RetryMax, TimeSpan Retention, int BatchSize);

/// <summary>The <c>Outbox</c> section; the defaults apply when it is absent. Validated at start.</summary>
public sealed class OutboxOptions
{
    public const string SectionName = "Outbox";
    public const int DefaultPollIntervalSeconds = 10;
    public const int DefaultLeaseSeconds = 120;
    public const int DefaultRetryBaseSeconds = 5;
    public const int DefaultRetryMaxSeconds = 300;
    public const int DefaultRetentionHours = 24;
    public const int DefaultBatchSize = 20;

    public int PollIntervalSeconds { get; set; } = DefaultPollIntervalSeconds;

    public int LeaseSeconds { get; set; } = DefaultLeaseSeconds;

    public int RetryBaseSeconds { get; set; } = DefaultRetryBaseSeconds;

    public int RetryMaxSeconds { get; set; } = DefaultRetryMaxSeconds;

    public int RetentionHours { get; set; } = DefaultRetentionHours;

    public int BatchSize { get; set; } = DefaultBatchSize;

    public bool IsValid() =>
        PollIntervalSeconds is >= 1 and <= 3600
        && LeaseSeconds is >= 15 and <= 3600
        && RetryBaseSeconds is >= 1 and <= 3600
        && RetryMaxSeconds >= RetryBaseSeconds && RetryMaxSeconds <= 86_400
        && RetentionHours is >= 1 and <= 720
        && BatchSize is >= 1 and <= 500;
}
