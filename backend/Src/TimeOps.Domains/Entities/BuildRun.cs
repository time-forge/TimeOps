using TimeOps.Domains.Share;
using TimeOps.EfCore.Extensions.Entities;

namespace TimeOps.Domains.Entities;

/// <summary>Where a build's code comes from (spec 2026-12-12-builds-design "Source kinds").</summary>
public enum BuildSourceKind
{
    /// <summary>A connected repository at a revision.</summary>
    Repository,

    /// <summary>A directory on the TimeOps machine inside an allowed root (later a mounted volume).</summary>
    Path,
}

/// <summary>How the image is built. Only <see cref="Dockerfile"/> now; later e.g. Railpack (a BuildKit frontend).</summary>
public enum BuildMethod
{
    Dockerfile,
}

/// <summary>
/// One image build on a Docker host. Same rules as the other runs (.claude/rules/jobs.md): the table is the source of
/// truth, a running build has an owner and a lease. No foreign key to the repository or the host: ids and name snapshots
/// only, so history survives their deletion and Builds stays apart from those features' tables.
/// </summary>
public sealed class BuildRun : AggregateRoot
{
    public const int NameMaxLength = 200;
    public const int RevisionMaxLength = 255;
    public const int ShaMaxLength = 64;
    public const int PathMaxLength = 1000;
    public const int RelativePathMaxLength = 500;
    public const int ImageNameMaxLength = 255;
    public const int ImageTagMaxLength = 128;
    public const int ImageIdMaxLength = 100;
    public const int TriggeredByMaxLength = 500;
    public const int OwnerIdMaxLength = 200;
    public const int ErrorMessageMaxLength = 4000;
    public const int StepsJsonMaxLength = 32000;
    public const int MinTimeoutSeconds = 60;
    public const int MaxTimeoutSeconds = 4 * 60 * 60;
    public const int DefaultTimeoutSeconds = 30 * 60;
    public const string DefaultDockerfile = "Dockerfile";
    public const string RootContext = ".";

