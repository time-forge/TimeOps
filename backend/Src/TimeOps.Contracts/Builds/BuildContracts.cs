using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;

namespace TimeOps.Contracts.Builds;

public enum BuildSourceKind
{
    /// <summary>A connected repository at a revision.</summary>
    Repository,

    /// <summary>A directory on the TimeOps machine inside an allowed root (<c>Builds:PathRoots</c>).</summary>
    Path,
}

public enum BuildMethod
{
    /// <summary>A Dockerfile, built with BuildKit (<c>docker buildx build</c>).</summary>
    Dockerfile,
}

/// <summary>
/// Starts a build on <see cref="DockerHostId"/>. Repository builds give <see cref="RepositoryId"/> and
/// <see cref="Revision"/> (branch, tag, SHA, or <c>HEAD</c>); path builds give <see cref="SourcePath"/>.
/// </summary>
/// <param name="DockerfilePath">Relative to the context; default <c>Dockerfile</c>.</param>
/// <param name="ContextPath">Relative to the source root; default <c>.</c> (the root).</param>
/// <param name="ImageName">Default: the repository's name, or the directory's name.</param>
/// <param name="ImageTag">Default: the short commit SHA (repository) or <c>latest</c> (path).</param>
/// <param name="TimeoutSeconds">Default 1800 (30 minutes).</param>
public sealed record StartBuildRequest(
    BuildSourceKind SourceKind,
    Guid DockerHostId,
    Guid? RepositoryId = null,
    string? Revision = null,
    string? SourcePath = null,
    BuildMethod? BuildMethod = null,
    string? DockerfilePath = null,
    string? ContextPath = null,
    string? ImageName = null,
    string? ImageTag = null,
    bool? NoCache = null,
    int? TimeoutSeconds = null);

/// <summary>A build. <see cref="Image"/>: <c>name:tag</c> once the tag is known; <see cref="LastSeq"/>: last stored log line.</summary>
public sealed record BuildRunResponse(
    Guid Id,
    BuildSourceKind SourceKind,
    BuildMethod BuildMethod,
    Guid? RepositoryId,
    string? RepositoryName,
    string? Revision,
    string? SourcePath,
    string? CommitSha,
    Guid DockerHostId,
    string DockerHostName,
    string DockerfilePath,
    string ContextPath,
    string ImageName,
    string? ImageTag,
    string? Image,
    string? ImageId,
    long? ContextBytes,
    bool NoCache,
    int TimeoutSeconds,
    Guid? RebuildOfId,
    RunStatus Status,
    string TriggeredBy,
    DateTime QueuedAt,
    DateTime? StartedAt,
    DateTime? FinishedAt,
    string? ErrorMessage,
    long LastSeq,
    bool LogTruncated);

/// <summary>A build with its steps (provisioning step shape: status "running" | "ok" | "failed").</summary>
public sealed record BuildRunDetailResponse(BuildRunResponse Run, IReadOnlyList<RunStepResponse> Steps);

/// <summary>Builds list (newest first). <see cref="Status"/> as the API writes it.</summary>
public sealed record BuildRunListRequest(int? Page, int? PageSize, Guid? RepositoryId, Guid? DockerHostId, string? Status, string? SortBy = null,
    bool? SortDesc = null)
{
    public RunStatus? ParsedStatus => Paging.ParseName<RunStatus>(Status);
}

/// <summary>What the New build form offers: whether path builds are enabled (an allowed root is configured).</summary>
public sealed record BuildOptionsResponse(bool PathBuildsEnabled, IReadOnlyList<string> PathRoots);
