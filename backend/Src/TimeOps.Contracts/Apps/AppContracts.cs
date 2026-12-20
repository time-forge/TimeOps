using TimeOps.Contracts.Common;

namespace TimeOps.Contracts.Apps;

public enum AppSourceType
{
    /// <summary>Chart from a Helm repository: <c>repoUrl</c> (https) + <c>chart</c> + <c>version</c>.</summary>
    HelmRepo,

    /// <summary>Chart from an OCI registry: <c>repoUrl</c> (<c>oci://…</c>) + <c>version</c>.</summary>
    Oci,

    /// <summary>Plain multi-document YAML in <c>yaml</c>.</summary>
    Yaml,

    /// <summary>A Helm chart or a YAML directory in a connected Git repository: <c>git</c>.</summary>
    Git,
}

/// <summary>Git source of an application.</summary>
/// <param name="RepositoryId">A connected repository of the workspace (source repositories API).</param>
/// <param name="Path">Directory in the repository holding Chart.yaml or YAML manifests; empty = the root.</param>
/// <param name="Revision">Branch, tag, refs/... or full commit SHA; empty = HEAD (the default branch).</param>
/// <param name="ValueFiles">Helm only: value files relative to the path, applied in order before the application's values.</param>
public sealed record AppGitSourceRequest(Guid RepositoryId, string? Path, string? Revision, IReadOnlyList<string>? ValueFiles);

/// <param name="RepositoryName">Null when the repository was deleted meanwhile.</param>
public sealed record AppGitSourceResponse(Guid RepositoryId, string? RepositoryName, string? RepositoryUrl, string? Path, string Revision,
    IReadOnlyList<string> ValueFiles);

/// <param name="ValuesYaml">Helm values (a YAML mapping). Encrypted at rest, shown in the UI, never logged. May reference
/// workspace secrets as <c>${{ secrets.NAME }}</c> in string values.</param>
/// <param name="Yaml">Manifests; secret references only in <c>stringData</c> of <c>kind: Secret</c> objects.</param>
/// <param name="TimeoutSeconds">Health wait, 30–3600; null = 300.</param>
/// <param name="ManagedSecretName">Name of the Secret TimeOps renders from <paramref name="ManagedSecretKeys"/>; null = <c>&lt;app&gt;-secrets</c>.</param>
/// <param name="ManagedSecretKeys">Workspace secrets the managed Secret holds (keys = names); null or empty = no managed Secret.</param>
public sealed record CreateAppRequest(
    Guid ClusterId,
    string Name,
    string Namespace,
    AppSourceType SourceType,
    string? RepoUrl,
    string? Chart,
    string? Version,
    string? ValuesYaml,
    string? Yaml,
    bool AdoptExisting,
    bool OverwriteSecrets,
    int? TimeoutSeconds,
    string? ManagedSecretName = null,
    IReadOnlyList<string>? ManagedSecretKeys = null,
    IReadOnlyList<Guid>? VariableGroupIds = null,
    AppGitSourceRequest? Git = null,
    Guid? EnvironmentId = null);

/// <summary>Cluster, name and namespace never change (they identify the application's objects).</summary>
public sealed record UpdateAppRequest(
    AppSourceType SourceType,
    string? RepoUrl,
    string? Chart,
    string? Version,
    string? ValuesYaml,
    string? Yaml,
    bool AdoptExisting,
    bool OverwriteSecrets,
    int? TimeoutSeconds,
    string? ManagedSecretName = null,
    IReadOnlyList<string>? ManagedSecretKeys = null,
    IReadOnlyList<Guid>? VariableGroupIds = null,
    AppGitSourceRequest? Git = null,
    Guid? EnvironmentId = null);

/// <param name="SecretRefs">Workspace secret names the source and the managed Secret reference, plus the ones only the last successful apply found in the rendered manifests (a chart's own values or templates).</param>
/// <param name="SecretsChanged">A referenced name resolves to another secret or version (or the references changed) since the last successful apply.</param>
/// <param name="VariableRefs">As <paramref name="SecretRefs"/>, for workspace variables.</param>
/// <param name="VariablesChanged">A referenced variable resolves to another group or value (or the references changed) since the last successful apply.</param>
/// <param name="VariableGroups">Attached variable groups in resolution order.</param>
/// <param name="SourceChanged">
/// The application was applied and its source, version, values, managed Secret or variable groups changed since the last
/// successful apply (an apply would deploy something else). Changes made in the cluster are not detected.
/// </param>
public sealed record AppResponse(
    Guid Id,
    Guid ClusterId,
    string? ClusterName,
    string Name,
    string Namespace,
    AppSourceType SourceType,
    string? RepoUrl,
    string? Chart,
    string? Version,
    string? ValuesYaml,
    string? Yaml,
    bool AdoptExisting,
    bool OverwriteSecrets,
    int TimeoutSeconds,
    int Revision,
    int InventoryCount,
    Guid? LastRunId,
    DateTime? LastAppliedAt,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    bool SourceUnreadable,
    IReadOnlyList<string> SecretRefs,
    string? ManagedSecretName,
    IReadOnlyList<string> ManagedSecretKeys,
    bool SecretsChanged,
    IReadOnlyList<AppVariableGroupResponse> VariableGroups,
    bool SourceChanged,
    IReadOnlyList<string> VariableRefs,
    bool VariablesChanged,
    AppGitSourceResponse? Git = null,
    AppEnvironmentResponse? Environment = null);

/// <summary>The environment labelling an application (<c>docs/api/environments.md</c>).</summary>
/// <param name="Protected">Apply and uninstall need <see cref="StartAppRunRequest"/>'s <c>ConfirmEnvironment</c> = <see cref="Name"/>.</param>
public sealed record AppEnvironmentResponse(Guid Id, string Name, string Color, bool Protected);

/// <summary>An attached variable group, in resolution order (the last one holding a name wins).</summary>
public sealed record AppVariableGroupResponse(Guid Id, string Name);

/// <summary>A row of the applications list (no values or YAML).</summary>
public sealed record AppSummaryResponse(
    Guid Id,
    Guid ClusterId,
    string? ClusterName,
    string Name,
    string Namespace,
    AppSourceType SourceType,
    string? Chart,
    string? Version,
    int Revision,
    int InventoryCount,
    Guid? LastRunId,
    DateTime? LastAppliedAt,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    AppEnvironmentResponse? Environment = null);

/// <summary>
/// Applications list query. <see cref="Search"/> matches the name or namespace (case-insensitive). <see cref="SortBy"/> is a
/// field of the response (<c>name</c> default, <c>namespace</c>, <c>createdAt</c>, <c>lastAppliedAt</c>, …).
/// </summary>
/// <param name="EnvironmentId">Only applications of this environment.</param>
public sealed record AppListRequest(int? Page, int? PageSize, Guid? ClusterId, string? Search, string? SortBy = null, bool? SortDesc = null,
    Guid? EnvironmentId = null);
