using FluentResults;
using Microsoft.AspNetCore.SignalR;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Terminal;
using TimeOps.Contracts.Terminal;
using TimeOps.Provisioning.Ssh;
using TimeOps.Api.Configs;
using TimeOps.Domains.Entities;

namespace TimeOps.Api.Hubs;

/// <summary>
/// Interactive shells (/hubs/terminal): SSH on a server (<c>Open</c>) or exec in a pod (<c>OpenPod</c>), same session
/// cookie as the Api (fallback policy). A session belongs to the connection that opened it; it ends with the connection, on <c>Close</c>, when the shell exits, when idle, on
/// logout, and when the sign-in cookie expires (<c>CloseOnAuthenticationExpiration</c>).
/// </summary>
public sealed class TerminalHub(ITerminalService terminals, IDockerContainerShellService dockerShells) : Hub
{
    public const string Route = ApiRoutes.HubsPrefix + "/terminal";

    /// <summary>Largest message a client may send (a big paste; the client also splits input into chunks).</summary>
    public const long MaxReceiveMessageBytes = 1024 * 1024;
    private const string ErrorFormat = "{0}: {1}";

    public static class Events
    {
        public const string Output = "TerminalOutput";
        public const string Closed = "TerminalClosed";
    }

    [Permission(Permissions.Terminal.Use)]
    public async Task<TerminalOpenResponse> Open(Guid workspaceId, Guid serverId, int columns, int rows)
    {
        if (!TerminalSize.IsValid(columns, rows)) return Failed(TerminalErrors.InvalidSize);
        var owner = new TerminalOwner(Context.ConnectionId, UserId());
        var opened = await terminals.OpenAsync(workspaceId, serverId, new TerminalSize(columns, rows), owner, Context.ConnectionAborted);
        return opened.IsSuccess ? new TerminalOpenResponse(opened.Value, null, null) : Failed(opened.Errors[0]);
    }

    /// <summary>A shell in a pod's container (exec, TTY); <paramref name="container"/> null = the pod's default container.</summary>
    [Permission(Permissions.Terminal.Use)]
    public async Task<TerminalOpenResponse> OpenPod(Guid workspaceId, Guid clusterId, string ns, string pod, string? container,
        int columns, int rows)
    {
        if (!TerminalSize.IsValid(columns, rows)) return Failed(TerminalErrors.InvalidSize);
        var owner = new TerminalOwner(Context.ConnectionId, UserId());
        var opened = await terminals.OpenPodAsync(workspaceId, clusterId, ns, pod, container, new TerminalSize(columns, rows), owner,
            Context.ConnectionAborted);
        return opened.IsSuccess ? new TerminalOpenResponse(opened.Value, null, null) : Failed(opened.Errors[0]);
    }

    /// <summary>A shell in a running container of a Docker host (name or id), through the Docker API over SSH.</summary>
    [Permission(Permissions.Terminal.Use)]
    public async Task<TerminalOpenResponse> OpenDockerContainer(Guid workspaceId, Guid dockerHostId, string container, int columns, int rows)
    {
        if (!TerminalSize.IsValid(columns, rows)) return Failed(TerminalErrors.InvalidSize);
        var owner = new TerminalOwner(Context.ConnectionId, UserId());
        var opened = await dockerShells.OpenAsync(workspaceId, dockerHostId, container, new TerminalSize(columns, rows), owner,
            Context.ConnectionAborted);
        return opened.IsSuccess ? new TerminalOpenResponse(opened.Value, null, null) : Failed(opened.Errors[0]);
    }

    public async Task Input(Guid sessionId, string data) =>
        ThrowIfFailed(await terminals.WriteAsync(sessionId, Context.ConnectionId, data, Context.ConnectionAborted));

    public async Task Resize(Guid sessionId, int columns, int rows)
    {
        if (!TerminalSize.IsValid(columns, rows)) ThrowIfFailed(Result.Fail(TerminalErrors.InvalidSize));
        ThrowIfFailed(await terminals.ResizeAsync(sessionId, Context.ConnectionId, new TerminalSize(columns, rows)));
    }

    public async Task Close(Guid sessionId) => ThrowIfFailed(await terminals.CloseAsync(sessionId, Context.ConnectionId));

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        await terminals.CloseAllForConnectionAsync(Context.ConnectionId);
        await base.OnDisconnectedAsync(exception);
    }

    private Guid UserId() =>
        Guid.TryParse(Context.UserIdentifier, out var id) ? id : throw new HubException(nameof(Context.UserIdentifier));

    private static TerminalOpenResponse Failed(IError error) =>
        error is AppError app ? new TerminalOpenResponse(null, app.Code, app.Message) : throw new HubException(error.Message);

    private static void ThrowIfFailed(Result result)
    {
        if (result.IsSuccess) return;
        var error = result.Errors[0];
        throw new HubException(error is AppError app ? string.Format(ErrorFormat, app.Code, app.Message) : error.Message);
    }
}

/// <summary><see cref="ITerminalEvents"/> over SignalR: only the owning connection receives a session's events.</summary>
public sealed class SignalRTerminalEvents(IHubContext<TerminalHub> hub) : ITerminalEvents
{
    public Task OutputAsync(string connectionId, Guid sessionId, string data) =>
        hub.Clients.Client(connectionId).SendAsync(TerminalHub.Events.Output, sessionId, data);

    public Task ClosedAsync(string connectionId, Guid sessionId, string reason) =>
        hub.Clients.Client(connectionId).SendAsync(TerminalHub.Events.Closed, sessionId, reason);
}
