using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

public enum AppRunMode
{
    /// <summary>Dry run: render and server-side apply with <c>dryRun=All</c>; nothing changes.</summary>
    Plan,
    Apply,
    Uninstall,
}

/// <summary>Object counts of a run, by action.</summary>
public readonly record struct AppRunCounts(int Created, int Updated, int Unchanged, int Conflict, int Pruned, int Failed);

/// <summary>
/// One plan / apply / uninstall of an application. Same rules as <see cref="ProvisionRun"/> (.claude/rules/jobs.md):
/// the table is the source of truth, a running run has an owner and a lease. It executes its own <b>snapshot</b> of the
/// application's source, so editing the application while the run is queued is safe. No foreign key to the
/// application: history survives its deletion (name and namespace are snapshots).
/// </summary>
public sealed class AppRun : AggregateRoot
{
    public const int AppNameMaxLength = App.NameMaxLength;
    public const int NamespaceMaxLength = App.NamespaceMaxLength;
    public const int RepoUrlMaxLength = App.RepoUrlMaxLength;
    public const int ChartMaxLength = App.ChartMaxLength;
    public const int VersionMaxLength = App.VersionMaxLength;
    public const int SourceCiphertextMaxLength = App.SourceCiphertextMaxLength;
    /// <summary>
    /// JSON object secret name → group and version applied, for each of <see cref="App.MaxSecretNames"/> names (≤ 100
    /// characters each, plus a group id and a version).
    /// </summary>
    public const int SecretVersionsJsonMaxLength = 20000;
    /// <summary>
    /// JSON object variable name → group and value applied, for <see cref="App.MaxSecretNames"/> names of
    /// <see cref="WorkspaceVariable.ValueMaxBytes"/> each, at up to 6 characters per byte once escaped.
    /// </summary>
    public const int VariableValuesJsonMaxLength = 3_000_000;
    /// <summary>JSON list of warnings (secret and object names, never values).</summary>
    public const int WarningsJsonMaxLength = 8000;
    public const int TriggeredByMaxLength = 500;
    public const int OwnerIdMaxLength = 200;
    public const int ErrorMessageMaxLength = 4000;
    public const int CommitShaMaxLength = 64;
    public const int CommitRefMaxLength = 255;
    public const int CommitSubjectMaxLength = 200;
    /// <summary>The fixed steps of a run (at most seven: a Git apply adds Fetch source) with status and message.</summary>
    public const int StepsJsonMaxLength = 32000;
    /// <summary>Per-object results (key, action, changed paths); trimmed by the service to fit.</summary>
    public const int ObjectsJsonMaxLength = 256000;

    /// <param name="configuredRevision">Git: the revision the user's configuration asked for (<see cref="ConfiguredRevisionFor"/>).</param>
    public AppRun(App app, AppRunMode mode, AppSnapshot snapshot, string triggeredBy, DateTime now, string? configuredRevision = null)
        : base(createdBy: triggeredBy, createdAt: now)
    {
        WorkspaceId = app.WorkspaceId;
        AppId = app.Id;
        ClusterId = app.ClusterId;
        AppName = app.Name;
        Namespace = app.Namespace;
        Mode = mode;
        SourceType = snapshot.SourceType;
        RepoUrl = Bounded(snapshot.RepoUrl, RepoUrlMaxLength, nameof(snapshot.RepoUrl));
        Chart = Bounded(snapshot.Chart, ChartMaxLength, nameof(snapshot.Chart));
        Version = Bounded(snapshot.Version, VersionMaxLength, nameof(snapshot.Version));
        ValuesCiphertext = Bounded(snapshot.ValuesCiphertext, SourceCiphertextMaxLength, nameof(snapshot.ValuesCiphertext));
        YamlCiphertext = Bounded(snapshot.YamlCiphertext, SourceCiphertextMaxLength, nameof(snapshot.YamlCiphertext));
        ManagedSecretName = Bounded(snapshot.ManagedSecretName, App.ManagedSecretNameMaxLength, nameof(snapshot.ManagedSecretName));
        ManagedSecretKeysJson = Bounded(snapshot.ManagedSecretKeysJson, App.SecretNamesJsonMaxLength, nameof(snapshot.ManagedSecretKeysJson))!;
        VariableGroupIdsJson = Bounded(snapshot.VariableGroupIdsJson, App.VariableGroupIdsJsonMaxLength, nameof(snapshot.VariableGroupIdsJson))!;
        SourceRepositoryId = snapshot.SourceRepositoryId;
        SourcePath = Bounded(snapshot.SourcePath, App.SourcePathMaxLength, nameof(snapshot.SourcePath));
        SourceRevision = Bounded(snapshot.SourceRevision, App.SourceRevisionMaxLength, nameof(snapshot.SourceRevision));
        ConfiguredRevision = Bounded(configuredRevision, App.SourceRevisionMaxLength, nameof(configuredRevision));
        ValueFilesJson = Bounded(snapshot.ValueFilesJson, App.ValueFilesJsonMaxLength, nameof(snapshot.ValueFilesJson))!;
        ArgumentException.ThrowIfNullOrWhiteSpace(triggeredBy);
        TriggeredBy = Bounded(triggeredBy, TriggeredByMaxLength, nameof(triggeredBy))!;
        Status = RunStatus.Queued;
        QueuedAt = now;
    }

