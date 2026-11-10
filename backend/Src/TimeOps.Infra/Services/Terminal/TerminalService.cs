using System.Text;
using FluentResults;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Servers;
using TimeOps.Application.Features.Terminal;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Services.Servers;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Infra.Services.Terminal;

/// <summary>
/// Opens and drives terminal sessions. Scoped like every service; the live sessions and their output pumps only
/// use singletons (<see cref="ITerminalSessions"/>, <see cref="ITerminalEvents"/>, logger), so they outlive the scope.
/// Terminal input and output are never logged.
/// </summary>
public sealed class TerminalService(
    IServerRepository servers,
    ICredentialRepository credentials,
    ServerSsh ssh,
    ITerminalSessions sessions,
    ITerminalEvents events,
    IOptions<TerminalOptions> options,
    TimeProvider time,
    ILogger<TerminalService> logger) : ITerminalService
{
    private const int ReadBufferSize = 8192;

    private TerminalOptions Options => options.Value;

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    public async Task<Result<Guid>> OpenAsync(Guid workspaceId, Guid serverId, TerminalSize size, TerminalOwner owner, CancellationToken ct)
    {
        var server = await servers.FindAsync(workspaceId, serverId, ct);
        if (server is null) return ServerErrors.NotFound(serverId);
        var credential = (await credentials.FindAsync(workspaceId, server.CredentialId, ct))!;

        ITerminalSession session;
        try
        {
            var shell = await ssh.ConnectPinnedAsync(server, credential, ct);
            try
            {
                session = await shell.OpenTerminalAsync(size, ct);
            }
            catch
            {
                await shell.DisposeAsync();
                throw;
            }
        }
        catch (SshConnectException error)
        {
            return error.Failure == SshFailure.HostKeyMismatch
                ? ServerErrors.HostKeyMismatch(error.PresentedHostKey!.Fingerprint)
                : ServerErrors.ConnectionFailed(error.Message);
        }

        var entry = new TerminalEntry(Guid.CreateVersion7(), owner, serverId, session, Now);
        if (!sessions.TryAdd(entry, Options.MaxSessionsPerConnection, Options.MaxSessions))
        {
            await session.DisposeAsync();
            return TerminalErrors.SessionLimit;
        }
        // The browser may have left during the handshake (SSH.NET's PTY setup ignores the token): its disconnect found
        // nothing to close, so close it here. The hub aborts the token before it runs the disconnect cleanup.
        if (ct.IsCancellationRequested)
        {
            await CloseAsync(entry, TerminalCloseReasons.Disconnected, notify: false, sessions, events, logger);
            return TerminalErrors.SessionNotFound(entry.Id);
        }

        logger.LogInformation("Terminal {SessionId} opened on server {ServerId} by user {UserId}", entry.Id, serverId, owner.UserId);
        _ = Task.Run(() => PumpAsync(entry, sessions, events, logger), CancellationToken.None);
        return entry.Id;
    }

    public async Task<Result> WriteAsync(Guid sessionId, string connectionId, string input, CancellationToken ct)
    {
        if (Owned(sessionId, connectionId) is not { } entry) return TerminalErrors.SessionNotFound(sessionId);
        entry.Touch(Now);
        try
        {
            await entry.Session.WriteAsync(Encoding.UTF8.GetBytes(input), ct);
        }
        catch (SshConnectException)
        {
            await CloseAsync(entry, TerminalCloseReasons.Lost, notify: true, sessions, events, logger);
        }
        return Result.Ok();
    }

    public async Task<Result> ResizeAsync(Guid sessionId, string connectionId, TerminalSize size)
    {
        if (Owned(sessionId, connectionId) is not { } entry) return TerminalErrors.SessionNotFound(sessionId);
        try
        {
            entry.Session.Resize(size);
        }
        catch (SshConnectException)
        {
            await CloseAsync(entry, TerminalCloseReasons.Lost, notify: true, sessions, events, logger);
        }
        return Result.Ok();
    }

    public async Task<Result> CloseAsync(Guid sessionId, string connectionId)
    {
        if (Owned(sessionId, connectionId) is not { } entry) return TerminalErrors.SessionNotFound(sessionId);
        await CloseAsync(entry, TerminalCloseReasons.Closed, notify: true, sessions, events, logger);
        return Result.Ok();
    }

    public async Task CloseAllForConnectionAsync(string connectionId)
    {
        foreach (var entry in sessions.ForConnection(connectionId))
            await CloseAsync(entry, TerminalCloseReasons.Disconnected, notify: false, sessions, events, logger);
    }

    public async Task CloseAllForUserAsync(Guid userId)
    {
        foreach (var entry in sessions.ForUser(userId))
            await CloseAsync(entry, TerminalCloseReasons.SignedOut, notify: true, sessions, events, logger);
    }

    public async Task<int> CloseIdleAsync(DateTime now)
    {
        var closed = 0;
        foreach (var entry in sessions.IdleSince(now - Options.IdleTimeout))
        {
            if (await CloseAsync(entry, TerminalCloseReasons.Idle, notify: true, sessions, events, logger)) closed++;
        }
        return closed;
    }

    private TerminalEntry? Owned(Guid sessionId, string connectionId) =>
        sessions.Find(sessionId) is { } entry && entry.Owner.ConnectionId == connectionId ? entry : null;

    /// <summary>Reads the shell's output until it ends or the session is closed from this side.</summary>
    private static async Task PumpAsync(TerminalEntry entry, ITerminalSessions sessions, ITerminalEvents events, ILogger logger)
    {
        var buffer = new byte[ReadBufferSize];
        var decoder = new Utf8Chunker();
        var reason = TerminalCloseReasons.Exited;
        try
        {
            while (true)
            {
                var read = await entry.Session.ReadAsync(buffer, entry.Stopping.Token);
                if (read == 0) break;
                var text = decoder.Decode(buffer.AsSpan(0, read));
                if (text.Length > 0) await events.OutputAsync(entry.Owner.ConnectionId, entry.Id, text);
            }
        }
        catch (OperationCanceledException) when (entry.Stopping.IsCancellationRequested)
        {
            return; // closed from this side: the closer already cleaned up
        }
        catch (Exception error)
        {
            // Never log the output itself; the exception type is enough to diagnose.
            logger.LogWarning("Terminal {SessionId} output stopped: {Error}", entry.Id, error.GetType().Name);
            reason = TerminalCloseReasons.Lost;
        }
        await CloseAsync(entry, reason, notify: true, sessions, events, logger);
    }

    /// <summary>Exactly one caller wins <see cref="ITerminalSessions.Remove"/> and disposes; returns whether it was this one.</summary>
    private static async Task<bool> CloseAsync(TerminalEntry entry, string reason, bool notify, ITerminalSessions sessions,
        ITerminalEvents events, ILogger logger)
    {
        if (!sessions.Remove(entry.Id)) return false;
        await entry.Stopping.CancelAsync();
        await entry.Session.DisposeAsync(); // Stopping is not disposed: the pump may still read its token
        logger.LogInformation("Terminal {SessionId} closed ({Reason})", entry.Id, reason);
        if (notify)
        {
            try
            {
                await events.ClosedAsync(entry.Owner.ConnectionId, entry.Id, reason);
            }
            catch (Exception error)
            {
                logger.LogDebug("Terminal {SessionId} close event not delivered: {Error}", entry.Id, error.GetType().Name);
            }
        }
        return true;
    }
}
