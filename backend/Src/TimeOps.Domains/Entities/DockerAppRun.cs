using TimeOps.Domains.Share;
using TimeOps.EfCore.Extensions.Entities;

namespace TimeOps.Domains.Entities;

public enum DockerAppRunMode
{
    /// <summary><c>compose config</c> on the run's compose file; nothing on the host changes.</summary>
    Plan,
    Apply,
    Uninstall,
}

/// <summary>
/// One plan / apply / uninstall of a Docker application. Same rules as <see cref="AppRun"/> (.claude/rules/jobs.md): the
/// table is the source of truth, a running run has an owner and a lease, it executes its own snapshot of the compose
/// file. No foreign key to the application: history survives its deletion.
/// </summary>
public sealed class DockerAppRun : AggregateRoot
{
    public const int TriggeredByMaxLength = 500;
    public const int OwnerIdMaxLength = 200;
    public const int ErrorMessageMaxLength = 4000;
    public const int StepsJsonMaxLength = 32000;
    public const int ContainersJsonMaxLength = DockerApp.ContainersJsonMaxLength;
    /// <summary>JSON list of the changes <c>compose up --dry-run</c> reported (kind, name, service, action).</summary>
    public const int ChangesJsonMaxLength = 32000;

    /// <param name="variableGroupIdsJson">Ordered JSON list of the variable groups the run resolves from (the application's, or the run it repeats).</param>
    /// <param name="templateValuesCiphertext">The template's secret input values (the application's, or the run it repeats); null = none.</param>
    /// <param name="configVersion">The application's <see cref="DockerApp.ConfigVersion"/> (or the repeated run's).</param>
    public DockerAppRun(DockerApp app, DockerAppRunMode mode, string composeCiphertext, string variableGroupIdsJson, string? templateValuesCiphertext,
        int configVersion, string triggeredBy, DateTime now)
        : base(createdBy: triggeredBy, createdAt: now)
    {
        WorkspaceId = app.WorkspaceId;
        AppId = app.Id;
        DockerHostId = app.DockerHostId;
        AppName = app.Name;
        ComposeProject = app.ComposeProject;
        Mode = mode;
        ArgumentException.ThrowIfNullOrWhiteSpace(composeCiphertext);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(composeCiphertext.Length, DockerApp.ComposeCiphertextMaxLength, nameof(composeCiphertext));
        ComposeCiphertext = composeCiphertext;
        TimeoutSeconds = app.TimeoutSeconds;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(variableGroupIdsJson.Length, App.VariableGroupIdsJsonMaxLength, nameof(variableGroupIdsJson));
        VariableGroupIdsJson = variableGroupIdsJson;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(templateValuesCiphertext?.Length ?? 0, DockerApp.TemplateValuesCiphertextMaxLength,
            nameof(templateValuesCiphertext));
        TemplateValuesCiphertext = templateValuesCiphertext;
        ConfigVersion = configVersion;
        ArgumentException.ThrowIfNullOrWhiteSpace(triggeredBy);
        TriggeredBy = triggeredBy.Length <= TriggeredByMaxLength ? triggeredBy : triggeredBy[..TriggeredByMaxLength];
        Status = RunStatus.Queued;
        QueuedAt = now;
    }

    private DockerAppRun()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid AppId { get; private set; }

    /// <summary>Lock scope: one active Docker application run per host.</summary>
    public Guid DockerHostId { get; private set; }

    public string AppName { get; private set; } = null!;

    /// <summary>The application's compose project when the run was queued (the application may be deleted meanwhile).</summary>
    public string ComposeProject { get; private set; } = null!;

    public DockerAppRunMode Mode { get; private set; }

    /// <summary>The application's compose ciphertext when the run was queued (same workspace and purpose).</summary>
    public string ComposeCiphertext { get; private set; } = null!;

    public int TimeoutSeconds { get; private set; }

    /// <summary>The application's configuration version this run executes; 1 for runs queued before versions existed.</summary>
    public int ConfigVersion { get; private set; }

    public RunStatus Status { get; private set; }

