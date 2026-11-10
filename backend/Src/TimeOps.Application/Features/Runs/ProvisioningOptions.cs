namespace TimeOps.Application.Features.Runs;

/// <summary><c>Provisioning</c> section; validated on start.</summary>
public sealed class ProvisioningOptions
{
    public const string SectionName = "Provisioning";

    public int MaxConcurrentRuns { get; set; } = 2;

    /// <summary>A running run whose lease is older than this is considered dead (interrupted).</summary>
    public int LeaseSeconds { get; set; } = 120;

    public int LeaseRenewSeconds { get; set; } = 30;

    public int DefaultStepTimeoutSeconds { get; set; } = 600;

    public int LogFlushMilliseconds { get; set; } = 1000;

    /// <summary>Characters per stored log chunk (≤ ProvisionRunLog.ContentMaxLength).</summary>
    public int LogChunkCharacters { get; set; } = 65536;

    /// <summary>Per-run cap; later lines are dropped and the run is marked "log truncated".</summary>
    public long MaxLogBytes { get; set; } = 20 * 1024 * 1024;

    public TimeSpan Lease => TimeSpan.FromSeconds(LeaseSeconds);

    public TimeSpan LeaseRenewInterval => TimeSpan.FromSeconds(LeaseRenewSeconds);

    public TimeSpan DefaultStepTimeout => TimeSpan.FromSeconds(DefaultStepTimeoutSeconds);

    public bool IsValid() =>
        MaxConcurrentRuns is >= 1 and <= 32
        && LeaseRenewSeconds >= 5 && LeaseSeconds >= LeaseRenewSeconds * 3
        && DefaultStepTimeoutSeconds >= 10
        && LogFlushMilliseconds is >= 100 and <= 10000
        && LogChunkCharacters is >= 1024 and <= TimeOps.Domains.Entities.ProvisionRunLog.ContentMaxLength
        && MaxLogBytes >= 1024 * 1024;
}
