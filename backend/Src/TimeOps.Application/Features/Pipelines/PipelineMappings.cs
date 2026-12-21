using System.Text.Json;
using System.Text.Json.Serialization;
using TimeOps.Application.Features.Runs;
using TimeOps.Contracts.Pipelines;
using TimeOps.Domains.Entities;
using ContractStepStatus = TimeOps.Contracts.Pipelines.PipelineStepStatus;
using DomainStepStatus = TimeOps.Domains.Entities.PipelineStepStatus;

namespace TimeOps.Application.Features.Pipelines;

public static class PipelineMappings
{
    public static PipelineResponse ToResponse(this Pipeline p, PipelineRun? lastRun) =>
        new(p.Id, p.Name, lastRun?.ToResponse(), p.CreatedBy, p.CreatedAt, p.UpdatedBy, p.UpdatedAt);

    public static PipelineRunResponse ToResponse(this PipelineRun r) =>
        new(r.Id, r.PipelineId, r.PipelineName, r.Number, r.Tag, r.DockerHostId, r.DockerHostName, PipelineRunRecords.ReadSources(r.CommitsJson),
            r.Status.ToContract(), r.TriggeredBy, r.QueuedAt, r.StartedAt, r.FinishedAt, r.ErrorMessage,
            r.DeployOfRunId);

    /// <summary>
    /// A run that ended without its worker (interrupted by the sweep, cancelled while queued) leaves its steps as they were:
    /// they are shown as what the run's end makes of them.
    /// </summary>
    public static PipelineRunStepResponse ToResponse(this PipelineRunStep s, RunStatus run)
    {
        var ended = run is not (RunStatus.Queued or RunStatus.Running);
        var status = s.Status switch
        {
            DomainStepStatus.Pending => ended ? ContractStepStatus.Skipped : ContractStepStatus.Pending,
            DomainStepStatus.Running => ended ? ContractStepStatus.Interrupted : ContractStepStatus.Running,
            DomainStepStatus.Succeeded => ContractStepStatus.Succeeded,
            DomainStepStatus.Failed => ContractStepStatus.Failed,
            DomainStepStatus.Cancelled => ContractStepStatus.Cancelled,
            DomainStepStatus.Interrupted => ContractStepStatus.Interrupted,
            DomainStepStatus.Skipped => ContractStepStatus.Skipped,
            _ => throw new ArgumentOutOfRangeException(nameof(s), s.Status, null),
        };
        return new PipelineRunStepResponse(s.Id, s.Sequence, s.Name, s.Type, status, s.Message, s.StartedAt, s.FinishedAt,
            PipelineRunRecords.ReadChildren(s.ChildrenJson));
    }
}

/// <summary>The JSON columns of a pipeline run.</summary>
public static class PipelineRunRecords
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    public static string Write(IReadOnlyList<PipelineRunSourceResponse> sources) => JsonSerializer.Serialize(sources, Json);

    public static string Write(IReadOnlyList<PipelineStepChildResponse> children) => JsonSerializer.Serialize(children, Json);

    public static IReadOnlyList<PipelineRunSourceResponse> ReadSources(string json) =>
        JsonSerializer.Deserialize<List<PipelineRunSourceResponse>>(json, Json) ?? [];

    public static IReadOnlyList<PipelineStepChildResponse> ReadChildren(string? json) =>
        json is null ? [] : JsonSerializer.Deserialize<List<PipelineStepChildResponse>>(json, Json) ?? [];
}
