using Microsoft.AspNetCore.SignalR;
using TimeOps.Application.Features.Pipelines;
using TimeOps.Contracts.Pipelines;

namespace TimeOps.Api.Hubs;

/// <summary>
/// Live pipeline runs (/hubs/pipelines): the run's status and its steps. The log of a step's build comes from
/// <see cref="BuildsHub"/>.
/// </summary>
public sealed class PipelinesHub(IPipelineRunService runs) : Hub
{
    public const string Route = ApiRoutes.HubsPrefix + "/pipelines";
    private const string GroupPrefix = "pipeline-run:";

    public static class Events
    {
        public const string Status = "PipelineRunStatus";
        public const string Step = "PipelineRunStep";
    }

    public static string Group(Guid runId) => GroupPrefix + runId.ToString("N");

    /// <summary>Joins the run's group; returns the run as it is now, so a change in between is not missed.</summary>
    public async Task<PipelineRunDetailResponse> Subscribe(Guid workspaceId, Guid runId)
    {
        // Authorize first, join, then read again.
        var check = await runs.GetAsync(workspaceId, runId, Context.ConnectionAborted);
        if (check.IsFailed) throw new HubException(check.Errors[0].Message);
        await Groups.AddToGroupAsync(Context.ConnectionId, Group(runId), Context.ConnectionAborted);
        var current = await runs.GetAsync(workspaceId, runId, Context.ConnectionAborted);
        return current.IsSuccess ? current.Value : check.Value;
    }

    public Task Unsubscribe(Guid runId) => Groups.RemoveFromGroupAsync(Context.ConnectionId, Group(runId));
}

/// <summary><see cref="IPipelineEvents"/> over SignalR groups (one group per run).</summary>
public sealed class SignalRPipelineEvents(IHubContext<PipelinesHub> hub) : IPipelineEvents
{
    public Task StatusAsync(Guid runId, PipelineRunResponse run) =>
        hub.Clients.Group(PipelinesHub.Group(runId)).SendAsync(PipelinesHub.Events.Status, runId, run);

    public Task StepAsync(Guid runId, PipelineRunStepResponse step) =>
        hub.Clients.Group(PipelinesHub.Group(runId)).SendAsync(PipelinesHub.Events.Step, runId, step);
}
