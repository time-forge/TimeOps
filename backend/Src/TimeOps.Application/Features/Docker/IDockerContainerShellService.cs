using FluentResults;
using TimeOps.Application.Features.Terminal;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Application.Features.Docker;

/// <summary>
/// Shells in containers of a Docker host (spec 2026-12-05-docker-container-exec-design): its own service, separate from
/// the server and pod terminals. Opens through <see cref="IContainerShellOpener"/> (the transport) and hands the session
/// to <see cref="ITerminalService.AttachAsync"/> (limits, events, idle timeout, close).
/// </summary>
public interface IDockerContainerShellService
{
    /// <summary>
    /// A shell in a running container (name or id; any container of the host); <c>docker.exec</c> is recorded in the audit
    /// log before any output.
    /// </summary>
    Task<Result<Guid>> OpenAsync(Guid workspaceId, Guid dockerHostId, string container, TerminalSize size, TerminalOwner owner, CancellationToken ct);
}
