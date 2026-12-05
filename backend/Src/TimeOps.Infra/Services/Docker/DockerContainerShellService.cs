using FluentResults;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Terminal;
using TimeOps.Application.Services;
using TimeOps.Docker;
using TimeOps.Domains.Repositories;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Infra.Services.Docker;

public sealed class DockerContainerShellService(
    IDockerHostRepository hosts,
    IContainerShellOpener opener,
    ITerminalService terminals,
    IAuditService audit) : IDockerContainerShellService
{
    public async Task<Result<Guid>> OpenAsync(Guid workspaceId, Guid dockerHostId, string container, TerminalSize size, TerminalOwner owner,
        CancellationToken ct)
    {
        var host = await hosts.FindAsync(workspaceId, dockerHostId, ct);
        if (host is null) return DockerHostErrors.NotFound(dockerHostId);
        if (!ContainerRef.IsValid(container)) return DockerContainerErrors.NotFound(container, host.Name);
        // Refuse before connecting when the connection is full; AttachAsync checks again atomically.
        if (!terminals.HasRoom(owner.ConnectionId)) return TerminalErrors.SessionLimit;

        var opened = await opener.OpenAsync(host, container, size, ct);
        if (opened.IsFailed) return opened.ToResult();
        var (session, containerId) = opened.Value;
        return await terminals.AttachAsync(session, $"container {container} on Docker host {dockerHostId}", owner,
            () => audit.RecordAsync(DockerAudit.Exec(workspaceId, dockerHostId, container, containerId), ct), ct);
    }
}
