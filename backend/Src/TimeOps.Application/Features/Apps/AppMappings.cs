using TimeOps.Contracts.Apps;
using TimeOps.Domains.Entities;
using ContractSource = TimeOps.Contracts.Apps.AppSourceType;
using DomainSource = TimeOps.Domains.Entities.AppSourceType;

namespace TimeOps.Application.Features.Apps;

public static class AppMappings
{
    public static ContractSource ToContract(this DomainSource source) => source switch
    {
        DomainSource.Oci => ContractSource.Oci,
        DomainSource.Yaml => ContractSource.Yaml,
        _ => ContractSource.HelmRepo,
    };

    public static DomainSource ToDomain(this ContractSource source) => source switch
    {
        ContractSource.Oci => DomainSource.Oci,
        ContractSource.Yaml => DomainSource.Yaml,
        _ => DomainSource.HelmRepo,
    };

    /// <param name="source">The decrypted YAML and values (<see cref="AppSourceProtection.Reveal"/>).</param>
    /// <param name="groupNames">Names of the attached groups by id (a missing entry shows the id).</param>
    public static AppResponse ToResponse(this App app, string? clusterName, AppSourceText source, bool secretsChanged,
        IReadOnlyDictionary<Guid, string> groupNames, bool sourceChanged) =>
        new(app.Id, app.ClusterId, clusterName, app.Name, app.Namespace, app.SourceType.ToContract(), app.RepoUrl, app.Chart, app.Version,
            source.ValuesYaml, source.Yaml, app.AdoptExisting, app.OverwriteSecrets, app.TimeoutSeconds, app.Revision, app.InventoryCount,
            app.LastRunId, app.LastAppliedAt, app.CreatedAt, app.UpdatedAt, source.Unreadable,
            app.SecretRefs(), app.ManagedSecretName, app.ManagedSecretKeys(), secretsChanged,
            [.. app.SecretGroupIds().Select(id => new AppSecretGroupResponse(id, groupNames.GetValueOrDefault(id, id.ToString())))],
            sourceChanged);

    public static AppSummaryResponse ToSummary(this App app, string? clusterName) =>
        new(app.Id, app.ClusterId, clusterName, app.Name, app.Namespace, app.SourceType.ToContract(), app.Chart, app.Version, app.Revision,
            app.InventoryCount, app.LastRunId, app.LastAppliedAt, app.CreatedAt, app.UpdatedAt);
}
