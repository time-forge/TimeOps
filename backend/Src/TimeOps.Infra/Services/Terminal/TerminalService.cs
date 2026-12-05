using System.Text;
using FluentResults;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.ClusterResources;
using TimeOps.Application.Features.Servers;
using TimeOps.Application.Features.Terminal;
using TimeOps.Application.Services;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Services.ClusterResources;
using TimeOps.Infra.Services.Servers;
using TimeOps.Kubernetes.Exec;
using TimeOps.Kubernetes.Resources;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.Infra.Services.Terminal;

/// <summary>
/// Opens and drives terminal sessions: SSH shells on servers and exec shells in pods (<see cref="PodTerminalSession"/>). Scoped like every service; the live sessions and their output pumps only
/// use singletons (<see cref="ITerminalSessions"/>, <see cref="ITerminalEvents"/>, logger), so they outlive the scope.
/// Terminal input and output are never logged.
/// </summary>
public sealed class TerminalService(
    IServerRepository servers,
    ICredentialRepository credentials,
    ServerSsh ssh,
    IClusterRepository clusters,
    IClusterConnector connector,
    IPodShellOpener podShells,
    IAuditService audit,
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

        return await StartAsync(session, $"server {serverId}", owner, ct);
    }

    public async Task<Result<Guid>> OpenPodAsync(Guid workspaceId, Guid clusterId, string ns, string pod, string? container,
        TerminalSize size, TerminalOwner owner, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(ns)) return ClusterResourceErrors.NamespaceRequired(ResourceKinds.Pod.Kind);
        ns = ns.Trim();
        // Refuse early (before connecting) when the process is full; StartAsync checks again atomically.
        if (sessions.ForConnection(owner.ConnectionId).Count >= Options.MaxSessionsPerConnection) return TerminalErrors.SessionLimit;

        var opened = await ClusterApiCalls.RunKeepingSessionAsync<(ITerminalSession Session, string Container)>(clusters, connector,
            workspaceId, clusterId, async (kube, _) =>
            {
                var live = await kube.Rest.GetAsync(ResourceKinds.ObjectPath(ResourceKinds.Pod, ns, pod), ct);
                if (live is null) return ClusterResourceErrors.NotFound(ResourceKinds.Pod.Kind, ns, pod);
                var (refusal, name) = PodShell.SelectContainer(live, container);
                switch (refusal)
                {
                    case PodShellRefusal.PodNotRunning: return TerminalErrors.PodNotRunning(ns, pod);
                    case PodShellRefusal.ContainerNotFound: return TerminalErrors.ContainerNotFound(pod, name);
                    case PodShellRefusal.ContainerNotRunning: return TerminalErrors.ContainerNotRunning(pod, name!);
                }
                var shell = await podShells.OpenAsync(kube, new PodShellTarget(ns, pod, name!), size.Columns, size.Rows, ct);
                return ((ITerminalSession)new PodTerminalSession(shell, kube, logger), name!);
            }, ct);
        if (opened.IsFailed) return opened.ToResult();

        var (session, selected) = opened.Value;
        // Audited once the session is registered and before its output reaches the browser (like a reveal).
        return await StartAsync(session, $"pod {ns}/{pod} ({selected}) in cluster {clusterId}", owner, ct,
            () => audit.RecordAsync(ResourceAudit.Entry(workspaceId, clusterId, ResourceKinds.Pod, ns, pod, AuditActions.PodExec,
                new Dictionary<string, object?> { [ResourceAudit.ContainerDetail] = selected }), ct));
    }

    public Task<Result<Guid>> AttachAsync(ITerminalSession session, string target, TerminalOwner owner, Func<Task>? beforeOutput,
        CancellationToken ct) =>
        StartAsync(session, target, owner, ct, beforeOutput);

    public bool HasRoom(string connectionId) => sessions.ForConnection(connectionId).Count < Options.MaxSessionsPerConnection;

    /// <summary>
    /// Registers an open session (or disposes it when a limit is reached), runs <paramref name="beforeOutput"/> (audit)
    /// and starts its output pump.
    /// </summary>
    private async Task<Result<Guid>> StartAsync(ITerminalSession session, string target, TerminalOwner owner, CancellationToken ct,
        Func<Task>? beforeOutput = null)
    {
        var entry = new TerminalEntry(Guid.CreateVersion7(), owner, target, session, Now);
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

        logger.LogInformation("Terminal {SessionId} opened on {Target} by user {UserId}", entry.Id, target, owner.UserId);
        if (beforeOutput is not null) await beforeOutput();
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
        catch (Exception error) when (IsConnectionLoss(error))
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
        catch (Exception error) when (IsConnectionLoss(error))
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

    /// <summary>The remote side is gone: SSH failed, or a pod shell's WebSocket closed under a write.</summary>
    private static bool IsConnectionLoss(Exception error) =>
        error is SshConnectException or IOException or System.Net.WebSockets.WebSocketException or ObjectDisposedException;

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
