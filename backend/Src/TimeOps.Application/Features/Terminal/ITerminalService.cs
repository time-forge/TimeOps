using FluentResults;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Application.Features.Terminal;

/// <summary>Who owns a terminal session: the browser connection (hub) and the signed-in user.</summary>
public readonly record struct TerminalOwner(string ConnectionId, Guid UserId);

/// <summary>
/// Interactive SSH shells in the browser. A session belongs to one hub connection; any other connection gets
/// <see cref="TerminalErrors.Codes.SessionNotFound"/>. Output and close events go through <c>ITerminalEvents</c>.
/// </summary>
public interface ITerminalService
{
    /// <summary>Connects with the server's credential and pinned host key and opens a PTY shell.</summary>
    Task<Result<Guid>> OpenAsync(Guid workspaceId, Guid serverId, TerminalSize size, TerminalOwner owner, CancellationToken ct);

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