    public string TriggeredBy { get; private set; } = null!;

    public string? OwnerId { get; private set; }

    public DateTime? LeaseExpiresAt { get; private set; }

    public DateTime QueuedAt { get; private set; }

    public DateTime? StartedAt { get; private set; }

    public DateTime? FinishedAt { get; private set; }

    /// <summary>The revision a successful apply wrote.</summary>
    public int? Revision { get; private set; }

    public string? ErrorMessage { get; private set; }

    /// <summary>JSON: the run's steps (name, status, message, timestamps), written as they finish.</summary>
    public string? StepsJson { get; private set; }

    /// <summary>JSON: the project's containers when the run ended (plan: before any change).</summary>
    public string? ContainersJson { get; private set; }

    /// <summary>Ordered JSON list of the variable groups when the run was queued.</summary>
    public string VariableGroupIdsJson { get; private set; } = App.EmptyList;

    /// <summary>Snapshot of the application's <see cref="DockerApp.TemplateValuesCiphertext"/> (copied as is); null = none.</summary>
    public string? TemplateValuesCiphertext { get; private set; }

    /// <summary>JSON object: secret name → group and version this run applied; null until the run resolved its secrets.</summary>
    public string? SecretVersionsJson { get; private set; }

    /// <summary>JSON object: variable name → group and value this run applied (not secret); null until the run resolved its variables.</summary>
    public string? VariableValuesJson { get; private set; }

    public IReadOnlyList<Guid> VariableGroupIds() => App.ReadVariableGroupIds(VariableGroupIdsJson, WorkspaceId);

    public void RecordSecrets(string versionsJson)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(versionsJson.Length, AppRun.SecretVersionsJsonMaxLength, nameof(versionsJson));
        SecretVersionsJson = versionsJson;
    }

    public void RecordVariables(string valuesJson)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(valuesJson.Length, AppRun.VariableValuesJsonMaxLength, nameof(valuesJson));
        VariableValuesJson = valuesJson;
    }

    /// <summary>JSON: what the apply would do (plan) or did (apply), from <c>compose up --dry-run</c>; null before that step.</summary>
    public string? ChangesJson { get; private set; }

    public long LogBytes { get; private set; }

    public bool LogTruncated { get; private set; }

    public long LastSeq { get; private set; }

    public bool IsActive => Status is RunStatus.Queued or RunStatus.Running;

    public void RecordSteps(string stepsJson)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(stepsJson.Length, StepsJsonMaxLength, nameof(stepsJson));
        StepsJson = stepsJson;
    }

    public void RecordContainers(string containersJson)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(containersJson.Length, ContainersJsonMaxLength, nameof(containersJson));
        ContainersJson = containersJson;
    }

    public void RecordChanges(string changesJson)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(changesJson.Length, ChangesJsonMaxLength, nameof(changesJson));
        ChangesJson = changesJson;
    }

    public void RecordRevision(int revision) => Revision = revision;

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
}

/// <summary>A chunk of a Docker application run's log lines (<see cref="SeqFrom"/>..<see cref="SeqTo"/>), like <see cref="AppRunLog"/>.</summary>
public sealed class DockerAppRunLog : Entity<Guid>
{
    public const int ContentMaxLength = ProvisionRunLog.ContentMaxLength;

    public DockerAppRunLog(Guid workspaceId, Guid runId, Guid? stepId, long seqFrom, long seqTo, string content, DateTime now)
        : base(Guid.CreateVersion7())
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(content.Length, ContentMaxLength, nameof(content));
        WorkspaceId = workspaceId;
        RunId = runId;
        StepId = stepId;
        SeqFrom = seqFrom;
        SeqTo = seqTo;
        Content = content;
        CreatedAt = now;
    }

    private DockerAppRunLog()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid RunId { get; private set; }

    public Guid? StepId { get; private set; }

    public long SeqFrom { get; private set; }

    public long SeqTo { get; private set; }

    public string Content { get; private set; } = null!;

    public DateTime CreatedAt { get; private set; }
}
