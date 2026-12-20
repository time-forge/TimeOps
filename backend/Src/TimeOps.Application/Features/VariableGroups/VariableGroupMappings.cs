using TimeOps.Contracts.VariableGroups;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.VariableGroups;

public static class VariableGroupMappings
{
    public static VariableGroupResponse ToResponse(this VariableGroup group, int secretCount, int variableCount,
        IReadOnlyList<VariableGroupUsageResponse> usedBy, IReadOnlyDictionary<Guid, string> clusterNames, IReadOnlyDictionary<Guid, string> environmentNames) =>
        new(group.Id, group.Name, group.Description, group.Provider.ToContract(), group.IsDefault,
            [.. group.Scopes.Select(s => new VariableGroupScopeResponse(s.ClusterId, s.ClusterId is { } id ? clusterNames.GetValueOrDefault(id) : null,
                s.NamespacePattern, s.EnvironmentId, s.EnvironmentId is { } env ? environmentNames.GetValueOrDefault(env) : null))],
            secretCount, variableCount, usedBy, group.CreatedAt, group.CreatedBy, group.UpdatedAt, group.UpdatedBy);

    public static VariableGroupProvider ToContract(this SecretProvider provider) => provider switch
    {
        SecretProvider.Timeops => VariableGroupProvider.Timeops,
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
    };

    public static IEnumerable<(Guid? ClusterId, string NamespacePattern, Guid? EnvironmentId)> ToScopes(
        this IReadOnlyList<VariableGroupScopeRequest>? scopes) =>
        (scopes ?? []).Select(s => (s.ClusterId, s.NamespacePattern, s.EnvironmentId));
}
