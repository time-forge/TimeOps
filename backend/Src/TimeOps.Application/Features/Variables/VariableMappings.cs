using TimeOps.Contracts.Variables;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Variables;

public static class VariableMappings
{
    public static WorkspaceVariableResponse ToResponse(this WorkspaceVariable variable, IReadOnlyList<VariableUsageResponse> usedBy, string groupName) =>
        new(variable.Id, variable.Name, variable.Description, variable.Value, variable.CreatedAt, variable.CreatedBy, variable.UpdatedAt,
            variable.UpdatedBy, usedBy, variable.GroupId, groupName);

    /// <summary>What a run applied, by name (a deleted group's name is empty).</summary>
    public static IReadOnlyList<AppliedVariableResponse> ToResponses(this IReadOnlyDictionary<string, AppliedVariable> applied,
        IReadOnlyDictionary<Guid, string> groupNames) =>
        [.. applied.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => new AppliedVariableResponse(p.Key, groupNames.GetValueOrDefault(p.Value.GroupId, string.Empty), p.Value.Value))];
}
