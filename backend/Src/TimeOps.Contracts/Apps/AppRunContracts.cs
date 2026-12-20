using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;

namespace TimeOps.Contracts.Apps;

public enum AppRunMode
{
    /// <summary>Render + server-side dry run: shows what would change, changes nothing.</summary>
    Plan,
    Apply,
    Uninstall,
}

/// <summary>What happens (plan) or happened to one object.</summary>
public enum AppObjectAction
{
    Create,
    Update,
    Unchanged,
    Conflict,
    Prune,
    Kept,
    Delete,
}

/// <param name="FromRunId">Run again with that run's snapshot (source, version, values) instead of the application's current one.</param>
/// <param name="ConfirmEnvironment">The environment's name (ignoring case), required for apply / uninstall in a protected environment.</param>
public sealed record StartAppRunRequest(AppRunMode Mode, Guid? FromRunId = null, string? ConfirmEnvironment = null);

public sealed record AppRunResponse(
    Guid Id,
    Guid AppId,
    Guid ClusterId,
    string AppName,
    string Namespace,
    AppRunMode Mode,
    RunStatus Status,
    AppSourceType SourceType,
    string? Chart,
    string? Version,
    int? Revision,
    int CountCreated,
    int CountUpdated,
    int CountUnchanged,
    int CountConflict,
    int CountPruned,
    int CountFailed,
    string TriggeredBy,
    DateTime QueuedAt,
    DateTime? StartedAt,
    DateTime? FinishedAt,
    string? ErrorMessage,
    long LastSeq,
    bool LogTruncated,
    string? CommitSha = null,
    string? CommitRef = null,
    string? CommitSubject = null,
    string? SourcePath = null,
    string? SourceRevision = null);

/// <summary><see cref="Key"/> is group/kind/namespace/name; <see cref="ChangedPaths"/> are field paths, never values.</summary>
public sealed record AppRunObjectResponse(string Key, string? Group, string Kind, string? Namespace, string Name, AppObjectAction Action,
    IReadOnlyList<string> ChangedPaths, string? Message);

/// <summary>What the run deployed (its own copy of the application's source).</summary>
/// <param name="SourceUnreadable">The stored YAML / values do not decrypt (encryption keys changed): both are null.</param>
/// <param name="ManagedSecretName">The Secret TimeOps rendered from <paramref name="ManagedSecretKeys"/> (workspace secret names); null = none.</param>
public sealed record AppRunSnapshotResponse(AppSourceType SourceType, string? RepoUrl, string? Chart, string? Version, string? ValuesYaml, string? Yaml,
    bool SourceUnreadable, string? ManagedSecretName, IReadOnlyList<string> ManagedSecretKeys);

/// <summary>Steps use the provisioning step shape (status "running" | "ok" | "changed" | "failed" | "skipped").</summary>
/// <param name="Warnings">E.g. a workspace secret landed outside a Secret (names only, never values).</param>
/// <param name="SecretVersions">Workspace secret name → version the run resolved; empty when it used none.</param>
/// <param name="VariableGroups">Workspace secret name → name of the group it came from (empty for a deleted group).</param>
/// <param name="Variables">The workspace variables the run resolved, by name, with their values (not secret).</param>
public sealed record AppRunDetailResponse(AppRunResponse Run, IReadOnlyList<RunStepResponse> Steps, IReadOnlyList<AppRunObjectResponse> Objects,
    bool ObjectsTruncated, AppRunSnapshotResponse Snapshot, IReadOnlyList<string> Warnings, IReadOnlyDictionary<string, int> SecretVersions,
    IReadOnlyDictionary<string, string> VariableGroups, IReadOnlyList<TimeOps.Contracts.Variables.AppliedVariableResponse> Variables);

/// <summary>
/// Application runs list (newest first). <see cref="Status"/> / <see cref="Mode"/> are names as the API writes them
/// (<c>failed</c>, <c>apply</c>; case-insensitive). <see cref="Search"/> matches the application name or namespace.
/// </summary>
public sealed record AppRunListRequest(int? Page, int? PageSize, Guid? AppId, string? Status, string? Mode, string? Search,
    string? SortBy = null, bool? SortDesc = null)
{
    public RunStatus? ParsedStatus => Paging.ParseName<RunStatus>(Status);

    public AppRunMode? ParsedMode => Paging.ParseName<AppRunMode>(Mode);
}
