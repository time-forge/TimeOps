using FluentResults;
using FluentValidation;
using TimeOps.Application.Common;
using TimeOps.Caching;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Services;
using TimeOps.Contracts.Docker;
using TimeOps.Docker;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Docker;

namespace TimeOps.Infra.Services.Docker;

/// <summary>
/// Containers of a Docker host over its SSH session (<see cref="DockerHostSessions"/>, Docker API): list, logs, start /
/// stop / restart, delete. TimeOps' own container is protected; a container of an application with an active run is left
/// alone. Log text is never logged.
/// </summary>
public sealed class DockerContainerService(
    IDockerHostRepository hosts,
    IDockerAppRepository apps,
    DockerHostSessions sessions,
    IValidator<DockerContainerLogRequest> logValidator,
    IValidator<DockerContainerActionRequest> actionValidator,
    IValidator<DeleteDockerContainerRequest> deleteValidator,
    IValidator<GetDockerContainerRequest> getValidator,
    IAuditService audit,
    ICacheService cache) : IDockerContainerService
{
    /// <summary>Docker API sessions read in parallel on the one SSH connection (each stats read waits about a second).</summary>
    public const int StatsParallelism = 4;

    /// <summary>Docker API calls have no timeout of their own: a hung daemon must not hold the request.</summary>
    private static readonly TimeSpan StatsTimeout = TimeSpan.FromSeconds(30);
    private const string StatsTimedOut = "The Docker daemon did not answer the stats request in time.";

    public const int DefaultTailLines = 500;

    public async Task<Result<IReadOnlyList<DockerContainerStatsResponse>>> GetStatsAsync(Guid workspaceId, Guid dockerHostId,
        IReadOnlyList<DockerContainerKey> containers, CancellationToken ct)
    {
        var host = await hosts.FindAsync(workspaceId, dockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(dockerHostId);
        var wanted = containers.Where(c => ContainerRef.IsValid(c.Name)).DistinctBy(c => c.Name).ToList();
        if (wanted.Count == 0) return Array.Empty<DockerContainerStatsResponse>();
        try
        {
            // One entry per host and container set: concurrent pages share one read; a failure throws and caches nothing.
            var read = await cache.GetOrCreateAsync(DockerContainerKey.StatsCacheKey(dockerHostId, wanted),
                token => ReadFromHostAsync(host, wanted, token), new CacheEntry(DockerContainerKey.StatsTtl), ct);
            return read;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return DockerHostErrors.Unreachable(host.Name, StatsTimedOut);
        }
        // SshConnectException: a channel dropped or refused while the relay was open (not mapped by OpenStreamAsync).
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException
                                          or TimeOps.Provisioning.Ssh.SshConnectException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
    }

    /// <summary>The stats of every container that answers, in the order asked; an array, so a shared cache can store it as JSON.</summary>
    private async ValueTask<DockerContainerStatsResponse[]> ReadFromHostAsync(DockerHost host, IReadOnlyList<DockerContainerKey> wanted,
        CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(StatsTimeout);
        await using var session = await sessions.OpenAsync(host, limit.Token);
        var read = (await ReadStatsAsync(session.Client, wanted, limit.Token)).ToDictionary(r => r.Container.Name, r => r.Stats, StringComparer.Ordinal);
        return [.. wanted.Where(c => read.ContainsKey(c.Name)).Select(c => read[c.Name])];
    }

    /// <summary>Up to <see cref="StatsParallelism"/> API sessions on the one SSH session, each reading its share in turn.</summary>
    private static async Task<IReadOnlyList<(DockerContainerKey Container, DockerContainerStatsResponse Stats)>> ReadStatsAsync(DockerClient client,
        IReadOnlyList<DockerContainerKey> containers, CancellationToken ct)
    {
        var lanes = containers.Select((c, i) => (c, i)).GroupBy(x => x.i % StatsParallelism, x => x.c);
        var results = await Task.WhenAll(lanes.Select(async lane =>
        {
            var read = new List<(DockerContainerKey, DockerContainerStatsResponse)>();
            await using var api = await client.OpenApiSessionAsync(ct);
            foreach (var container in lane)
                if (await api.ContainerStatsAsync(container.Name, ct) is { } s)
                    read.Add((container, new DockerContainerStatsResponse(container.Name, s.CpuPercent, s.MemoryUsedBytes, s.MemoryLimitBytes, s.ReadAt)));
            return read;
        }));
        return [.. results.SelectMany(r => r)];
    }

    public async Task<Result<DockerHostContainerListResponse>> ListAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct)
    {
        var host = await hosts.FindAsync(workspaceId, dockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(dockerHostId);
        var appsByProject = await AppsByProjectAsync(workspaceId, dockerHostId, ct);
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            await using var api = await session.Client.OpenApiSessionAsync(ct);
            var containers = await api.ListContainersAsync(ct);
            return new DockerHostContainerListResponse([.. containers.Select(c => new DockerHostContainerResponse(c.Id, c.Name, c.Image, c.ImageId, c.State,
                c.Status, c.CreatedAt, [.. c.Ports.Select(p => new DockerPortResponse(p.HostIp, p.HostPort, p.ContainerPort, p.Protocol))],
                c.Project, c.Service, DockerOwnership.ManagedBy(c.Project, appsByProject)))]);
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
    }

    public async Task<Result<DockerContainerDetailResponse>> GetAsync(Guid workspaceId, Guid dockerHostId, GetDockerContainerRequest request,
        CancellationToken ct)
    {
        var validation = await getValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var host = await hosts.FindAsync(workspaceId, dockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(dockerHostId);
        var appsByProject = await AppsByProjectAsync(workspaceId, dockerHostId, ct);
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            await using var api = await session.Client.OpenApiSessionAsync(ct);
            var c = await api.InspectContainerAsync(request.Container, ct);
            if (c is null) return DockerContainerErrors.NotFound(request.Container, host.Name);
            var project = c.Labels.GetValueOrDefault(DockerLabels.ComposeProject);
            return new DockerContainerDetailResponse(c.Id, c.Name, c.Image, c.ImageId, c.State, c.ExitCode, c.RestartCount, c.CreatedAt,
                c.StartedAt, c.FinishedAt, new DockerRestartPolicyResponse(c.RestartPolicy, c.RestartMaxRetries),
                c.HealthStatus is { Length: > 0 } health ? new DockerContainerHealthResponse(health, c.HealthFailingStreak ?? 0) : null,
                c.MemoryLimitBytes, c.NanoCpus,
                [.. c.Ports.Select(p => new DockerPortResponse(p.HostIp, p.HostPort, p.ContainerPort, p.Protocol))],
                [.. c.Mounts.Select(m => new DockerContainerMountResponse(m.Type, m.Name, m.Source, m.Destination, m.ReadOnly))],
                [.. c.Networks.Select(n => new DockerContainerNetworkResponse(n.Network, n.IpAddress, n.Aliases))],
                c.Labels, project, c.Labels.GetValueOrDefault(DockerLabels.ComposeService), DockerOwnership.ManagedBy(project, appsByProject));
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
    }

    public async Task<Result> ActAsync(Guid workspaceId, Guid dockerHostId, DockerContainerActionRequest request, CancellationToken ct)
    {
        var validation = await actionValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var action = request.Action switch
        {
            DockerContainerAction.Start => ContainerAction.Start,
            DockerContainerAction.Stop => ContainerAction.Stop,
            _ => ContainerAction.Restart,
        };
        var auditAction = request.Action switch
        {
            DockerContainerAction.Start => AuditActions.DockerContainerStart,
            DockerContainerAction.Stop => AuditActions.DockerContainerStop,
            _ => AuditActions.DockerContainerRestart,
        };
        return await OnContainersAsync(workspaceId, dockerHostId, request.Containers, async (api, container, ct2) =>
            await api.ContainerActionAsync(container, action, ct2) != ContainerActionResult.NotFound, auditAction, ct);
    }

    public async Task<Result> DeleteAsync(Guid workspaceId, Guid dockerHostId, DeleteDockerContainerRequest request, CancellationToken ct)
    {
        var validation = await deleteValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        return await OnContainersAsync(workspaceId, dockerHostId, [request.Name], async (api, container, ct2) =>
            await api.RemoveContainerAsync(container, ct2) == ContainerRemoval.Removed, AuditActions.DockerContainerDelete, ct);
    }

    public async Task<Result<DockerContainerLogResponse>> GetLogsAsync(Guid workspaceId, Guid dockerHostId, DockerContainerLogRequest request,
        CancellationToken ct)
    {
        var validation = await logValidator.ValidateAsync(request, ct);
        if (!validation.IsValid) return AppError.Validation(validation);
        var host = await hosts.FindAsync(workspaceId, dockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(dockerHostId);
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            var log = await session.Client.ContainerLogsAsync(request.Container,
                new ContainerLogOptions(request.TailLines ?? DefaultTailLines, request.SinceSeconds, request.Timestamps ?? false), ct);
            return new DockerContainerLogResponse(log.Text, log.Truncated);
        }
        catch (DockerCommandException error) when (error.Failure == DockerFailure.ContainerMissing)
        {
            return DockerContainerErrors.NotFound(request.Container, host.Name);
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
    }

    /// <summary>
    /// Checks every container first (exists, not TimeOps itself, its application has no active run), then runs
    /// <paramref name="act"/> on each in order and audits it; <paramref name="act"/> answers false = the container is gone.
    /// </summary>
    private async Task<Result> OnContainersAsync(Guid workspaceId, Guid dockerHostId, IReadOnlyList<string> names,
        Func<DockerApiSession, string, CancellationToken, Task<bool>> act, string auditAction, CancellationToken ct)
    {
        var host = await hosts.FindAsync(workspaceId, dockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(dockerHostId);
        var appsByProject = await AppsByProjectAsync(workspaceId, dockerHostId, ct);
        try
        {
            await using var session = await sessions.OpenAsync(host, ct);
            await using var api = await session.Client.OpenApiSessionAsync(ct);
            var containers = await api.ListContainersAsync(ct);
            var targets = new List<HostContainer>();
            foreach (var name in names)
            {
                var container = containers.FirstOrDefault(c => c.Name == name || c.Id == name);
                if (container is null) return DockerContainerErrors.NotFound(name, host.Name);
                var owner = DockerOwnership.ManagedBy(container.Project, appsByProject);
                if (DockerOwnership.IsProtected(owner)) return DockerContainerErrors.Protected(container.Name);
                if (owner.AppId is { } appId && await apps.HasActiveRunAsync(workspaceId, appId, ct))
                    return DockerAppErrors.RunActive(owner.AppName ?? container.Name);
                targets.Add(container);
            }
            foreach (var container in targets)
            {
                if (!await act(api, container.Name, ct)) return DockerContainerErrors.NotFound(container.Name, host.Name);
                await audit.RecordAsync(DockerAudit.Container(workspaceId, dockerHostId, auditAction, container.Name, container.Project), ct);
            }
            return Result.Ok();
        }
        catch (Exception error) when (error is DockerHostConnectException or DockerCommandException or TimeoutException or IOException)
        {
            return DockerHostErrors.Unreachable(host.Name, error.Message);
        }
    }

    private async Task<IReadOnlyDictionary<string, DockerApp>> AppsByProjectAsync(Guid workspaceId, Guid dockerHostId, CancellationToken ct) =>
        DockerOwnership.ByProject(await apps.ListOnHostAsync(workspaceId, dockerHostId, ct));
}
