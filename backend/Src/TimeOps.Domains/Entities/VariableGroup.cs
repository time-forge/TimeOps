using System.Text.RegularExpressions;
using TimeOps.Domains.Share;
using TimeOps.EfCore.Extensions.Entities;

namespace TimeOps.Domains.Entities;

/// <summary>Where a group's values live. Only <see cref="Timeops"/> today; external stores (Azure Key Vault…) come later.</summary>
public enum SecretProvider
{
    /// <summary>Values stored in TimeOps (<c>workspace_secrets</c>, <c>ISecretProtector</c> ciphertext).</summary>
    Timeops,
}

/// <summary>
/// A named set of workspace secrets (<c>production</c>, <c>shared</c>). Applications attach groups in order and
/// <c>${{ secrets.NAME }}</c> resolves from them (last group wins), so the same name can hold another value per group.
/// <see cref="Scopes"/> limit where the group may be used; none = anywhere. Every workspace has a default group whose
/// id is the workspace id. The name never changes (manifests reference it).
/// </summary>
public sealed partial class VariableGroup : AggregateRoot
{
    public const int NameMaxLength = 63;
    public const int DescriptionMaxLength = 500;
    public const int MaxScopes = 50;
    public const string DefaultName = "default";

    /// <summary>Lowercase letters, digits and hyphens; starts and ends with a letter or digit.</summary>
    public const string NamePattern = "^[a-z0-9](?:[a-z0-9-]*[a-z0-9])?$";

    private readonly List<VariableGroupScope> _scopes = [];

    public VariableGroup(Guid workspaceId, string name, string? description, IEnumerable<(Guid? ClusterId, string NamespacePattern, Guid? EnvironmentId)> scopes,
        string createdBy, DateTime now)
        : base(createdBy, now)
    {
        Init(workspaceId, name, description);
        ReplaceScopes(scopes);
    }

    private VariableGroup(Guid id, Guid workspaceId, string createdBy, DateTime now)
        : base(id, createdBy, now)
    {
        Init(workspaceId, DefaultName, null);
    }

    private VariableGroup()
    {
    }

    /// <summary>The workspace's default group: its id is the workspace id.</summary>
    public static VariableGroup CreateDefault(Guid workspaceId, string createdBy, DateTime now) => new(workspaceId, workspaceId, createdBy, now);

    public Guid WorkspaceId { get; private set; }

    public string Name { get; private set; } = null!;

    public string? Description { get; private set; }

    public SecretProvider Provider { get; private set; }

    public IReadOnlyList<VariableGroupScope> Scopes => _scopes;

    public bool IsDefault => Id == WorkspaceId;

    public static bool IsValidName(string? name) =>
        !string.IsNullOrEmpty(name) && name.Length <= NameMaxLength && NameRegex().IsMatch(name);

    /// <summary>New description and scopes (the scopes are replaced as a whole).</summary>
    public void Update(string? description, IEnumerable<(Guid? ClusterId, string NamespacePattern, Guid? EnvironmentId)> scopes, string actor, DateTime now)
    {
        Description = Description_(description);
        ReplaceScopes(scopes);
        SetUpdatedBy(actor, now);
    }

    /// <summary>
    /// True when an application in <paramref name="namespace"/> of <paramref name="clusterId"/>, labelled
    /// <paramref name="environmentId"/> (null = none), may use the group.
    /// </summary>
    public bool Allows(Guid clusterId, string @namespace, Guid? environmentId) =>
        _scopes.Count == 0 || _scopes.Any(s => s.Matches(clusterId, @namespace, environmentId));

    /// <summary>Same rule for scopes not stored yet (checking a change before it is made).</summary>
    public static bool ScopesAllow(IReadOnlyCollection<(Guid? ClusterId, string NamespacePattern, Guid? EnvironmentId)> scopes, Guid clusterId, string @namespace,
        Guid? environmentId) =>
        scopes.Count == 0 || scopes.Any(s => (s.ClusterId is null || s.ClusterId == clusterId) && NamespacePatterns.Matches(s.NamespacePattern, @namespace)
                                             && (s.EnvironmentId is null || s.EnvironmentId == environmentId));

