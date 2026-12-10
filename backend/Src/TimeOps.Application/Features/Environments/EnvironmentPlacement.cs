using TimeOps.Domains.Entities;

namespace TimeOps.Application.Features.Environments;

/// <summary>The rules of all environments of a workspace applied to one place (cluster + namespace, or Docker host).</summary>
/// <param name="DefaultId">The environment of the most specific matching <c>default</c> rule (ties: environment order).</param>
/// <param name="AllowedIds">Environments of matching <c>only</c> rules; empty = any environment, or none.</param>
public sealed record EnvironmentMatch(Guid? DefaultId, IReadOnlyList<Guid> AllowedIds)
{
    /// <summary>True when <paramref name="environmentId"/> (null = none) may be used at this place.</summary>
    public bool Allows(Guid? environmentId) =>
        AllowedIds.Count == 0 || (environmentId is { } id && AllowedIds.Contains(id));
}

public static class EnvironmentPlacement
{
    /// <summary>A Kubernetes application's place.</summary>
    /// <param name="environments">The workspace's environments with their rules, in order.</param>
    public static EnvironmentMatch Match(IReadOnlyList<AppEnvironment> environments, Guid clusterId, string @namespace) =>
        Match(environments, r => r.Matches(clusterId, @namespace));

    /// <summary>A Docker application's place.</summary>
    /// <param name="environments">The workspace's environments with their rules, in order.</param>
    public static EnvironmentMatch MatchDockerHost(IReadOnlyList<AppEnvironment> environments, Guid dockerHostId) =>
        Match(environments, r => r.MatchesDockerHost(dockerHostId));

    private static EnvironmentMatch Match(IReadOnlyList<AppEnvironment> environments, Func<EnvironmentRule, bool> matches)
    {
        var matching = environments
            .SelectMany((environment, position) => environment.Rules
                .Where(matches)
                .Select(r => (Environment: environment, Position: position, Rule: r)))
            .ToList();
        var defaultId = matching
            .Where(m => m.Rule.Mode == EnvironmentRuleMode.Default)
            .OrderByDescending(m => m.Rule.Specificity).ThenBy(m => m.Position)
            .Select(m => (Guid?)m.Environment.Id).FirstOrDefault();
        var allowed = matching.Where(m => m.Rule.Mode == EnvironmentRuleMode.Only).Select(m => m.Environment.Id).Distinct().ToList();
        return new EnvironmentMatch(defaultId, allowed);
    }
}
