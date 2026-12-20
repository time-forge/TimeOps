using TimeOps.Application.Services;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Pipelines;

/// <summary>Audit entries of pipelines (category <c>pipeline</c>). Runs have a history of their own.</summary>
public static class PipelineAudit
{
    public const string TargetType = "Pipeline";

    public static AuditEntry Created(Pipeline pipeline) => Entry(pipeline, AuditActions.PipelineCreate);

    public static AuditEntry Updated(Pipeline pipeline) => Entry(pipeline, AuditActions.PipelineUpdate);

    public static AuditEntry Deleted(Pipeline pipeline) => Entry(pipeline, AuditActions.PipelineDelete);

    private static AuditEntry Entry(Pipeline pipeline, string action) =>
        new(pipeline.WorkspaceId, AuditCategory.Pipeline, action, AuditOutcome.Succeeded, TargetType, pipeline.Id.ToString(), pipeline.Name);
}
