namespace TimeOps.Contracts.VariableGroups;

/// <summary>Where a group's values come from. Only <see cref="Timeops"/> (stored encrypted in TimeOps) today.</summary>
public enum VariableGroupProvider
{
    Timeops,
}

/// <summary>A "where it can be used" rule: a cluster (null = any) and a namespace pattern (<c>*</c> = any run of characters, whole name).</summary>
/// <param name="EnvironmentId">Null = any environment (and applications without one).</param>
public sealed record VariableGroupScopeRequest(Guid? ClusterId, string NamespacePattern, Guid? EnvironmentId = null);

/// <param name="Name">Lowercase letters, digits and '-', starting and ending with a letter or digit (≤ 63); never changes.</param>
/// <param name="Scopes">Empty or null = usable anywhere.</param>
public sealed record CreateVariableGroupRequest(string Name, string? Description, IReadOnlyList<VariableGroupScopeRequest>? Scopes);

/// <summary>Replaces the description and the scopes (the name never changes).</summary>
/// <param name="Scopes">The new scopes; empty = usable anywhere; <b>null keeps the current scopes</b>.</param>
public sealed record UpdateVariableGroupRequest(string? Description, IReadOnlyList<VariableGroupScopeRequest>? Scopes);

public sealed record VariableGroupScopeResponse(Guid? ClusterId, string? ClusterName, string NamespacePattern, Guid? EnvironmentId = null,
    string? EnvironmentName = null);

/// <summary>An application attaching the group.</summary>
public sealed record VariableGroupUsageResponse(Guid AppId, string AppName, string Namespace, string? ClusterName);

/// <param name="IsDefault">The workspace's default group (id = workspace id): cannot be deleted.</param>
/// <param name="Scopes">Empty = usable anywhere.</param>
public sealed record VariableGroupResponse(
    Guid Id,
    string Name,
    string? Description,
    VariableGroupProvider Provider,
    bool IsDefault,
    IReadOnlyList<VariableGroupScopeResponse> Scopes,
    int SecretCount,
    int VariableCount,
    IReadOnlyList<VariableGroupUsageResponse> UsedBy,
    DateTime CreatedAt,
    string CreatedBy,
    DateTime? UpdatedAt,
    string? UpdatedBy);