    public BuildRun(Guid workspaceId, BuildRunInputs inputs, string triggeredBy, DateTime now, Guid? rebuildOfId = null)
        : base(createdBy: triggeredBy, createdAt: now)
    {
        if (workspaceId == Guid.Empty) throw new ArgumentException("Workspace id is required.", nameof(workspaceId));
        ArgumentException.ThrowIfNullOrWhiteSpace(triggeredBy);
        WorkspaceId = workspaceId;
        SourceKind = inputs.SourceKind;
        BuildMethod = inputs.BuildMethod;
        RepositoryId = inputs.RepositoryId;
        RepositoryName = Bounded(inputs.RepositoryName, NameMaxLength);
        Revision = Bounded(inputs.Revision, RevisionMaxLength);
        SourcePath = Bounded(inputs.SourcePath, PathMaxLength);
        DockerHostId = inputs.DockerHostId;
        DockerHostName = Bounded(inputs.DockerHostName, NameMaxLength)!;
        DockerfilePath = Required(inputs.DockerfilePath, RelativePathMaxLength);
        ContextPath = Required(inputs.ContextPath, RelativePathMaxLength);
        ImageName = Required(inputs.ImageName, ImageNameMaxLength);
        ImageTag = Bounded(inputs.ImageTag, ImageTagMaxLength);
        NoCache = inputs.NoCache;
        ArgumentOutOfRangeException.ThrowIfLessThan(inputs.TimeoutSeconds, MinTimeoutSeconds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(inputs.TimeoutSeconds, MaxTimeoutSeconds);
        TimeoutSeconds = inputs.TimeoutSeconds;
        if (SourceKind == BuildSourceKind.Repository && (RepositoryId is null || string.IsNullOrWhiteSpace(Revision)))
            throw new ArgumentException("A repository build needs a repository and a revision.", nameof(inputs));
        if (SourceKind == BuildSourceKind.Path && string.IsNullOrWhiteSpace(SourcePath))
            throw new ArgumentException("A path build needs a directory.", nameof(inputs));
        RebuildOfId = rebuildOfId;
        TriggeredBy = triggeredBy.Length <= TriggeredByMaxLength ? triggeredBy : triggeredBy[..TriggeredByMaxLength];
        Status = RunStatus.Queued;
        QueuedAt = now;
    }

    private BuildRun()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public BuildSourceKind SourceKind { get; private set; }

    public BuildMethod BuildMethod { get; private set; }

    public Guid? RepositoryId { get; private set; }

    /// <summary>The repository's name when the build was queued (repository builds).</summary>
    public string? RepositoryName { get; private set; }

    /// <summary>Requested branch, tag or SHA (repository builds).</summary>
    public string? Revision { get; private set; }

    /// <summary>The directory (path builds).</summary>
    public string? SourcePath { get; private set; }

    /// <summary>Lock scope: one active build per Docker host.</summary>
    public Guid DockerHostId { get; private set; }

    public string DockerHostName { get; private set; } = null!;

    /// <summary>Relative to the context directory.</summary>
    public string DockerfilePath { get; private set; } = null!;

    /// <summary>Relative to the source root; <see cref="RootContext"/> = the root itself.</summary>
    public string ContextPath { get; private set; } = null!;

    public string ImageName { get; private set; } = null!;

    /// <summary>Requested tag; null = the short commit SHA (repository) or <c>latest</c> (path), decided when the build runs.</summary>
    public string? ImageTag { get; private set; }

    public bool NoCache { get; private set; }

    public int TimeoutSeconds { get; private set; }

    /// <summary>The build this one repeats (no FK).</summary>
    public Guid? RebuildOfId { get; private set; }

    public RunStatus Status { get; private set; }

    public string TriggeredBy { get; private set; } = null!;

    public string? OwnerId { get; private set; }

    public DateTime? LeaseExpiresAt { get; private set; }

    public DateTime QueuedAt { get; private set; }

    public DateTime? StartedAt { get; private set; }

    public DateTime? FinishedAt { get; private set; }

    /// <summary>The resolved commit (repository builds), set by the fetch step.</summary>
    public string? CommitSha { get; private set; }

    /// <summary>The tag the image got (<see cref="ImageTag"/> or the default), set when the build step starts.</summary>
    public string? BuiltTag { get; private set; }

    /// <summary><c>sha256:…</c> after a successful build.</summary>
    public string? ImageId { get; private set; }

    public long? ContextBytes { get; private set; }

    public string? ErrorMessage { get; private set; }

    /// <summary>JSON: the build's steps (name, status, message, timestamps), written as they finish.</summary>
    public string? StepsJson { get; private set; }

    public long LogBytes { get; private set; }

    public bool LogTruncated { get; private set; }

    public long LastSeq { get; private set; }

    public bool IsActive => Status is RunStatus.Queued or RunStatus.Running;

    /// <summary>The inputs again, for a rebuild.</summary>
    public BuildRunInputs Inputs() => new(SourceKind, BuildMethod, RepositoryId, RepositoryName, Revision, SourcePath, DockerHostId, DockerHostName,
        DockerfilePath, ContextPath, ImageName, ImageTag, NoCache, TimeoutSeconds);

    public void RecordCommit(string sha)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sha);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sha.Length, ShaMaxLength, nameof(sha));
        CommitSha = sha;
    }

    public void RecordTag(string tag)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tag);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(tag.Length, ImageTagMaxLength, nameof(tag));
        BuiltTag = tag;
    }

    public void RecordImage(string imageId, long contextBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imageId);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(imageId.Length, ImageIdMaxLength, nameof(imageId));
        ImageId = imageId;
        ContextBytes = contextBytes;
    }

    public void RecordSteps(string stepsJson)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(stepsJson.Length, StepsJsonMaxLength, nameof(stepsJson));
        StepsJson = stepsJson;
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

    private static string? Bounded(string? value, int max)
    {
        if (value is null) return null;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(value.Length, max, nameof(value));
        return value;
    }

    private static string Required(string? value, int max)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return Bounded(value, max)!;
    }
}

/// <summary>What a build is asked to do; validated by the Builds feature before it reaches the entity.</summary>
public sealed record BuildRunInputs(
    BuildSourceKind SourceKind,
    BuildMethod BuildMethod,
    Guid? RepositoryId,
    string? RepositoryName,
    string? Revision,
    string? SourcePath,
    Guid DockerHostId,
    string DockerHostName,
    string DockerfilePath,
    string ContextPath,
    string ImageName,
    string? ImageTag,
    bool NoCache,
    int TimeoutSeconds);

/// <summary>A chunk of a build's log lines (<see cref="SeqFrom"/>..<see cref="SeqTo"/>), like <see cref="DockerAppRunLog"/>.</summary>
public sealed class BuildRunLog : Entity<Guid>
{
    public const int ContentMaxLength = ProvisionRunLog.ContentMaxLength;

    public BuildRunLog(Guid workspaceId, Guid runId, Guid? stepId, long seqFrom, long seqTo, string content, DateTime now)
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

    private BuildRunLog()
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
