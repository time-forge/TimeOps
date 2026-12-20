namespace TimeOps.Contracts.SecretGroups;

/// <summary>Where a group's values come from. Only <see cref="Timeops"/> (stored encrypted in TimeOps) today.</summary>
public enum SecretGroupProvider
{
    Timeops,
}

/// <summary>A "where it can be used" rule: a cluster (null = any) and a namespace pattern (<c>*</c> = any run of characters, whole name).</summary>
/// <param name="EnvironmentId">Null = any environment (and applications without one).</param>
public sealed record SecretGroupScopeRequest(Guid? ClusterId, string NamespacePattern, Guid? EnvironmentId = null);

/// <param name="Name">Lowercase letters, digits and '-', starting and ending with a letter or digit (≤ 63); never changes.</param>
/// <param name="Scopes">Empty or null = usable anywhere.</param>
public sealed record CreateSecretGroupRequest(string Name, string? Description, IReadOnlyList<SecretGroupScopeRequest>? Scopes);

/// <summary>Replaces the description and the scopes (the name never changes).</summary>
/// <param name="Scopes">The new scopes; empty = usable anywhere; <b>null keeps the current scopes</b>.</param>
public sealed record UpdateSecretGroupRequest(string? Description, IReadOnlyList<SecretGroupScopeRequest>? Scopes);

public sealed record SecretGroupScopeResponse(Guid? ClusterId, string? ClusterName, string NamespacePattern, Guid? EnvironmentId = null,
    string? EnvironmentName = null);

/// <summary>An application attaching the group.</summary>
public sealed record SecretGroupUsageResponse(Guid AppId, string AppName, string Namespace, string? ClusterName);

/// <param name="IsDefault">The workspace's default group (id = workspace id): cannot be deleted.</param>
/// <param name="Scopes">Empty = usable anywhere.</param>
public sealed record SecretGroupResponse(
    Guid Id,
    string Name,
    string? Description,
    SecretGroupProvider Provider,
    bool IsDefault,
    IReadOnlyList<SecretGroupScopeResponse> Scopes,
    int SecretCount,
    int VariableCount,
    IReadOnlyList<SecretGroupUsageResponse> UsedBy,
    DateTime CreatedAt,
    string CreatedBy,
    DateTime? UpdatedAt,
    string? UpdatedBy);
