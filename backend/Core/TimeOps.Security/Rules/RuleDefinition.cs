namespace TimeOps.Security.Rules;

public enum RuleKind
{
    /// <summary>Counts matching requests per client (<see cref="RuleDefinition.RateLimit"/>).</summary>
    RateLimit,

    /// <summary>Decides at once, without counting: a matching request is refused (or only logged).</summary>
    Custom,
}

public enum RuleAction
{
    /// <summary>The request is refused.</summary>
    Block,

    /// <summary>The request passes; what would have been refused is only logged (to try a rule).</summary>
    Log,
}

public enum RuleField
{
    Path,
    Method,
    ClientIp,
}

public enum RuleOperator
{
    /// <summary>Equal to one of the values; an address also when it is inside one of the networks.</summary>
    In,

    /// <summary>The opposite of <see cref="In"/>.</summary>
    NotIn,

    /// <summary>Paths only: the value itself or anything below it, on a segment boundary.</summary>
    StartsWith,

    /// <summary>Paths only: the opposite of <see cref="StartsWith"/>.</summary>
    NotStartsWith,

    /// <summary>
    /// Paths only: <c>*</c> stands for one whole segment (<c>/workspaces/*/builds</c>); at the end for the path before it and
    /// anything below (<c>/api/*</c> is <see cref="StartsWith"/> <c>/api</c>).
    /// </summary>
    Wildcard,
}

public sealed record RuleCondition(RuleField Field, RuleOperator Operator, IReadOnlyList<string> Values);

/// <summary>At most <paramref name="PermitLimit"/> requests per client in each <paramref name="Window"/>.</summary>
public sealed record RateLimit(int PermitLimit, TimeSpan Window);

/// <summary>
/// One rule. It matches when all conditions of any group match (<paramref name="Conditions"/>: groups are "or", the
/// conditions inside a group "and").
/// </summary>
/// <param name="RateLimit">Set exactly when <paramref name="Kind"/> is <see cref="RuleKind.RateLimit"/>.</param>
public sealed record RuleDefinition(
    Guid Id,
    string Name,
    RuleKind Kind,
    RuleAction Action,
    IReadOnlyList<IReadOnlyList<RuleCondition>> Conditions,
    RateLimit? RateLimit);
