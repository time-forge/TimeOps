using Microsoft.AspNetCore.SignalR;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.Runs;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Docker;
using TimeOps.Application.Features.Docker;
using TimeOps.Contracts.Runs;

namespace TimeOps.Api.Hubs;

/// <summary>
/// Live run logs (/hubs/runs). A viewer first loads the run and its stored lines over REST, then subscribes with the
/// last sequence it has; it receives buffered lines above it, then live events. Same session cookie as the Api.
/// </summary>
public sealed class RunsHub(IRunService runs, IAppRunService appRuns, IDockerAppRunService dockerRuns) : Hub
{
    public const string Route = ApiRoutes.HubsPrefix + "/runs";
    private const string GroupPrefix = "run:";

    public static class Events
    {
        public const string Log = "RunLog";
        public const string Step = "RunStep";
        public const string Status = "RunStatus";
        /// <summary>Application run status (<c>AppRunResponse</c>); application runs reuse <see cref="Log"/> and <see cref="Step"/>.</summary>
        public const string AppStatus = "AppRunStatus";
        /// <summary>Docker application run status (<c>DockerAppRunResponse</c>); lines and steps as <see cref="Log"/> / <see cref="Step"/>.</summary>
        public const string DockerStatus = "DockerAppRunStatus";
    }

    public static string Group(Guid runId) => GroupPrefix + runId.ToString("N");

    /// <summary>Joins the run's group; returns lines not yet stored with a sequence above <paramref name="afterSeq"/>.</summary>
    public async Task<IReadOnlyList<RunLogLine>> Subscribe(Guid workspaceId, Guid runId, long afterSeq)
    {
        // Authorize (run in this workspace) before joining. Then join, then read the buffer again: a line arriving in
        // between is delivered twice at worst, never lost (clients dedupe by seq).
        var check = await runs.GetLiveLinesAsync(workspaceId, runId, afterSeq, Context.ConnectionAborted);
        if (check.IsFailed) throw new HubException(check.Errors[0].Message);
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(runId), Context.ConnectionAborted);
        var lines = await runs.GetLiveLinesAsync(workspaceId, runId, afterSeq, Context.ConnectionAborted);
        return lines.IsSuccess ? lines.Value : check.Value;
    }

    /// <summary>As <see cref="Subscribe"/> for an application run.</summary>
    public async Task<IReadOnlyList<RunLogLine>> SubscribeApp(Guid workspaceId, Guid runId, long afterSeq)
    {
        var check = await appRuns.GetLiveLinesAsync(workspaceId, runId, afterSeq, Context.ConnectionAborted);
        if (check.IsFailed) throw new HubException(check.Errors[0].Message);
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(runId), Context.ConnectionAborted);
        var lines = await appRuns.GetLiveLinesAsync(workspaceId, runId, afterSeq, Context.ConnectionAborted);
        return lines.IsSuccess ? lines.Value : check.Value;
    }

    /// <summary>As <see cref="Subscribe"/> for a Docker application run.</summary>
    public async Task<IReadOnlyList<RunLogLine>> SubscribeDocker(Guid workspaceId, Guid runId, long afterSeq)
    {
        var check = await dockerRuns.GetLiveLinesAsync(workspaceId, runId, afterSeq, Context.ConnectionAborted);
        if (check.IsFailed) throw new HubException(check.Errors[0].Message);
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(runId), Context.ConnectionAborted);
        var lines = await dockerRuns.GetLiveLinesAsync(workspaceId, runId, afterSeq, Context.ConnectionAborted);
        return lines.IsSuccess ? lines.Value : check.Value;
    }

    public Task Unsubscribe(Guid runId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, Group(runId));
}

/// <summary><see cref="IRunEvents"/> over SignalR groups (one group per run).</summary>
public sealed class SignalRRunEvents(IHubContext<RunsHub> hub) : IRunEvents
{
    public Task LineAsync(Guid runId, RunLogLine line) => hub.Clients.Group(RunsHub.Group(runId)).SendAsync(RunsHub.Events.Log, runId, line);

    public Task StepAsync(Guid runId, RunStepResponse step) => hub.Clients.Group(RunsHub.Group(runId)).SendAsync(RunsHub.Events.Step, runId, step);

    public Task StatusAsync(Guid runId, RunResponse run) => hub.Clients.Group(RunsHub.Group(runId)).SendAsync(RunsHub.Events.Status, runId, run);

    public Task AppStatusAsync(Guid runId, AppRunResponse run) =>
        hub.Clients.Group(RunsHub.Group(runId)).SendAsync(RunsHub.Events.AppStatus, runId, run);

    public Task DockerAppStatusAsync(Guid runId, DockerAppRunResponse run) =>
        hub.Clients.Group(RunsHub.Group(runId)).SendAsync(RunsHub.Events.DockerStatus, runId, run);
}
