using TimeOps.Security.Rules;

namespace TimeOps.Application.Features.SecurityRules;

/// <param name="Key">Stored with the rule: never changes.</param>
/// <param name="Definition">Its conditions always apply; name, action and numbers are what a new install starts with.</param>
public sealed record SystemSecurityRule(string Key, RuleDefinition Definition);

/// <summary>
/// The rules TimeOps brings. The start adds missing ones to the table. One that is not there, or cannot be read, applies as
/// written here, so the protection never depends on the database.
/// </summary>
public static class SystemSecurityRules
{
    public const string SignInKey = "sign_in";

    /// <summary>The sign-in endpoint (a test compares it with the Api's route).</summary>
    public const string SignInPath = "/api/v1/auth/login";
    private const string SignInMethod = "POST";

    /// <summary>docs/security.md SEC-21: attempts per client, right or wrong, whatever the account.</summary>
    public static readonly SystemSecurityRule SignIn = new(SignInKey, new RuleDefinition(
        new Guid("0193d000-0000-7000-8000-000000000001"),
        "Sign-in attempts",
        RuleKind.RateLimit,
        RuleAction.Block,
        [
            [
                new RuleCondition(RuleField.Path, RuleOperator.In, [SignInPath]),
                new RuleCondition(RuleField.Method, RuleOperator.In, [SignInMethod]),
            ],
        ],
        new RateLimit(20, TimeSpan.FromMinutes(1))));

    public static readonly IReadOnlyList<SystemSecurityRule> All = [SignIn];

    public static IReadOnlyList<RuleDefinition> Definitions { get; } = [.. All.Select(rule => rule.Definition)];

    /// <summary>Null when this version does not know the key (a row of a newer version).</summary>
    public static SystemSecurityRule? Find(string key) => All.FirstOrDefault(rule => rule.Key == key);
}
