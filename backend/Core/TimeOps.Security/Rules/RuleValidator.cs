using TimeOps.Security.Network;
using TimeOps.Security.Input;

namespace TimeOps.Security.Rules;

/// <summary>A problem of a rule, for the person writing it.</summary>
/// <param name="Field">The part of the rule, e.g. <c>conditions[0][1].values[2]</c>.</param>
public sealed record RuleProblem(string Field, string Message);

/// <summary>
/// Checks a rule before it is saved. A value that could never match (a path without <c>/</c>, a <c>*</c> outside the wildcard operator) is a problem too:
/// the rule would look active and protect nothing. Rules may come from JSON, so nulls are problems as well, never a crash.
/// </summary>
public static class RuleValidator
{
    private const string NameField = "name";
    private const string KindField = "kind";
    private const string ActionField = "action";
    private const string ConditionsField = "conditions";
    private const string RateLimitField = "rateLimit";
    private const string PermitLimitField = RateLimitField + ".permitLimit";
    private const string WindowField = RateLimitField + ".window";

    private static readonly HashSet<string> Methods = new(StringComparer.OrdinalIgnoreCase)
        { "GET", "HEAD", "POST", "PUT", "PATCH", "DELETE", "OPTIONS", "CONNECT", "TRACE" };

    /// <summary>Query, fragment, escapes (paths are compared decoded).</summary>
    private static readonly char[] NotInPaths = ['?', '#', '%', '\\'];

    public static IReadOnlyList<RuleProblem> Validate(RuleDefinition rule)
    {
        var problems = new List<RuleProblem>();

        if (string.IsNullOrWhiteSpace(rule.Name)) problems.Add(new(NameField, "Enter a name."));
        else if (rule.Name.Length > RuleLimits.NameMaxLength)
            problems.Add(new(NameField, $"At most {RuleLimits.NameMaxLength} characters."));
        // The name is logged (a line break would forge a line) and shown in the rules list and the audit (it must read as what it is).
        else if (!DisplayTextValidator.IsSafeName(rule.Name))
            problems.Add(new(NameField, "No line breaks, control, invisible or text-direction characters."));
        if (!Enum.IsDefined(rule.Kind)) problems.Add(new(KindField, "Unknown kind of rule."));
        if (!Enum.IsDefined(rule.Action)) problems.Add(new(ActionField, "Unknown action."));

        ValidateGroups(rule.Conditions, problems);
        if (rule.Kind == RuleKind.RateLimit) ValidateRateLimit(rule.RateLimit, problems);
        else if (rule.RateLimit is not null) problems.Add(new(RateLimitField, "Only a rate limit rule has a number of requests."));
        return problems;
    }

    private static void ValidateGroups(IReadOnlyList<IReadOnlyList<RuleCondition>?>? groups, List<RuleProblem> problems)
    {
        if (groups is null || groups.Count is 0 or > RuleLimits.MaxGroups)
        {
            problems.Add(new(ConditionsField, $"1 to {RuleLimits.MaxGroups} groups of conditions."));
            return;
        }

        for (var g = 0; g < groups.Count; g++)
        {
            var field = $"{ConditionsField}[{g}]";
            if (groups[g] is not { } group || group.Count is 0 or > RuleLimits.MaxConditionsPerGroup)
            {
                problems.Add(new(field, $"1 to {RuleLimits.MaxConditionsPerGroup} conditions."));
                continue;
            }
            for (var c = 0; c < group.Count; c++) ValidateCondition(group[c], $"{field}[{c}]", problems);
        }
    }

    private static void ValidateCondition(RuleCondition? condition, string field, List<RuleProblem> problems)
    {
        if (condition is null)
        {
            problems.Add(new(field, "Enter a condition."));
            return;
        }
        if (!Enum.IsDefined(condition.Field))
        {
            problems.Add(new($"{field}.field", "Unknown field."));
            return;
        }
        if (!Enum.IsDefined(condition.Operator) || (IsForPathsOnly(condition.Operator) && condition.Field != RuleField.Path))
        {
            problems.Add(new($"{field}.operator", "This field does not have this operator."));
            return;
        }
        if (condition.Values is null || condition.Values.Count is 0 or > RuleLimits.MaxValuesPerCondition)
        {
            problems.Add(new($"{field}.values", $"1 to {RuleLimits.MaxValuesPerCondition} values."));
            return;
        }

        for (var v = 0; v < condition.Values.Count; v++)
            if (ValueProblem(condition, condition.Values[v]) is { } message)
                problems.Add(new($"{field}.values[{v}]", message));
    }

    private static bool IsForPathsOnly(RuleOperator op) =>
        op is RuleOperator.StartsWith or RuleOperator.NotStartsWith or RuleOperator.Wildcard;

    private static string? ValueProblem(RuleCondition condition, string? value)
    {
        if (value is null) return "Enter a value.";
        if (value.Length > RuleLimits.ValueMaxLength) return $"At most {RuleLimits.ValueMaxLength} characters.";
        return condition.Field switch
        {
            RuleField.Path => PathProblem(value, condition.Operator),
            RuleField.Method => Methods.Contains(value) ? null : "An HTTP method such as POST.",
            RuleField.ClientIp => ClientAddress.TryParseNetwork(value, out _) ? null
                : "An address such as 203.0.113.7 or a network such as 10.0.0.0/8.",
            _ => throw new InvalidOperationException($"No value check for field {condition.Field}."),
        };
    }

    private static string? PathProblem(string value, RuleOperator op)
    {
        if (!IsPath(value)) return "A path such as /api/v1/auth/tokens, without a query or escapes.";
        if (op == RuleOperator.NotStartsWith && value.Length == 1) return "Every path starts with /, so nothing would match.";
        if (!value.Contains(RuleMatcher.AnySegment)) return null;
        if (op != RuleOperator.Wildcard) return $"Only the wildcard operator reads {RuleMatcher.AnySegment}.";
        return value.Split('/').All(segment => segment == RuleMatcher.AnySegment || !segment.Contains(RuleMatcher.AnySegment))
            ? null
            : $"{RuleMatcher.AnySegment} stands for a whole segment, such as /api/v1/workspaces/*/builds or /api/*.";
    }

    /// <summary>Servers remove <c>.</c> and <c>..</c> before the rules see a path, and no route has an empty segment.</summary>
    private static bool IsPath(string value)
    {
        if (!value.StartsWith('/') || value.IndexOfAny(NotInPaths) >= 0 || value.Any(char.IsControl)) return false;
        if (value.Length == 1) return true;
        var segments = value[1..].Split('/');
        if (segments[^1].Length == 0) segments = segments[..^1]; // one trailing slash
        return segments.All(segment => segment is not ("" or "." or ".."));
    }

    private static void ValidateRateLimit(RateLimit? limit, List<RuleProblem> problems)
    {
        if (limit is null)
        {
            problems.Add(new(RateLimitField, "Enter the number of requests and the period."));
            return;
        }
        if (limit.PermitLimit is < RuleLimits.MinPermitLimit or > RuleLimits.MaxPermitLimit)
            problems.Add(new(PermitLimitField, $"{RuleLimits.MinPermitLimit} to {RuleLimits.MaxPermitLimit} requests."));
        if (limit.Window < RuleLimits.MinWindow || limit.Window > RuleLimits.MaxWindow)
            problems.Add(new(WindowField, $"{RuleLimits.MinWindow.TotalSeconds:0} to {RuleLimits.MaxWindow.TotalSeconds:0} seconds."));
    }
}
