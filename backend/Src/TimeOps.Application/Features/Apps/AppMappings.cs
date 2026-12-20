using TimeOps.Application.Features.Environments;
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
        DomainSource.Git => ContractSource.Git,
        _ => ContractSource.HelmRepo,
    };

    public static DomainSource ToDomain(this ContractSource source) => source switch
    {
        ContractSource.Oci => DomainSource.Oci,
        ContractSource.Yaml => DomainSource.Yaml,
        ContractSource.Git => DomainSource.Git,
        _ => DomainSource.HelmRepo,
    };

    /// <param name="source">The decrypted YAML and values (<see cref="AppSourceProtection.Reveal"/>).</param>
    /// <param name="groupNames">Names of the attached groups by id (a missing entry shows the id).</param>
    /// <param name="repository">The Git source's repository (null for other sources, or when it was deleted).</param>
    public static AppResponse ToResponse(this App app, string? clusterName, AppSourceText source, bool secretsChanged,
        IReadOnlyDictionary<Guid, string> groupNames, bool sourceChanged, bool variablesChanged, SourceRepository? repository = null, AppEnvironment? environment = null) =>
        new(app.Id, app.ClusterId, clusterName, app.Name, app.Namespace, app.SourceType.ToContract(), app.RepoUrl, app.Chart, app.Version,
            source.ValuesYaml, source.Yaml, app.AdoptExisting, app.OverwriteSecrets, app.TimeoutSeconds, app.Revision, app.InventoryCount,
            app.LastRunId, app.LastAppliedAt, app.CreatedAt, app.UpdatedAt, source.Unreadable,
            app.SecretRefs(), app.ManagedSecretName, app.ManagedSecretKeys(), secretsChanged,
            [.. app.VariableGroupIds().Select(id => new AppVariableGroupResponse(id, groupNames.GetValueOrDefault(id, id.ToString())))],
            sourceChanged, app.VariableRefs(), variablesChanged,
            app.SourceRepositoryId is { } repositoryId
                ? new AppGitSourceResponse(repositoryId, repository?.Name, repository?.Url, app.SourcePath,
                    app.SourceRevision ?? App.DefaultSourceRevision, app.ValueFiles())
                : null,
            environment.ToAppEnvironment());

    /// <summary>The environment as shown on an application (null when none).</summary>
    public static AppEnvironmentResponse? ToAppEnvironment(this AppEnvironment? environment) =>
        environment is null ? null : new AppEnvironmentResponse(environment.Id, environment.Name, environment.Color, environment.Protected);

    /// <summary>The request's Git source for the domain (empty revision = HEAD); null for other source types.</summary>
    public static AppGitSource? ToDomain(this AppGitSourceRequest? git, ContractSource sourceType) =>
        sourceType == ContractSource.Git && git is not null
            ? new AppGitSource(git.RepositoryId, string.IsNullOrWhiteSpace(git.Path) ? null : git.Path.Trim().TrimEnd('/'),
                string.IsNullOrWhiteSpace(git.Revision) ? App.DefaultSourceRevision : git.Revision.Trim(),
                [.. (git.ValueFiles ?? []).Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f.Trim())])
            : null;

    public static AppSummaryResponse ToSummary(this App app, string? clusterName, AppEnvironment? environment = null) =>
        new(app.Id, app.ClusterId, clusterName, app.Name, app.Namespace, app.SourceType.ToContract(), app.Chart, app.Version, app.Revision,
            app.InventoryCount, app.LastRunId, app.LastAppliedAt, app.CreatedAt, app.UpdatedAt, environment.ToAppEnvironment());
}
