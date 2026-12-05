using FluentResults;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Application.Features.Terminal;

/// <summary>Who owns a terminal session: the browser connection (hub) and the signed-in user.</summary>
public readonly record struct TerminalOwner(string ConnectionId, Guid UserId);

/// <summary>
/// Interactive shells in the browser: SSH on a server, or exec in a pod's container. A session belongs to one hub connection; any other connection gets
/// <see cref="TerminalErrors.Codes.SessionNotFound"/>. Output and close events go through <c>ITerminalEvents</c>.
/// </summary>
public interface ITerminalService
{
    /// <summary>Connects with the server's credential and pinned host key and opens a PTY shell.</summary>
    Task<Result<Guid>> OpenAsync(Guid workspaceId, Guid serverId, TerminalSize size, TerminalOwner owner, CancellationToken ct);

    /// <summary>
    /// Opens a shell in a running container of a pod (exec with a TTY, fixed command: bash, else sh) and records
    /// <c>pod.exec</c> in the audit log. <paramref name="container"/> null = the pod's default container.
    /// </summary>
    Task<Result<Guid>> OpenPodAsync(Guid workspaceId, Guid clusterId, string ns, string pod, string? container, TerminalSize size,
        TerminalOwner owner, CancellationToken ct);

    /// <summary>
    /// Registers a session another service opened (e.g. a Docker container shell): the same limits, events, idle timeout
    /// and close handling as the sessions opened here. <paramref name="beforeOutput"/> runs once it is registered and
    /// before any output (the audit entry). A refused session (limit) is disposed.
    /// </summary>
    Task<Result<Guid>> AttachAsync(ITerminalSession session, string target, TerminalOwner owner, Func<Task>? beforeOutput, CancellationToken ct);

    /// <summary>False when the connection already holds its maximum of sessions (check before connecting anywhere).</summary>
    bool HasRoom(string connectionId);

    Task<Result> WriteAsync(Guid sessionId, string connectionId, string input, CancellationToken ct);

    Task<Result> ResizeAsync(Guid sessionId, string connectionId, TerminalSize size);

    Task<Result> CloseAsync(Guid sessionId, string connectionId);

    /// <summary>The connection is gone: closes its sessions without notifying it.</summary>
    Task CloseAllForConnectionAsync(string connectionId);

    /// <summary>The user signed out: closes every session of theirs (reason <see cref="TerminalCloseReasons.SignedOut"/>).</summary>
    Task CloseAllForUserAsync(Guid userId);

    /// <summary>Closes sessions without input for <c>Terminal:IdleTimeoutMinutes</c> before <paramref name="now"/>; returns how many.</summary>
    Task<int> CloseIdleAsync(DateTime now);
}
