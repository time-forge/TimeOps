using TimeOps.Domains.Share;
using TimeOps.EfCore.Extensions.Entities;

namespace TimeOps.Domains.Entities;

/// <summary>
/// Badge colour of an environment: a theme tone (follows light / dark, the default) or a colour the user picked as
/// <c>#rrggbb</c>. Stored as the text itself.
/// </summary>
public static partial class EnvironmentColors
{
    public const string Muted = "muted";
    public const string Info = "info";
    public const string Success = "success";
    public const string Warning = "warning";
    public const string Danger = "danger";
    public const string Default = Muted;

    public static readonly IReadOnlyList<string> Tones = [Muted, Info, Success, Warning, Danger];

    public static bool IsValid(string? color) => color is not null && (Tones.Contains(color) || HexRegex().IsMatch(color));

    /// <summary>Null or blank → the default tone; a hex colour in lower case (one spelling per colour).</summary>
    public static string Normalize(string? color) =>
        string.IsNullOrWhiteSpace(color) ? Default : color.Trim().ToLowerInvariant();

    [System.Text.RegularExpressions.GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial System.Text.RegularExpressions.Regex HexRegex();
}

/// <summary>What an <see cref="EnvironmentRule"/> does for a matching place (cluster + namespace).</summary>
public enum EnvironmentRuleMode
{
    /// <summary>The application form pre-fills this environment.</summary>
    Default,

    /// <summary>Only this environment (or another <c>only</c> environment matching too) may be used there.</summary>
    Only,
}

/// <summary>What kind of place an <see cref="EnvironmentRule"/> is about.</summary>
public enum EnvironmentRuleTarget
{
    /// <summary>A cluster (null = any) and a namespace pattern: Kubernetes applications.</summary>
    Cluster,

    /// <summary>A Docker host (null = any): Docker applications. No namespace (stored <c>*</c>).</summary>
    DockerHost,
}

/// <summary>One rule as given to <see cref="AppEnvironment"/> (create / update).</summary>
public readonly record struct EnvironmentRuleSpec(
    EnvironmentRuleTarget Target, Guid? ClusterId, Guid? DockerHostId, string NamespacePattern, EnvironmentRuleMode Mode);

/// <summary>
/// A stage of a workspace (<c>dev</c>, <c>staging</c>, <c>prod</c>, any name the user picks) that applications are
/// labelled with. Ordered (the promotion path), optionally protected (apply / uninstall need the name typed), with
/// <see cref="Rules"/> about where it applies. C# name avoids <see cref="System.Environment"/>; tables and API say
/// <c>environments</c>.
/// </summary>
public sealed class AppEnvironment : AggregateRoot
{
    public const int NameMaxLength = 100;
    public const int DescriptionMaxLength = 500;
    public const int ColorMaxLength = 20;
    public const int MaxRules = 50;
    public const int MaxPerWorkspace = 50;

    private readonly List<EnvironmentRule> _rules = [];

    public AppEnvironment(Guid workspaceId, string name, string? description, string? color, bool isProtected, int sortOrder,
        IEnumerable<EnvironmentRuleSpec> rules, string createdBy, DateTime now)
        : base(createdBy, now)
    {
        if (workspaceId == Guid.Empty) throw new ArgumentException("Workspace id is required.", nameof(workspaceId));
        WorkspaceId = workspaceId;
        SetDetails(name, description, color, isProtected);
        SortOrder = sortOrder;
        ReplaceRules(rules);
    }

    private AppEnvironment()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public string Name { get; private set; } = null!;

    /// <summary><see cref="Normalize"/>d name: unique per workspace, so <c>Dev </c> and <c>dev</c> collide.</summary>
    public string NormalizedName { get; private set; } = null!;

    public string? Description { get; private set; }

    /// <summary>A tone of <see cref="EnvironmentColors.Tones"/> or <c>#rrggbb</c>.</summary>
    public string Color { get; private set; } = EnvironmentColors.Default;

    /// <summary>Apply and uninstall runs of its applications need the name typed to confirm.</summary>
    public bool Protected { get; private set; }

    /// <summary>Position in the promotion path and the list (0 first).</summary>
    public int SortOrder { get; private set; }

    public IReadOnlyList<EnvironmentRule> Rules => _rules;

    /// <summary>Trimmed, lower case (invariant): the uniqueness key.</summary>
    public static string Normalize(string name) => name.Trim().ToLowerInvariant();

    /// <summary>New details; <paramref name="rules"/> null keeps the rules, otherwise they are replaced as a whole.</summary>
    public void Update(string name, string? description, string? color, bool isProtected,
        IEnumerable<EnvironmentRuleSpec>? rules, string actor, DateTime now)
    {
        SetDetails(name, description, color, isProtected);
        if (rules is not null) ReplaceRules(rules);
        SetUpdatedBy(actor, now);
    }

