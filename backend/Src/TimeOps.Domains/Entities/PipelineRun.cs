using System.Text.Json;
using TimeOps.Domains.Share;
using TimeOps.EfCore.Extensions.Entities;

namespace TimeOps.Domains.Entities;

/// <summary>
/// One execution of a <see cref="Pipeline"/>. Same rules as the other runs (.claude/rules/jobs.md): the table is the source
/// of truth, a running run has an owner and a lease. It executes its own YAML snapshot; its steps start runs of other
/// kinds (builds, Docker application runs), which keep their own logs.
/// </summary>
public sealed class PipelineRun : AggregateRoot
{
    public const int TagMaxLength = BuildRun.ImageTagMaxLength;
    public const int HostNameMaxLength = BuildRun.NameMaxLength;
    public const int CommitsJsonMaxLength = 64_000;
    public const int TriggeredByMaxLength = 500;
    public const int OwnerIdMaxLength = 200;
    public const int ApprovedEnvironmentsJsonMaxLength = 32_000;
    public const int ErrorMessageMaxLength = 4000;

    /// <param name="pipeline">Its last run number must already be this run's (<see cref="Pipeline.TakeRunNumber"/>).</param>
    /// <param name="commitsJson">The sources with the commits asked for; resolved when the run executes.</param>
    /// <param name="approvedEnvironments">The protected environments the user confirmed.</param>
    /// <param name="deployOf">The earlier run whose version is deployed again: its file is used, not the pipeline's current one.</param>
    public PipelineRun(Pipeline pipeline, string tag, Guid dockerHostId, string dockerHostName, string commitsJson, string triggeredBy, DateTime now,
        IReadOnlyCollection<Guid>? approvedEnvironments = null, PipelineRun? deployOf = null)
        : base(createdBy: triggeredBy, createdAt: now)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pipeline.LastRunNumber, 1, nameof(pipeline));
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(tag.Length, TagMaxLength, nameof(tag));
        if (dockerHostId == Guid.Empty) throw new ArgumentException("Docker host id is required.", nameof(dockerHostId));
        ArgumentException.ThrowIfNullOrWhiteSpace(dockerHostName);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(dockerHostName.Length, HostNameMaxLength, nameof(dockerHostName));
        ArgumentException.ThrowIfNullOrWhiteSpace(triggeredBy);
        WorkspaceId = pipeline.WorkspaceId;
        PipelineId = pipeline.Id;
        PipelineName = pipeline.Name;
        Number = pipeline.LastRunNumber;
        Yaml = deployOf?.Yaml ?? pipeline.Yaml;
        DeployOfRunId = deployOf is null ? null : deployOf.DeployOfRunId ?? deployOf.Id;
        if (approvedEnvironments?.Count > 0) ApprovedEnvironmentsJson = JsonSerializer.Serialize(approvedEnvironments);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ApprovedEnvironmentsJson?.Length ?? 0, ApprovedEnvironmentsJsonMaxLength,
            nameof(approvedEnvironments));
        Tag = tag;
        DockerHostId = dockerHostId;
        DockerHostName = dockerHostName;
        RecordCommits(commitsJson);
        TriggeredBy = triggeredBy.Length <= TriggeredByMaxLength ? triggeredBy : triggeredBy[..TriggeredByMaxLength];
        Status = RunStatus.Queued;
        QueuedAt = now;
    }

    private PipelineRun()
    {
    }

    public Guid WorkspaceId { get; private set; }

    /// <summary>Lock scope: one active run per pipeline.</summary>
    public Guid PipelineId { get; private set; }

    /// <summary>The pipeline's name when the run was started.</summary>
    public string PipelineName { get; private set; } = null!;

    public int Number { get; private set; }

    /// <summary>The tag of every image of this run.</summary>
    public string Tag { get; private set; } = null!;

    /// <summary>The file this run executes.</summary>
    public string Yaml { get; private set; } = null!;

    /// <summary>The host the file named when the run was started (no FK: history survives its deletion).</summary>
    public Guid DockerHostId { get; private set; }

    public string DockerHostName { get; private set; } = null!;

    /// <summary>JSON: source name, repository (id and name), branch, commit.</summary>
    public string CommitsJson { get; private set; } = null!;

    /// <summary>Set: nothing is built, only the deploy steps run, with the tag of that earlier run (the one that built it).</summary>
    public Guid? DeployOfRunId { get; private set; }

    /// <summary>JSON: ids of the protected environments confirmed at the start (the worker has no user to ask); null = none.</summary>
    public string? ApprovedEnvironmentsJson { get; private set; }

    public IReadOnlyList<Guid> ApprovedEnvironments() =>
        ApprovedEnvironmentsJson is null ? [] : JsonSerializer.Deserialize<List<Guid>>(ApprovedEnvironmentsJson) ?? [];

    public RunStatus Status { get; private set; }

    public string TriggeredBy { get; private set; } = null!;

    public string? OwnerId { get; private set; }

    public DateTime? LeaseExpiresAt { get; private set; }

    public DateTime QueuedAt { get; private set; }

    public DateTime? StartedAt { get; private set; }

    public DateTime? FinishedAt { get; private set; }

    public string? ErrorMessage { get; private set; }

    public void RecordCommits(string commitsJson)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commitsJson);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(commitsJson.Length, CommitsJsonMaxLength, nameof(commitsJson));
        CommitsJson = commitsJson;
    }

    public void Finish(RunStatus status, string? error, DateTime now)
    {
        if (status is RunStatus.Queued or RunStatus.Running) throw new ArgumentOutOfRangeException(nameof(status));
        Status = status;
        ErrorMessage = error is null || error.Length <= ErrorMessageMaxLength ? error : error[..ErrorMessageMaxLength];
        FinishedAt = now;
        OwnerId = null;
        LeaseExpiresAt = null;
    }
}