    private AppRun()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid AppId { get; private set; }

    /// <summary>Lock scope: one active application run per cluster.</summary>
    public Guid ClusterId { get; private set; }

    public string AppName { get; private set; } = null!;

    public string Namespace { get; private set; } = null!;

    public AppRunMode Mode { get; private set; }

    public AppSourceType SourceType { get; private set; }

    public string? RepoUrl { get; private set; }

    public string? Chart { get; private set; }

    public string? Version { get; private set; }

    /// <summary>The application's values ciphertext when the run was queued (same workspace and purpose).</summary>
    public string? ValuesCiphertext { get; private set; }

    /// <summary>The application's YAML ciphertext when the run was queued.</summary>
    public string? YamlCiphertext { get; private set; }

    /// <summary>The application's managed Secret when the run was queued (keys = secret names; values resolved at execution).</summary>
    public string? ManagedSecretName { get; private set; }

    public string ManagedSecretKeysJson { get; private set; } = App.EmptyList;

    /// <summary>Ordered JSON list of the variable groups when the run was queued; <c>[]</c> = the default group (older runs).</summary>
    public string VariableGroupIdsJson { get; private set; } = App.EmptyList;

    /// <summary>JSON object: secret name → version this run applied; null until the run resolved its secrets.</summary>
    public string? SecretVersionsJson { get; private set; }

    /// <summary>JSON object: variable name → group and value this run applied (not secret); null until the run resolved its variables.</summary>
    public string? VariableValuesJson { get; private set; }

    /// <summary>JSON list of warnings (e.g. a secret value rendered outside a Secret); names only.</summary>
    public string? WarningsJson { get; private set; }

    public RunStatus Status { get; private set; }

    public string TriggeredBy { get; private set; } = null!;

    public string? OwnerId { get; private set; }

    public DateTime? LeaseExpiresAt { get; private set; }

    public DateTime QueuedAt { get; private set; }

    public DateTime? StartedAt { get; private set; }

    public DateTime? FinishedAt { get; private set; }

    /// <summary>The revision a successful apply wrote.</summary>
    public int? Revision { get; private set; }

    public int CountCreated { get; private set; }

    public int CountUpdated { get; private set; }

    public int CountUnchanged { get; private set; }

    public int CountConflict { get; private set; }

    public int CountPruned { get; private set; }

    public int CountFailed { get; private set; }

    public string? ErrorMessage { get; private set; }

    /// <summary>JSON: the run's steps (name, status, message, timestamps), written as they finish.</summary>
    public string? StepsJson { get; private set; }

    /// <summary>JSON: per-object results of the plan / apply / uninstall (never values).</summary>
    public string? ObjectsJson { get; private set; }

    public long LogBytes { get; private set; }

    public bool LogTruncated { get; private set; }

    public long LastSeq { get; private set; }

    public bool IsActive => Status is RunStatus.Queued or RunStatus.Running;

    /// <summary>Git source (snapshot of the application's): repository, path, revision fetched, value files.</summary>
    public Guid? SourceRepositoryId { get; private set; }

    public string? SourcePath { get; private set; }
    public string? SourceRevision { get; private set; }

    /// <summary>
    /// Git: the revision the configuration asked for when this run's source was chosen (the application's revision, e.g.
    /// <c>HEAD</c> or <c>main</c>), while <see cref="SourceRevision"/> may be a pinned commit. "Source changed" compares
    /// the application's revision with this one. Null for other sources and for runs from before the column existed.
    /// </summary>
    public string? ConfiguredRevision { get; private set; }
    public string ValueFilesJson { get; private set; } = App.EmptyList;

