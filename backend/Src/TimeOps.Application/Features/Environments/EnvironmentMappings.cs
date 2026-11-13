using TimeOps.Contracts.Environments;
using TimeOps.Domains.Entities;
using ContractMode = TimeOps.Contracts.Environments.EnvironmentRuleMode;
using DomainMode = TimeOps.Domains.Entities.EnvironmentRuleMode;

namespace TimeOps.Application.Features.Environments;

public static class EnvironmentMappings
{
    public static EnvironmentResponse ToResponse(this AppEnvironment environment, IReadOnlyDictionary<Guid, string> clusterNames,
        int applicationCount, int violations) =>
        new(environment.Id, environment.Name, environment.Description, environment.Color, environment.Protected,
            environment.SortOrder,
            [.. environment.Rules.Select(r => new EnvironmentRuleResponse(r.ClusterId,
                r.ClusterId is { } id ? clusterNames.GetValueOrDefault(id) : null, r.NamespacePattern, r.Mode.ToContract()))],
            applicationCount, violations, environment.CreatedAt, environment.UpdatedAt);

    public static IEnumerable<(Guid? ClusterId, string NamespacePattern, DomainMode Mode)> ToRules(
        this IReadOnlyList<EnvironmentRuleRequest> rules) =>
        rules.Select(r => (r.ClusterId, r.NamespacePattern, r.Mode.ToDomain()));

    public static ContractMode ToContract(this DomainMode mode) => mode switch
    {
        DomainMode.Default => ContractMode.Default,
        DomainMode.Only => ContractMode.Only,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
    };

    public static DomainMode ToDomain(this ContractMode mode) => mode switch
    {
        ContractMode.Default => DomainMode.Default,
        ContractMode.Only => DomainMode.Only,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null),
    };
}
