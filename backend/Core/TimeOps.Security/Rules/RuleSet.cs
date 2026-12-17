namespace TimeOps.Security.Rules;

/// <summary>The rules that apply now, prepared for matching. What a <see cref="Snapshot{T}"/> holds.</summary>
public sealed class RuleSet
{
    public static readonly RuleSet Empty = new([], []);

    private RuleSet(IReadOnlyList<RuleMatcher> custom, IReadOnlyList<RuleMatcher> rateLimits)
    {
        Custom = custom;
        RateLimits = rateLimits;
    }

    /// <summary>Decided before <see cref="RateLimits"/>. In the order of the source.</summary>
    public IReadOnlyList<RuleMatcher> Custom { get; }

    /// <summary>In the order of the source.</summary>
    public IReadOnlyList<RuleMatcher> RateLimits { get; }

    /// <param name="onInvalid">Called for each rule that is left out because it is invalid; the others still apply.</param>
    public static RuleSet Create(IEnumerable<RuleDefinition> rules, Action<RuleDefinition, IReadOnlyList<RuleProblem>> onInvalid)
    {
        var custom = new List<RuleMatcher>();
        var rateLimits = new List<RuleMatcher>();
        foreach (var rule in rules)
        {
            var problems = RuleValidator.Validate(rule);
            if (problems.Count > 0) onInvalid(rule, problems);
            else (rule.Kind == RuleKind.RateLimit ? rateLimits : custom).Add(RuleMatcher.Create(rule));
        }
        return new RuleSet(custom, rateLimits);
    }
}