    /// <summary>Git source: the commit this run fetched (null until Fetch source ran).</summary>
    public string? CommitSha { get; private set; }

    public string? CommitRef { get; private set; }
    public string? CommitSubject { get; private set; }

    public IReadOnlyList<string> ValueFiles() => App.ReadNames(ValueFilesJson);

    /// <summary>What Fetch source resolved and checked out.</summary>
    public void RecordCommit(string sha, string? @ref, string? subject)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sha);
        CommitSha = Bounded(sha, CommitShaMaxLength, nameof(sha));
        CommitRef = @ref is { Length: > CommitRefMaxLength } ? @ref[..CommitRefMaxLength] : @ref;
        CommitSubject = subject is { Length: > CommitSubjectMaxLength } ? subject[..CommitSubjectMaxLength] : subject;
    }

    /// <summary>
    /// What a run started from this one runs: the same source, with a Git revision pinned to the commit this run deployed,
    /// so "Run again" redeploys exactly that commit even after the branch moved.
    /// </summary>
    public AppSnapshot Snapshot() => new(SourceType, RepoUrl, Chart, Version, ValuesCiphertext, YamlCiphertext, ManagedSecretName, ManagedSecretKeysJson,
        VariableGroupIdsJson, SourceRepositoryId, SourcePath, CommitSha ?? SourceRevision, ValueFilesJson);

    public IReadOnlyList<Guid> VariableGroupIds() => App.ReadVariableGroupIds(VariableGroupIdsJson, WorkspaceId);

    /// <summary>
    /// The configured revision of a run started from <paramref name="app"/>'s configuration or from the run
    /// <paramref name="from"/>. A run started from a plan, or from the application's current (last successful) apply
    /// (run again, a secret's "save and apply"), keeps that run's configured revision: it pins the commit only to deploy
    /// exactly what was planned or deployed, the configuration did not change. From an older run (a rollback) the pinned
    /// commit is what was asked for, so the application shows as changed until its own source is applied again.
    /// </summary>
    /// <param name="fromIsCurrentApply"><paramref name="from"/> is the application's last successful apply.</param>
    public static string? ConfiguredRevisionFor(App app, AppRun? from, bool fromIsCurrentApply)
    {
        if (from is null) return app.SourceType == AppSourceType.Git ? app.SourceRevision : null;
        if (from.SourceType != AppSourceType.Git) return null;
        if (from.Mode != AppRunMode.Plan && !fromIsCurrentApply) return from.CommitSha ?? from.SourceRevision;
        // Runs from before the column kept only a pinned commit: their configured revision is the application's.
        return from.ConfiguredRevision
               ?? (from.CommitSha is not null && from.SourceRevision == from.CommitSha ? app.SourceRevision : from.SourceRevision);
    }

    public IReadOnlyList<string> ManagedSecretKeys() => App.ReadNames(ManagedSecretKeysJson);

    public void RecordSecrets(string versionsJson) =>
        SecretVersionsJson = Bounded(versionsJson, SecretVersionsJsonMaxLength, nameof(versionsJson));

    public void RecordVariables(string valuesJson) =>
        VariableValuesJson = Bounded(valuesJson, VariableValuesJsonMaxLength, nameof(valuesJson));

    public void RecordWarnings(string warningsJson) =>
        WarningsJson = Bounded(warningsJson, WarningsJsonMaxLength, nameof(warningsJson));

    public void RecordSteps(string stepsJson)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(stepsJson.Length, StepsJsonMaxLength, nameof(stepsJson));
        StepsJson = stepsJson;
    }

    public void RecordObjects(string objectsJson, AppRunCounts counts)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(objectsJson.Length, ObjectsJsonMaxLength, nameof(objectsJson));
        ObjectsJson = objectsJson;
        CountCreated = counts.Created;
        CountUpdated = counts.Updated;
        CountUnchanged = counts.Unchanged;
        CountConflict = counts.Conflict;
        CountPruned = counts.Pruned;
        CountFailed = counts.Failed;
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

    private static string? Bounded(string? value, int max, string name)
    {
        if (value is not null) ArgumentOutOfRangeException.ThrowIfGreaterThan(value.Length, max, name);
        return value;
    }
}
