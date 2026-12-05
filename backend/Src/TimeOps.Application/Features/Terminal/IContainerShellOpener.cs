using FluentResults;
using TimeOps.Domains.Entities;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Application.Features.Terminal;

/// <summary>An open container shell: the terminal session (owns its connection) and the container's full id.</summary>
public sealed record ContainerShellSession(ITerminalSession Session, string ContainerId);

/// <summary>
/// Opens interactive shells in containers of a Docker host. A port of its own (like the pod shell's opener), so the
/// transport can change without touching the terminal service: today the Docker API over SSH
/// (spec 2026-12-05-docker-container-exec-design).
/// </summary>
public interface IContainerShellOpener
{
    /// <summary>
    /// Connects to the host (pinned host key) and starts a shell in the running <paramref name="container"/> (name or id,
    /// already validated). Errors: host unreachable / no Docker access, container missing or not running.
    /// </summary>
    Task<Result<ContainerShellSession>> OpenAsync(DockerHost host, string container, TerminalSize size, CancellationToken ct);
}
