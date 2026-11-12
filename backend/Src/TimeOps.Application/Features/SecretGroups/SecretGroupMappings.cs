using TimeOps.Contracts.SecretGroups;
using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.SecretGroups;

public static class SecretGroupMappings
{
    public static SecretGroupResponse ToResponse(this SecretGroup group, int secretCount, IReadOnlyList<SecretGroupUsageResponse> usedBy,
        IReadOnlyDictionary<Guid, string> clusterNames) =>
        new(group.Id, group.Name, group.Description, group.Provider.ToContract(), group.IsDefault,
            [.. group.Scopes.Select(s => new SecretGroupScopeResponse(s.ClusterId, s.ClusterId is { } id ? clusterNames.GetValueOrDefault(id) : null,
                s.NamespacePattern))],
            secretCount, usedBy, group.CreatedAt, group.CreatedBy, group.UpdatedAt, group.UpdatedBy);

    public static SecretGroupProvider ToContract(this SecretProvider provider) => provider switch
    {
        SecretProvider.Timeops => SecretGroupProvider.Timeops,
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
    };

    public static IEnumerable<(Guid? ClusterId, string NamespacePattern)> ToScopes(this IReadOnlyList<SecretGroupScopeRequest>? scopes) =>
        (scopes ?? []).Select(s => (s.ClusterId, s.NamespacePattern));
}
