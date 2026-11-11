using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

public enum RunStatus
{
    Queued,
    Running,
    Succeeded,
    Failed,
    Cancelled,
    /// <summary>Its process died (lease expired). Never re-run automatically: a step may have changed the machine.</summary>
    Interrupted,
}

/// <summary>
/// One profile applied to one server. The table is the source of truth (.claude/rules/jobs.md): a running run carries
/// its owner process and a lease the owner keeps extending.
/// </summary>
public sealed class ProvisionRun : AggregateRoot
{
    public const int ProfileMaxLength = 100;
    public const int ProfileHashMaxLength = 32;
    public const int InputsJsonMaxLength = 8000;
    public const int ServerNameMaxLength = Server.NameMaxLength;
    public const int ServerHostMaxLength = Server.HostMaxLength;
    public const int TriggeredByMaxLength = 500;
    public const int OwnerIdMaxLength = 200;
    public const int ErrorMessageMaxLength = 4000;
    public const int ProfileYamlMaxLength = ProvisionProfile.YamlMaxLength;
    public const int SourceTemplateMaxLength = ProvisionProfile.SourceTemplateMaxLength;

    public ProvisionRun(Guid workspaceId, Server server, string profile, string profileHash, bool checkMode, string inputsJson,
        int stepCount, string triggeredBy, DateTime now, string profileYaml, Guid? profileId = null, string? sourceTemplate = null)
        : base(createdBy: triggeredBy, createdAt: now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profileYaml);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(profileYaml.Length, ProfileYamlMaxLength, nameof(profileYaml));
        if (sourceTemplate is not null) ArgumentOutOfRangeException.ThrowIfGreaterThan(sourceTemplate.Length, SourceTemplateMaxLength, nameof(sourceTemplate));
        ProfileYaml = profileYaml;
        ProfileId = profileId;
        SourceTemplate = sourceTemplate;
        WorkspaceId = workspaceId;
        ServerId = server.Id;
        ServerName = server.Name;
        ServerHost = server.Host;
        Profile = Bounded(profile, ProfileMaxLength, nameof(profile));
        ProfileHash = Bounded(profileHash, ProfileHashMaxLength, nameof(profileHash));
        CheckMode = checkMode;
        InputsJson = Bounded(inputsJson, InputsJsonMaxLength, nameof(inputsJson));
        StepCount = stepCount;
        TriggeredBy = Bounded(triggeredBy, TriggeredByMaxLength, nameof(triggeredBy));
        Status = RunStatus.Queued;
        QueuedAt = now;
    }

    private ProvisionRun()
    {
    }

    public Guid WorkspaceId { get; private set; }

    /// <summary>The exact YAML this run executes (snapshot taken when it is queued).</summary>
    public string ProfileYaml { get; private set; } = null!;

    /// <summary>Workspace profile it was started from; no foreign key (history survives deletion).</summary>
    public Guid? ProfileId { get; private set; }

    /// <summary>Template it was started from, when it came straight from one.</summary>
    public string? SourceTemplate { get; private set; }

    /// <summary>No foreign key: history survives the server's deletion (name and host are snapshots).</summary>
    public Guid ServerId { get; private set; }

    public string ServerName { get; private set; } = null!;

    public string ServerHost { get; private set; } = null!;

    public string Profile { get; private set; } = null!;

    public string ProfileHash { get; private set; } = null!;

    /// <summary>Plan (dry-run): only `check` commands run.</summary>
    public bool CheckMode { get; private set; }

    /// <summary>Inputs as given; sensitive values are stored as "****".</summary>
    public string InputsJson { get; private set; } = null!;

    public int StepCount { get; private set; }

    public RunStatus Status { get; private set; }

    public string TriggeredBy { get; private set; } = null!;

    public string? OwnerId { get; private set; }

    public DateTime? LeaseExpiresAt { get; private set; }

    public DateTime QueuedAt { get; private set; }

    public DateTime? StartedAt { get; private set; }

    public DateTime? FinishedAt { get; private set; }

    public int CountOk { get; private set; }

    public int CountChanged { get; private set; }

    public int CountFailed { get; private set; }

    public int CountSkipped { get; private set; }

    public string? ErrorMessage { get; private set; }

    public long LogBytes { get; private set; }

    public bool LogTruncated { get; private set; }

    /// <summary>Last log line sequence written (lines are numbered per run, from 1).</summary>
    public long LastSeq { get; private set; }

    public bool IsActive => Status is RunStatus.Queued or RunStatus.Running;

    public void CountStep(string status)
    {
        switch (status)
        {
            case StepStatuses.Ok: CountOk++; break;
            case StepStatuses.Changed: CountChanged++; break;
            case StepStatuses.Failed: CountFailed++; break;
            default: CountSkipped++; break;
        }
    }

    public void RecordLog(long lastSeq, long bytes, bool truncated)
    {
        LastSeq = lastSeq;
        LogBytes = bytes;
        LogTruncated = truncated;
    }

    public void Finish(RunStatus status, string? error, DateTime now)
    {
        if (status is RunStatus.Queued or RunStatus.Running) throw new ArgumentOutOfRangeException(nameof(status));
        Status = status;
        ErrorMessage = error is null ? null : error.Length > ErrorMessageMaxLength ? error[..ErrorMessageMaxLength] : error;
        FinishedAt = now;
        OwnerId = null;
        LeaseExpiresAt = null;
    }

    private static string Bounded(string value, int max, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value.Length, max, name);
        return value;
    }
}

/// <summary>Stored step statuses (lowercase, same as the Api's JSON).</summary>
public static class StepStatuses
{
    public const string Running = "running";
    public const string Ok = "ok";
    public const string Changed = "changed";
    public const string Failed = "failed";
    public const string Skipped = "skipped";
}
