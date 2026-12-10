namespace TimeOps.Contracts.Environments;

/// <summary><c>default</c> pre-fills the application form; <c>only</c> refuses other environments in a matching place.</summary>
public enum EnvironmentRuleMode
{
    Default,
    Only,
}

/// <summary>What kind of place a rule is about.</summary>
public enum EnvironmentRuleTarget
{
    /// <summary>A cluster (null = any) and a namespace pattern: Kubernetes applications.</summary>
    Cluster,
    /// <summary>A Docker host (null = any): Docker applications; no namespace.</summary>
    DockerHost,
}

/// <param name="ClusterId"><c>cluster</c> rules: null = any cluster. Never set on a <c>docker_host</c> rule.</param>
/// <param name="NamespacePattern">A namespace name where <c>*</c> stands for any run of characters (<c>prd-*</c>, <c>*</c>); <c>*</c> for a <c>docker_host</c> rule.</param>
/// <param name="Target">Default <c>cluster</c>.</param>
/// <param name="DockerHostId"><c>docker_host</c> rules: null = any Docker host. Never set on a <c>cluster</c> rule.</param>
public sealed record EnvironmentRuleRequest(Guid? ClusterId, string NamespacePattern, EnvironmentRuleMode Mode,
    EnvironmentRuleTarget Target = EnvironmentRuleTarget.Cluster, Guid? DockerHostId = null);

/// <param name="Name">Free text, 1–100 characters; unique in the workspace ignoring case and surrounding spaces.</param>
/// <param name="Color">A theme tone (<c>muted</c>, <c>info</c>, <c>success</c>, <c>warning</c>, <c>danger</c>) or <c>#rrggbb</c>; null = <c>muted</c>.</param>
/// <param name="Protected">Apply and uninstall of its applications need the name typed to confirm.</param>
public sealed record CreateEnvironmentRequest(string Name, string? Description, string? Color, bool Protected,
    IReadOnlyList<EnvironmentRuleRequest>? Rules);

/// <param name="Rules">The new rules; <b>null keeps the current rules</b>, empty removes them.</param>
public sealed record UpdateEnvironmentRequest(string Name, string? Description, string? Color, bool Protected,
    IReadOnlyList<EnvironmentRuleRequest>? Rules);

/// <param name="Ids">Every environment of the workspace exactly once, in the new order.</param>
public sealed record ReorderEnvironmentsRequest(IReadOnlyList<Guid> Ids);

public sealed record EnvironmentRuleResponse(Guid? ClusterId, string? ClusterName, string NamespacePattern, EnvironmentRuleMode Mode,
    EnvironmentRuleTarget Target, Guid? DockerHostId, string? DockerHostName);

/// <param name="ApplicationCount">Kubernetes applications labelled with it.</param>
/// <param name="Violations">Its applications (both runtimes) placed where an <c>only</c> rule (of any environment) refuses it: saved before the rule.</param>
/// <param name="DockerApplicationCount">Docker applications labelled with it.</param>
public sealed record EnvironmentResponse(
    Guid Id,
    string Name,
    string? Description,
    string Color,
    bool Protected,
    int SortOrder,
    IReadOnlyList<EnvironmentRuleResponse> Rules,
    int ApplicationCount,
    int Violations,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    int DockerApplicationCount);

/// <param name="DefaultEnvironmentId">What the application form pre-fills for this place (most specific <c>default</c> rule).</param>
/// <param name="AllowedEnvironmentIds">Empty = any environment (or none); otherwise only these (<c>only</c> rules).</param>
public sealed record EnvironmentMatchResponse(Guid? DefaultEnvironmentId, IReadOnlyList<Guid> AllowedEnvironmentIds);
