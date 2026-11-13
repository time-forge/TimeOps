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
        IEnumerable<(Guid? ClusterId, string NamespacePattern, EnvironmentRuleMode Mode)> rules, string createdBy, DateTime now)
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
        IEnumerable<(Guid? ClusterId, string NamespacePattern, EnvironmentRuleMode Mode)>? rules, string actor, DateTime now)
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

    private void ReplaceRules(IEnumerable<(Guid? ClusterId, string NamespacePattern, EnvironmentRuleMode Mode)> rules)
    {
        var list = rules.ToList();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(list.Count, MaxRules, nameof(rules));
        _rules.Clear();
        foreach (var (clusterId, pattern, mode) in list) _rules.Add(new EnvironmentRule(WorkspaceId, Id, clusterId, pattern, mode));
    }
}

/// <summary>Where an environment applies: a cluster (null = any) and a namespace pattern (<see cref="NamespacePatterns"/>).</summary>
public sealed class EnvironmentRule : Entity<Guid>
{
    public const int ModeMaxLength = 20;

    internal EnvironmentRule(Guid workspaceId, Guid environmentId, Guid? clusterId, string namespacePattern, EnvironmentRuleMode mode)
        : base(Guid.CreateVersion7())
    {
        if (clusterId == Guid.Empty) throw new ArgumentException("Use null for any cluster.", nameof(clusterId));
        if (!NamespacePatterns.IsValid(namespacePattern))
            throw new ArgumentException($"Invalid namespace pattern '{namespacePattern}'.", nameof(namespacePattern));
        WorkspaceId = workspaceId;
        EnvironmentId = environmentId;
        ClusterId = clusterId;
        NamespacePattern = namespacePattern;
        Mode = mode;
    }

    private EnvironmentRule()
    {
    }

    public Guid WorkspaceId { get; private set; }

    public Guid EnvironmentId { get; private set; }

    /// <summary>Null = any cluster of the workspace.</summary>
    public Guid? ClusterId { get; private set; }

    public string NamespacePattern { get; private set; } = null!;

    public EnvironmentRuleMode Mode { get; private set; }

    public bool Matches(Guid clusterId, string @namespace) =>
        (ClusterId is null || ClusterId == clusterId) && NamespacePatterns.Matches(NamespacePattern, @namespace);

    /// <summary>
    /// How specific the rule is, to pick one default among several: an exact namespace beats any pattern, then the
    /// longer literal part wins, then a rule naming a cluster beats "any cluster".
    /// </summary>
    public int Specificity
    {
        get
        {
            var literal = NamespacePattern.Contains('*') ? NamespacePattern.Replace("*", "", StringComparison.Ordinal).Length : 10_000;
            return literal * 2 + (ClusterId is null ? 0 : 1);
        }
    }
}
