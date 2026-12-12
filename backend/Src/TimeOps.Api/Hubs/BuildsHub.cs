using Microsoft.AspNetCore.SignalR;
using TimeOps.Application.Features.Builds;
using TimeOps.Contracts.Builds;
using TimeOps.Contracts.Runs;

namespace TimeOps.Api.Hubs;

/// <summary>
/// Live build logs (/hubs/builds), the Builds feature's own hub (it may move to an application of its own). Same protocol
/// as <see cref="RunsHub"/>: load the build and its stored lines over REST, then subscribe with the last sequence held;
/// lines and steps use the run event names, the build's status <see cref="Events.Status"/>.
/// </summary>
public sealed class BuildsHub(IBuildService builds) : Hub
{
    public const string Route = ApiRoutes.HubsPrefix + "/builds";
    private const string GroupPrefix = "build:";

    public static class Events
    {
        public const string Log = RunsHub.Events.Log;
        public const string Step = RunsHub.Events.Step;
        public const string Status = "BuildStatus";
    }

    public static string Group(Guid runId) => GroupPrefix + runId.ToString("N");

    /// <summary>Joins the build's group; returns lines not yet stored with a sequence above <paramref name="afterSeq"/>.</summary>
    public async Task<IReadOnlyList<RunLogLine>> Subscribe(Guid workspaceId, Guid runId, long afterSeq)
    {
        // Authorize first, join, then read the buffer again: a line in between arrives twice at worst (clients dedupe by seq).
        var check = await builds.GetLiveLinesAsync(workspaceId, runId, afterSeq, Context.ConnectionAborted);
        if (check.IsFailed) throw new HubException(check.Errors[0].Message);
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(runId), Context.ConnectionAborted);
        var lines = await builds.GetLiveLinesAsync(workspaceId, runId, afterSeq, Context.ConnectionAborted);
        return lines.IsSuccess ? lines.Value : check.Value;
    }

    public Task Unsubscribe(Guid runId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, Group(runId));
}

/// <summary><see cref="IBuildEvents"/> over SignalR groups (one group per build).</summary>
public sealed class SignalRBuildEvents(IHubContext<BuildsHub> hub) : IBuildEvents
{
    public Task LineAsync(Guid runId, RunLogLine line) => hub.Clients.Group(BuildsHub.Group(runId)).SendAsync(BuildsHub.Events.Log, runId, line);

    public Task StepAsync(Guid runId, RunStepResponse step) => hub.Clients.Group(BuildsHub.Group(runId)).SendAsync(BuildsHub.Events.Step, runId, step);

    public Task StatusAsync(Guid runId, BuildRunResponse run) =>
        hub.Clients.Group(BuildsHub.Group(runId)).SendAsync(BuildsHub.Events.Status, runId, run);
}