public enum PipelineStepStatus
{
    Pending,
    Running,
    Succeeded,
    Failed,
    Cancelled,

    /// <summary>TimeOps stopped while it ran.</summary>
    Interrupted,

    /// <summary>Never started: an earlier step did not succeed.</summary>
    Skipped,
}

/// <summary>One step of a pipeline run; every step is inserted with the run, so the page shows what is still to come.</summary>
public sealed class PipelineRunStep : Entity<Guid>
{
    public const int NameMaxLength = Pipeline.NameMaxLength;
    public const int TypeMaxLength = 20;
    public const int MessageMaxLength = 4000;
    public const int ChildrenJsonMaxLength = 32_000;

    public PipelineRunStep(PipelineRun run, int sequence, string name, string type)
        : base(Guid.CreateVersion7())
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(name.Length, NameMaxLength, nameof(name));
        ArgumentException.ThrowIfNullOrWhiteSpace(type);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(type.Length, TypeMaxLength, nameof(type));
        WorkspaceId = run.WorkspaceId;
        RunId = run.Id;
        Sequence = sequence;
        Name = name;
        Type = type;
        Status = PipelineStepStatus.Pending;
    }

    private PipelineRunStep()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid RunId { get; private set; }

    /// <summary>From 1, in the order of the file.</summary>
    public int Sequence { get; private set; }

    public string Name { get; private set; } = null!;

    public string Type { get; private set; } = null!;

    public PipelineStepStatus Status { get; private set; }

    public DateTime? StartedAt { get; private set; }

    public DateTime? FinishedAt { get; private set; }

    /// <summary>What it waits for while it runs; why it failed afterwards.</summary>
    public string? Message { get; private set; }

    /// <summary>JSON: the runs this step started (kind, run id, label); null before the first.</summary>
    public string? ChildrenJson { get; private set; }

    public bool IsEnded => Status is not (PipelineStepStatus.Pending or PipelineStepStatus.Running);

    public void Start(DateTime now)
    {
        if (Status != PipelineStepStatus.Pending) throw new InvalidOperationException($"Step {Sequence} is {Status}, not pending.");
        Status = PipelineStepStatus.Running;
        StartedAt = now;
    }

    public void Note(string? message) =>
        Message = message is null || message.Length <= MessageMaxLength ? message : message[..MessageMaxLength];

    public void RecordChildren(string childrenJson)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(childrenJson.Length, ChildrenJsonMaxLength, nameof(childrenJson));
        ChildrenJson = childrenJson;
    }

    public void Finish(PipelineStepStatus status, string? message, DateTime now)
    {
        if (status is PipelineStepStatus.Pending or PipelineStepStatus.Running) throw new ArgumentOutOfRangeException(nameof(status));
        Status = status;
        Note(message);
        // A skipped step never ran: it has no times.
        if (StartedAt is not null) FinishedAt = now;
    }
}
