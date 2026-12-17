using TimeOps.Domains.Share;

namespace TimeOps.Domains.Entities;

/// <summary>What a security rule does with the requests it matches (stored as snake_case).</summary>
public enum SecurityRuleKind
{
    /// <summary>Limits them per client.</summary>
    RateLimit,

    /// <summary>Refuses them at once: allow- and blocklists.</summary>
    Custom,
}

public enum SecurityRuleAction
{
    Block,

    /// <summary>Nobody is refused; what would have been is logged.</summary>
    Log,
}

/// <summary>
/// A rule for the requests to TimeOps itself, installation-wide (spec 2026-12-17-security-rules-design). A system rule
/// (<see cref="SystemKey"/> set) is brought by TimeOps: its conditions come from the catalog in code and it is never
/// deleted, only changed or switched off.
/// </summary>
public sealed class SecurityRule : AggregateRoot
{
    public const int NameMaxLength = 100;
    public const int SystemKeyMaxLength = 50;
    public const int ConditionsMaxLength = 8000;

    /// <summary>Of each kind: every request is checked against all of them. System rules do not count.</summary>
    public const int MaxUserRules = 50;

    /// <summary>System rules come first in the list; user rules start after it.</summary>
    public const int SystemPosition = 0;

    /// <summary>A rule someone creates.</summary>
    /// <param name="conditions">JSON: groups of conditions.</param>
    public SecurityRule(string name, SecurityRuleKind kind, SecurityRuleAction action, bool enabled, int position, string conditions,
        int? permitLimit, int? windowSeconds, string? createdBy, DateTime now)
        : base(createdBy, now)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(position, SystemPosition);
        Kind = kind;
        Position = position;
        SetConditions(conditions);
        Apply(name, action, enabled, permitLimit, windowSeconds);
    }

    private SecurityRule(string systemKey, string name, SecurityRuleKind kind, SecurityRuleAction action, int? permitLimit,
        int? windowSeconds, DateTime now)
        : base(SystemActor, now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(systemKey);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(systemKey.Length, SystemKeyMaxLength, nameof(systemKey));
        SystemKey = systemKey;
        Kind = kind;
        Position = SystemPosition;
        Apply(name, action, enabled: true, permitLimit, windowSeconds);
    }

    private SecurityRule()
    {
    }

    public string Name { get; private set; } = null!;

    /// <summary>Unique: names differ by more than upper and lower case.</summary>
    public string NormalizedName { get; private set; } = null!;

    /// <summary>Which rule of the system catalog this is; null = a rule someone created. Set only by TimeOps.</summary>
    public string? SystemKey { get; private set; }

    public SecurityRuleKind Kind { get; private set; }

    public SecurityRuleAction Action { get; private set; }

    /// <summary>Order in the list.</summary>
    public int Position { get; private set; }

    public bool Enabled { get; private set; }

    /// <summary>JSON: groups of conditions. Null exactly for a system rule (the catalog has them).</summary>
    public string? Conditions { get; private set; }

    /// <summary>Set, like <see cref="WindowSeconds"/>, exactly when <see cref="Kind"/> is a rate limit.</summary>
    public int? PermitLimit { get; private set; }

    public int? WindowSeconds { get; private set; }

    /// <summary>Concurrency token, new on every save: a save based on an older read is refused.</summary>
    public Guid ChangeToken { get; private set; }

    public bool IsSystem => SystemKey is not null;

    public static SecurityRule CreateSystem(string systemKey, string name, SecurityRuleKind kind, SecurityRuleAction action,
        int? permitLimit, int? windowSeconds, DateTime now) =>
        new(systemKey, name, kind, action, permitLimit, windowSeconds, now);

    public static string Normalize(string name) => name.Trim().Normalize().ToUpperInvariant();

    /// <param name="conditions">Null keeps them; a system rule accepts nothing else.</param>
    public void Update(string name, SecurityRuleAction action, bool enabled, string? conditions, int? permitLimit, int? windowSeconds,
        string? actor, DateTime now)
    {
        if (conditions is not null)
        {
            if (IsSystem) throw new InvalidOperationException("The conditions of a system rule cannot change.");
            SetConditions(conditions);
        }
        Apply(name, action, enabled, permitLimit, windowSeconds);
        SetUpdatedBy(actor ?? SystemActor, now);
    }

    public void Disable(string? actor, DateTime now)
    {
        Enabled = false;
        ChangeToken = Guid.NewGuid();
        SetUpdatedBy(actor ?? SystemActor, now);
    }

    private void SetConditions(string conditions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(conditions);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(conditions.Length, ConditionsMaxLength, nameof(conditions));
        Conditions = conditions;
    }

    private void Apply(string name, SecurityRuleAction action, bool enabled, int? permitLimit, int? windowSeconds)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var trimmed = name.Trim();
        ArgumentOutOfRangeException.ThrowIfGreaterThan(trimmed.Length, NameMaxLength, nameof(name));
        if ((Kind == SecurityRuleKind.RateLimit) != (permitLimit is > 0 && windowSeconds is > 0))
            throw new ArgumentException("A rate limit rule needs its numbers, another kind has none.", nameof(permitLimit));
        Name = trimmed;
        NormalizedName = Normalize(trimmed);
        Action = action;
        Enabled = enabled;
        PermitLimit = permitLimit;
        WindowSeconds = windowSeconds;
        ChangeToken = Guid.NewGuid();
    }
}
