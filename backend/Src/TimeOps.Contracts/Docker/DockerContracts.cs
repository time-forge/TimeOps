using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;

namespace TimeOps.Contracts.Docker;

public enum DockerHostKind
{
    /// <summary>One server running the Docker daemon (<c>docker compose</c>).</summary>
    Standalone,
}

/// <param name="ServerId">A server of the workspace; at most one Docker host per server.</param>
/// <param name="Name">Null or empty = the server's name.</param>
public sealed record CreateDockerHostRequest(Guid ServerId, string? Name);

/// <param name="ServerName">Null when the server was deleted meanwhile.</param>
/// <param name="UsesSudo">The login user reaches the daemon only through <c>sudo -n</c>.</param>
/// <param name="CheckError">Why the last check failed; null when it succeeded or none ran.</param>
public sealed record DockerHostResponse(
    Guid Id,
    string Name,
    DockerHostKind Kind,
    Guid ServerId,
    string? ServerName,
    string? ServerHost,
    string? DockerVersion,
    string? ComposeVersion,
    bool UsesSudo,
    DateTime? CheckedAt,
    string? CheckError,
    int ApplicationCount,
    DateTime CreatedAt);

/// <param name="Name">The compose project name on the host: a lowercase DNS label (≤ 63), unique per host; never changes.</param>
/// <param name="Compose">The compose file (YAML), ≤ 64,000 UTF-8 bytes. Encrypted at rest, never logged.</param>
/// <param name="TimeoutSeconds">How long <c>compose up --wait</c> waits for the services, 30–3600; null = 300.</param>
public sealed record CreateDockerAppRequest(Guid DockerHostId, string Name, string Compose, int? TimeoutSeconds);

public sealed record UpdateDockerAppRequest(string Compose, int? TimeoutSeconds);

/// <param name="Health">Empty when the service has no health check.</param>
public sealed record DockerContainerResponse(string Service, string Name, string Image, string State, string Health, string Status);

public sealed record DockerAppSummaryResponse(
    Guid Id,
    string Name,
    Guid DockerHostId,
    string? DockerHostName,
    bool Deployed,
    int Revision,
    DateTime? LastAppliedAt,
    Guid? LastRunId,
    int ContainerCount,
    int RunningCount,
    DateTime CreatedAt);

/// <param name="Compose">Null when it cannot be decrypted (<paramref name="ComposeUnreadable"/>).</param>
/// <param name="Containers">The containers seen last (after a run, or a refresh) at <paramref name="ContainersAt"/>.</param>
public sealed record DockerAppResponse(
    Guid Id,
    string Name,
    Guid DockerHostId,
    string? DockerHostName,
    string? Compose,
    bool ComposeUnreadable,
    int TimeoutSeconds,
    bool Deployed,
    int Revision,
    DateTime? LastAppliedAt,
    Guid? LastRunId,
    IReadOnlyList<DockerContainerResponse> Containers,
    DateTime? ContainersAt,
    DateTime CreatedAt,
    string CreatedBy,
    DateTime? UpdatedAt);

/// <summary>Docker applications list. <see cref="Search"/> matches the name.</summary>
public sealed record DockerAppListRequest(int? Page, int? PageSize, Guid? DockerHostId, string? Search, string? SortBy = null, bool? SortDesc = null);

public enum DockerAppRunMode
{
    /// <summary><c>compose config</c>: checks the file and lists services and images; changes nothing.</summary>
    Plan,
    /// <summary>Writes the compose file, pulls, <c>up -d --remove-orphans --wait</c>.</summary>
    Apply,
    /// <summary><c>compose down --remove-orphans</c>; volumes and the project directory stay.</summary>
    Uninstall,
}

/// <param name="FromRunId">Run again with that run's compose file instead of the application's current one.</param>
public sealed record StartDockerAppRunRequest(DockerAppRunMode Mode, Guid? FromRunId = null);

public sealed record DockerAppRunResponse(
    Guid Id,
    Guid AppId,
    Guid DockerHostId,
    string AppName,
    DockerAppRunMode Mode,
    RunStatus Status,
    int? Revision,
    string TriggeredBy,
    DateTime QueuedAt,
    DateTime? StartedAt,
    DateTime? FinishedAt,
    string? ErrorMessage,
    long LastSeq,
    bool LogTruncated);

public enum DockerPlannedKind
{
    Container,
    Network,
    Volume,
    /// <summary>A service's image to pull (the name is the service).</summary>
    Image,
}

public enum DockerPlannedAction
{
    /// <summary>Running already with the same configuration.</summary>
    Unchanged,
    /// <summary>Exists but stopped: started again.</summary>
    Start,
    Pull,
    Create,
    /// <summary>Removed and created again: the service is interrupted.</summary>
    Recreate,
    /// <summary>No longer in the file: stopped and removed.</summary>
    Remove,
}

/// <param name="Service">The compose service of a container named by compose; null otherwise.</param>
public sealed record DockerPlannedChangeResponse(DockerPlannedKind Kind, string Name, string? Service, DockerPlannedAction Action);

/// <summary>Steps use the provisioning step shape (status "running" | "ok" | "failed").</summary>
/// <param name="Changes">What the apply would do (plan) or did (apply), from <c>compose up --dry-run</c>; empty for uninstall.</param>
/// <param name="Compose">The compose file this run used; null when it cannot be decrypted.</param>
public sealed record DockerAppRunDetailResponse(DockerAppRunResponse Run, IReadOnlyList<RunStepResponse> Steps,
    IReadOnlyList<DockerPlannedChangeResponse> Changes, IReadOnlyList<DockerContainerResponse> Containers, string? Compose);

/// <summary>Docker application runs list (newest first). <see cref="Status"/> / <see cref="Mode"/> as the API writes them.</summary>
public sealed record DockerAppRunListRequest(int? Page, int? PageSize, Guid? AppId, string? Status, string? Mode, string? SortBy = null,
    bool? SortDesc = null)
{
    public RunStatus? ParsedStatus => Paging.ParseName<RunStatus>(Status);

    public DockerAppRunMode? ParsedMode => Paging.ParseName<DockerAppRunMode>(Mode);
}
