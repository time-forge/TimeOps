using System.Net;
using TimeOps.Security.Network;

namespace TimeOps.Security.Rules;

/// <summary>
/// A rule prepared for matching: values are parsed once, then every request is compared. Paths ignore case and a trailing
/// slash, as routing does; addresses compare as <see cref="ClientAddress.Normalize"/>. Immutable, safe for concurrent requests.
/// </summary>
public sealed class RuleMatcher
{
    /// <summary>Of <see cref="RuleOperator.Wildcard"/>: one whole segment, at the end everything below.</summary>
    internal const string AnySegment = "*";

    private const char Slash = '/';

    private readonly Func<RuleRequest, bool>[][] _groups;

    private RuleMatcher(RuleDefinition rule)
    {
        Rule = rule;
        _groups = [.. rule.Conditions.Select(group => group.Select(Compile).ToArray())];
    }

    public RuleDefinition Rule { get; }

    /// <exception cref="ArgumentException">The rule is invalid (<see cref="RuleValidator"/>).</exception>
    public static RuleMatcher Create(RuleDefinition rule)
    {
        var problems = RuleValidator.Validate(rule);
        if (problems.Count > 0)
            throw new ArgumentException(
                $"Rule {rule.Id} is invalid: {string.Join(" ", problems.Select(p => $"{p.Field}: {p.Message}"))}", nameof(rule));
        return new RuleMatcher(rule);
    }

    public bool Matches(RuleRequest request)
    {
        foreach (var group in _groups)
            if (Array.TrueForAll(group, condition => condition(request))) return true;
        return false;
    }

    private static Func<RuleRequest, bool> Compile(RuleCondition condition)
    {
        var isIn = condition.Field switch
        {
            RuleField.Path => CompilePath(condition),
            RuleField.Method => CompileMethod(condition.Values),
            RuleField.ClientIp => CompileClientIp(condition.Values),
            _ => throw new InvalidOperationException($"No comparison for field {condition.Field}."),
        };
        return condition.Operator is RuleOperator.NotIn or RuleOperator.NotStartsWith ? request => !isIn(request) : isIn;
    }

    private static Func<RuleRequest, bool> CompilePath(RuleCondition condition)
    {
        var paths = condition.Values.Select(value => value.TrimEnd(Slash)).ToArray();
        switch (condition.Operator)
        {
            case RuleOperator.StartsWith or RuleOperator.NotStartsWith:
                return request => Array.Exists(paths, path => IsAtOrBelow(request.Path, path));
            case RuleOperator.Wildcard:
                var patterns = Array.ConvertAll(paths, PathPattern.Parse);
                return request => Array.Exists(patterns, pattern => pattern.Matches(request.Path));
            default:
                return request => Array.Exists(paths, path =>
                    request.Path.AsSpan().TrimEnd(Slash).Equals(path, StringComparison.OrdinalIgnoreCase));
        }
    }

    /// <summary><paramref name="root"/> has no trailing slash; the root path itself is empty and holds everything.</summary>
    private static bool IsAtOrBelow(string path, string root) =>
        path.StartsWith(root, StringComparison.OrdinalIgnoreCase)
        && (root.Length == 0 || path.Length == root.Length || path[root.Length] == Slash);

    /// <param name="Segments">Compared one by one, <see cref="AnySegment"/> with any.</param>
    /// <param name="AndBelow">The pattern ended with <see cref="AnySegment"/>: what follows the segments does not matter.</param>
    private sealed record PathPattern(string[] Segments, bool AndBelow)
    {
        /// <param name="value">Without a trailing slash.</param>
        public static PathPattern Parse(string value)
        {
            var segments = value.Split(Slash)[1..];
            return segments is [.. var before, AnySegment] ? new(before, true) : new(segments, false);
        }

        public bool Matches(string path)
        {
            var rest = path.AsSpan().TrimEnd(Slash);
            foreach (var segment in Segments)
            {
                if (rest.IsEmpty || rest[0] != Slash) return false;
                rest = rest[1..];
                var end = rest.IndexOf(Slash);
                var current = end < 0 ? rest : rest[..end];
                if (segment == AnySegment ? current.IsEmpty : !current.Equals(segment, StringComparison.OrdinalIgnoreCase)) return false;
                rest = rest[current.Length..];
            }
            return AndBelow || rest.IsEmpty;
        }
    }

    private static Func<RuleRequest, bool> CompileMethod(IReadOnlyList<string> values)
    {
        var methods = values.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return request => methods.Contains(request.Method);
    }

    private static Func<RuleRequest, bool> CompileClientIp(IReadOnlyList<string> values)
    {
        var networks = values.Select(value => ClientAddress.TryParseNetwork(value, out var network)
            ? network
            : throw new InvalidOperationException("Address not validated.")).ToArray();
        return request =>
        {
            if (request.ClientIp is not { } ip) return false;
            var client = ClientAddress.Normalize(ip);
            return Array.Exists(networks, network => network.Contains(client));
        };
    }
}