    public void MoveTo(int sortOrder)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sortOrder);
        SortOrder = sortOrder;
    }

    /// <summary>The confirmation of a protected environment: the name, ignoring case and surrounding spaces.</summary>
    public bool NameMatches(string? typed) => typed is not null && Normalize(typed) == NormalizedName;

    private void SetDetails(string name, string? description, string? color, bool isProtected)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed)) throw new ArgumentException("A name is required.", nameof(name));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmed.Length, NameMaxLength, nameof(name));
        var cleanDescription = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (cleanDescription?.Length > DescriptionMaxLength) throw new ArgumentOutOfRangeException(nameof(description));
        Name = trimmed;
        NormalizedName = Normalize(trimmed);
        Description = cleanDescription;
        var cleanColor = EnvironmentColors.Normalize(color);
        if (!EnvironmentColors.IsValid(cleanColor)) throw new ArgumentException($"Invalid colour '{color}'.", nameof(color));
        Color = cleanColor;
        Protected = isProtected;
    }

    private void ReplaceRules(IEnumerable<EnvironmentRuleSpec> rules)
    {
        var list = rules.ToList();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(list.Count, MaxRules, nameof(rules));
        _rules.Clear();
        foreach (var rule in list) _rules.Add(new EnvironmentRule(WorkspaceId, Id, rule));
    }
}

/// <summary>
/// Where an environment applies: a cluster (null = any) and a namespace pattern (<see cref="NamespacePatterns"/>), or a
/// Docker host (null = any), by <see cref="Target"/>. A rule never matches a place of the other target.
/// </summary>
public sealed class EnvironmentRule : Entity<Guid>
{
    public const int ModeMaxLength = 20;
    public const int TargetMaxLength = 20;

    internal EnvironmentRule(Guid workspaceId, Guid environmentId, EnvironmentRuleSpec spec)
        : base(Guid.CreateVersion7())
    {
        if (spec.ClusterId == Guid.Empty) throw new ArgumentException("Use null for any cluster.", nameof(spec));
        if (spec.DockerHostId == Guid.Empty) throw new ArgumentException("Use null for any Docker host.", nameof(spec));
        var pattern = spec.NamespacePattern;
        if (spec.Target == EnvironmentRuleTarget.DockerHost)
        {
            if (spec.ClusterId is not null) throw new ArgumentException("A Docker host rule names no cluster.", nameof(spec));
            // A Docker host has no namespaces.
            pattern = NamespacePatterns.Any;
        }
        else if (spec.DockerHostId is not null) throw new ArgumentException("A cluster rule names no Docker host.", nameof(spec));
        if (!NamespacePatterns.IsValid(pattern))
            throw new ArgumentException($"Invalid namespace pattern '{pattern}'.", nameof(spec));
        WorkspaceId = workspaceId;
        EnvironmentId = environmentId;
        Target = spec.Target;
        ClusterId = spec.ClusterId;
        DockerHostId = spec.DockerHostId;
        NamespacePattern = pattern;
        Mode = spec.Mode;
    }

    private EnvironmentRule()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid EnvironmentId { get; private set; }

    public EnvironmentRuleTarget Target { get; private set; }

    /// <summary><see cref="EnvironmentRuleTarget.Cluster"/> rules: null = any cluster of the workspace.</summary>
    public Guid? ClusterId { get; private set; }

    /// <summary><see cref="EnvironmentRuleTarget.DockerHost"/> rules: null = any Docker host of the workspace.</summary>
    public Guid? DockerHostId { get; private set; }

    /// <summary><see cref="EnvironmentRuleTarget.DockerHost"/> rules: always <c>*</c>.</summary>
    public string NamespacePattern { get; private set; } = null!;

    public EnvironmentRuleMode Mode { get; private set; }

    public bool Matches(Guid clusterId, string @namespace) =>
        Target == EnvironmentRuleTarget.Cluster && (ClusterId is null || ClusterId == clusterId)
        && NamespacePatterns.Matches(NamespacePattern, @namespace);

    public bool MatchesDockerHost(Guid dockerHostId) =>
        Target == EnvironmentRuleTarget.DockerHost && (DockerHostId is null || DockerHostId == dockerHostId);

    /// <summary>
    /// How specific the rule is, to pick one default among several: an exact namespace beats any pattern, then the
    /// longer literal part wins, then a rule naming a cluster (or Docker host) beats "any".
    /// </summary>
    public int Specificity
    {
        get
        {
            var literal = NamespacePattern.Contains('*') ? NamespacePattern.Replace("*", "", StringComparison.Ordinal).Length : 10_000;
            return literal * 2 + (ClusterId is null && DockerHostId is null ? 0 : 1);
        }
    }
}
