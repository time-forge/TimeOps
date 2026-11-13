using TimeOps.Application.Services;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Environments;

/// <summary>Audit entries of environments (category <c>environment</c>); details name things only.</summary>
public static class EnvironmentAudit
{
    public const string TargetType = "Environment";

    public static class Details
    {
        public const string Protected = "protected";
        public const string Rules = "rules";
        public const string Order = "order";
    }

    public static AuditEntry Created(AppEnvironment environment) => Entry(environment, AuditActions.EnvironmentCreate, Describe(environment));

    public static AuditEntry Updated(AppEnvironment environment) => Entry(environment, AuditActions.EnvironmentUpdate, Describe(environment));

    public static AuditEntry Deleted(AppEnvironment environment) => Entry(environment, AuditActions.EnvironmentDelete, null);

    /// <summary>One event for the workspace: the new order as environment ids.</summary>
    public static AuditEntry Reordered(Guid workspaceId, IReadOnlyList<Guid> order) =>
        new(workspaceId, AuditCategory.Environment, AuditActions.EnvironmentReorder, AuditOutcome.Succeeded, TargetType, workspaceId.ToString(),
            TargetType, null, new Dictionary<string, object?> { [Details.Order] = order });

    private static Dictionary<string, object?> Describe(AppEnvironment environment) => new()
    {
        [Details.Protected] = environment.Protected,
        [Details.Rules] = environment.Rules.Count,
    };

    private static AuditEntry Entry(AppEnvironment environment, string action, IReadOnlyDictionary<string, object?>? details) =>
        new(environment.WorkspaceId, AuditCategory.Environment, action, AuditOutcome.Succeeded, TargetType, environment.Id.ToString(),
            environment.Name, null, details);
}
