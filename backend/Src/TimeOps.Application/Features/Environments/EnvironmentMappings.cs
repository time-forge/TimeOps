using TimeOps.Contracts.Environments;
using TimeOps.Domains.Entities;
using ContractMode = TimeOps.Contracts.Environments.EnvironmentRuleMode;
using DomainMode = TimeOps.Domains.Entities.EnvironmentRuleMode;
using ContractTarget = TimeOps.Contracts.Environments.EnvironmentRuleTarget;
using DomainTarget = TimeOps.Domains.Entities.EnvironmentRuleTarget;

namespace TimeOps.Application.Features.Environments;

public static class EnvironmentMappings
{
    public static EnvironmentResponse ToResponse(this AppEnvironment environment, IReadOnlyDictionary<Guid, string> clusterNames,
        IReadOnlyDictionary<Guid, string> dockerHostNames, int applicationCount, int dockerApplicationCount, int violations) =>
        new(environment.Id, environment.Name, environment.Description, environment.Color, environment.Protected,
            environment.SortOrder,
            [.. environment.Rules.Select(r => new EnvironmentRuleResponse(r.ClusterId,
                r.ClusterId is { } id ? clusterNames.GetValueOrDefault(id) : null, r.NamespacePattern, r.Mode.ToContract(),
                r.Target.ToContract(), r.DockerHostId, r.DockerHostId is { } hostId ? dockerHostNames.GetValueOrDefault(hostId) : null))],
            applicationCount, violations, environment.CreatedAt, environment.UpdatedAt, dockerApplicationCount);

    public static IEnumerable<EnvironmentRuleSpec> ToRules(this IReadOnlyList<EnvironmentRuleRequest> rules) =>
        rules.Select(r => new EnvironmentRuleSpec(r.Target.ToDomain(), r.ClusterId, r.DockerHostId, r.NamespacePattern, r.Mode.ToDomain()));

    public static ContractTarget ToContract(this DomainTarget target) => target switch
    {
        DomainTarget.Cluster => ContractTarget.Cluster,
        DomainTarget.DockerHost => ContractTarget.DockerHost,
        _ => throw new ArgumentOutOfRangeException(nameof(target), target, null),
    };

    public static DomainTarget ToDomain(this ContractTarget target) => target switch
    {
        ContractTarget.Cluster => DomainTarget.Cluster,
        ContractTarget.DockerHost => DomainTarget.DockerHost,
        _ => throw new ArgumentOutOfRangeException(nameof(target), target, null),
    };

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