    private void ReplaceScopes(IEnumerable<(Guid? ClusterId, string NamespacePattern, Guid? EnvironmentId)> scopes)
    {
        var list = scopes.ToList();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(list.Count, MaxScopes, nameof(scopes));
        _scopes.Clear();
        foreach (var (clusterId, pattern, environmentId) in list) _scopes.Add(new VariableGroupScope(WorkspaceId, Id, clusterId, pattern, environmentId));
    }

    private void Init(Guid workspaceId, string name, string? description)
    {
        if (workspaceId == Guid.Empty) throw new ArgumentException("Workspace id is required.", nameof(workspaceId));
        if (!IsValidName(name)) throw new ArgumentException($"Invalid variable group name '{name}'.", nameof(name));
        WorkspaceId = workspaceId;
        Name = name;
        Description = Description_(description);
        Provider = SecretProvider.Timeops;
    }

    private static string? Description_(string? description)
    {
        if (string.IsNullOrWhiteSpace(description)) return null;
        var trimmed = description.Trim();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmed.Length, DescriptionMaxLength, nameof(description));
        return trimmed;
    }

    [GeneratedRegex(NamePattern)]
    private static partial Regex NameRegex();
}

/// <summary>One "where it can be used" rule of a <see cref="VariableGroup"/>: a cluster (or any) and a namespace pattern.</summary>
public sealed class VariableGroupScope : Entity<Guid>
{
    public const int NamespacePatternMaxLength = 63;

    internal VariableGroupScope(Guid workspaceId, Guid groupId, Guid? clusterId, string namespacePattern, Guid? environmentId)
        : base(Guid.CreateVersion7())
    {
        if (clusterId == Guid.Empty) throw new ArgumentException("Use null for any cluster.", nameof(clusterId));
        if (environmentId == Guid.Empty) throw new ArgumentException("Use null for any environment.", nameof(environmentId));
        EnvironmentId = environmentId;
        if (!NamespacePatterns.IsValid(namespacePattern))
            throw new ArgumentException($"Invalid namespace pattern '{namespacePattern}'.", nameof(namespacePattern));
        WorkspaceId = workspaceId;
        GroupId = groupId;
        ClusterId = clusterId;
        NamespacePattern = namespacePattern;
    }

    private VariableGroupScope()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid GroupId { get; private set; }

    /// <summary>Null = any cluster of the workspace.</summary>
    public Guid? ClusterId { get; private set; }

    public string NamespacePattern { get; private set; } = null!;

    /// <summary>Null = any environment (and applications without one).</summary>
    public Guid? EnvironmentId { get; private set; }

    public bool Matches(Guid clusterId, string @namespace, Guid? environmentId) =>
        (ClusterId is null || ClusterId == clusterId) && NamespacePatterns.Matches(NamespacePattern, @namespace)
        && (EnvironmentId is null || EnvironmentId == environmentId);
}

/// <summary>
/// Namespace patterns of variable group scopes: a namespace name (lowercase letters, digits, <c>-</c>) where <c>*</c>
/// stands for any run of characters, matched against the whole name (<c>*-prd</c>, <c>team-*</c>, <c>*</c>).
/// </summary>
public static partial class NamespacePatterns
{
    public const string Any = "*";
    private const char Wildcard = '*';

    public static bool IsValid(string? pattern) =>
        !string.IsNullOrEmpty(pattern) && pattern.Length <= VariableGroupScope.NamespacePatternMaxLength && PatternRegex().IsMatch(pattern);

    public static bool Matches(string pattern, string @namespace)
    {
        var parts = pattern.Split(Wildcard);
        if (parts.Length == 1) return string.Equals(pattern, @namespace, StringComparison.Ordinal);
        if (!@namespace.StartsWith(parts[0], StringComparison.Ordinal)) return false;
        var position = parts[0].Length;
        for (var i = 1; i < parts.Length - 1; i++)
        {
            var found = @namespace.IndexOf(parts[i], position, StringComparison.Ordinal);
            if (found < 0) return false;
            position = found + parts[i].Length;
        }
        var last = parts[^1];
        return @namespace.Length - position >= last.Length && @namespace.EndsWith(last, StringComparison.Ordinal);
    }

    [GeneratedRegex("^[a-z0-9*](?:[a-z0-9*-]*[a-z0-9*])?$")]
    private static partial Regex PatternRegex();
}
