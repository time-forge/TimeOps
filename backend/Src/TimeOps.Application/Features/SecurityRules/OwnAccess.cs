using System.Net;
using TimeOps.Security.Rules;

namespace TimeOps.Application.Features.SecurityRules;

/// <summary>
/// Whoever saves a custom rule must still be able to change it back: open the pages, sign in, read and change the rules.
/// Checked with the address they have now; when it changes later, the host command is the way back.
/// </summary>
public static class OwnAccess
{
    private const string Get = "GET";
    private const string Post = "POST";
    private const string Put = "PUT";

    /// <summary>The Api's route of the rules (a test compares this and the other paths with the endpoints).</summary>
    public const string RulesPath = "/api/v1/security-rules";
    public const string SetupPath = "/api/v1/auth/setup";
    public const string MePath = "/api/v1/auth/me";
    public const string WorkspacesPath = "/api/v1/workspaces";

    /// <summary>Pages of the UI and, for <c>/assets</c>, what every page loads.</summary>
    private static readonly string[] Pages = ["/", "/login", "/settings", "/assets/index.js"];

    /// <param name="ruleId">The stored rule; empty for a new one.</param>
    public static bool IsBlockedBy(RuleDefinition rule, IPAddress? clientIp, Guid ruleId)
    {
        if (rule is not { Kind: RuleKind.Custom, Action: RuleAction.Block }) return false;
        var matcher = RuleMatcher.Create(rule);
        return Requests(ruleId).Any(request => matcher.Matches(new RuleRequest(request.Path, request.Method, clientIp)));
    }

    private static IEnumerable<(string Method, string Path)> Requests(Guid ruleId) =>
    [
        .. Pages.Select(page => (Get, page)),
        (Get, SetupPath),
        (Post, SystemSecurityRules.SignInPath),
        (Get, MePath),
        (Get, WorkspacesPath),
        (Get, RulesPath),
        (Put, $"{RulesPath}/{ruleId}"),
    ];
}
