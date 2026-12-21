using FluentResults;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Runs;

namespace TimeOps.Application.Features.Docker;

/// <summary>Docker hosts: a server running Docker, checked over SSH.</summary>
public interface IDockerHostService
{
    Task<Result<IReadOnlyList<DockerHostResponse>>> ListAsync(Guid workspaceId, CancellationToken ct);

    Task<Result<DockerHostResponse>> GetAsync(Guid workspaceId, Guid hostId, CancellationToken ct);

    /// <summary>Creates the host and checks it once (a failed check is recorded on the host, not an error).</summary>
    Task<Result<DockerHostResponse>> CreateAsync(Guid workspaceId, CreateDockerHostRequest request, string actor, CancellationToken ct);

    /// <summary>Connects (pinned host key) and reads the Docker and compose versions.</summary>
    Task<Result<DockerHostResponse>> CheckAsync(Guid workspaceId, Guid hostId, CancellationToken ct);

    /// <summary>Only without applications (409 otherwise).</summary>
    Task<Result> DeleteAsync(Guid workspaceId, Guid hostId, CancellationToken ct);
}

public interface IDockerAppService
{
    Task<Result<PagedResponse<DockerAppSummaryResponse>>> ListAsync(Guid workspaceId, DockerAppListRequest request, CancellationToken ct);

    Task<Result<DockerAppResponse>> GetAsync(Guid workspaceId, Guid appId, CancellationToken ct);

    Task<Result<DockerAppResponse>> CreateAsync(Guid workspaceId, CreateDockerAppRequest request, string actor, CancellationToken ct);

    Task<Result<DockerAppResponse>> UpdateAsync(Guid workspaceId, Guid appId, UpdateDockerAppRequest request, string actor, CancellationToken ct);

    /// <summary>Reads the project's containers on the host now (no run) and stores them on the application.</summary>
    Task<Result<DockerAppResponse>> RefreshAsync(Guid workspaceId, Guid appId, CancellationToken ct);

    /// <summary>
    /// The value of a template secret input stored on the application (not one referencing a workspace secret); audited
    /// before it is returned.
    /// </summary>
    Task<Result<DockerTemplateValueResponse>> RevealTemplateValueAsync(Guid workspaceId, Guid appId, string input, CancellationToken ct);

    /// <summary>
    /// Allowed when nothing runs on the host (never applied, or uninstalled; <see cref="DockerApp.OnHost"/> false). Otherwise
    /// with <see cref="DeleteDockerAppOptions.Uninstall"/> (an uninstall run first, awaited; any failure keeps the application)
    /// or <see cref="DeleteDockerAppOptions.Forget"/> (removes it from TimeOps without touching the host). Run history stays.
    /// With <see cref="DeleteDockerAppOptions.DeleteVolumes"/> the volumes of its compose project are removed before the row
    /// (each audited); a host that cannot be reached or a volume in use keeps the application.
    /// </summary>
    Task<Result> DeleteAsync(Guid workspaceId, Guid appId, DeleteDockerAppOptions options, string actor, CancellationToken ct);
}

/// <summary>What a Docker application delete does besides removing the row (spec 2026-12-09-docker-compose-project-names-design).</summary>
/// <param name="ConfirmEnvironment">With <paramref name="Uninstall"/>: the protected environment's name, passed to the uninstall run.</param>
public sealed record DeleteDockerAppOptions(bool Forget = false, bool Uninstall = false, bool DeleteVolumes = false, string? ConfirmEnvironment = null);

public interface IDockerAppRunService
{
    Task<Result<DockerAppRunResponse>> StartAsync(Guid workspaceId, Guid appId, StartDockerAppRunRequest request, string triggeredBy,
        CancellationToken ct);

    /// <summary>
    /// As <see cref="StartAsync"/>, for work a user was allowed to do earlier and a worker does now (nobody is signed in): no
    /// permission check. A protected environment still needs its name.
    /// </summary>
    Task<Result<DockerAppRunResponse>> StartApprovedAsync(Guid workspaceId, Guid appId, StartDockerAppRunRequest request, string triggeredBy,
        CancellationToken ct);

    Task<Result<PagedResponse<DockerAppRunResponse>>> ListAsync(Guid workspaceId, DockerAppRunListRequest request, CancellationToken ct);

    Task<Result<DockerAppRunDetailResponse>> GetAsync(Guid workspaceId, Guid runId, CancellationToken ct);

    /// <summary>Stored lines after <paramref name="afterSeq"/>.</summary>
    Task<Result<IReadOnlyList<RunLogLine>>> GetLogsAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct);

    /// <summary>Lines not yet stored (live viewers joining mid-run).</summary>
    Task<Result<IReadOnlyList<RunLogLine>>> GetLiveLinesAsync(Guid workspaceId, Guid runId, long afterSeq, CancellationToken ct);

    Task<Result<DockerAppRunResponse>> CancelAsync(Guid workspaceId, Guid runId, CancellationToken ct);
}

/// <summary>The built-in Docker application templates (the "Template" option of a new Docker app).</summary>
public interface IDockerTemplateService
{
    /// <param name="includeSystem">Also the system templates (the proxy): for pages showing an existing application; never offered on create.</param>
    IReadOnlyList<DockerTemplateResponse> List(bool includeSystem);
}

/// <summary>Executes one claimed Docker application run (worker side).</summary>
public interface IDockerAppRunExecutionService
{
    Task ExecuteAsync(Guid runId, CancellationToken ct);
}
