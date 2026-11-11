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
}

/// <param name="ValuesYaml">Helm values (a YAML mapping). Encrypted at rest, shown in the UI, never logged.</param>
/// <param name="TimeoutSeconds">Health wait, 30–3600; null = 300.</param>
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
    int? TimeoutSeconds);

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
    int? TimeoutSeconds);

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
    bool SourceUnreadable);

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
    DateTime? UpdatedAt);

/// <summary>
/// Applications list query. <see cref="Search"/> matches the name or namespace (case-insensitive). <see cref="SortBy"/> is a
/// field of the response (<c>name</c> default, <c>namespace</c>, <c>createdAt</c>, <c>lastAppliedAt</c>, …).
/// </summary>
public sealed record AppListRequest(int? Page, int? PageSize, Guid? ClusterId, string? Search, string? SortBy = null, bool? SortDesc = null);
