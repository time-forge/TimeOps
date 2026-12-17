using System.Net;
using TimeOps.Security.Rules;

namespace TimeOps.Security.Tests.Rules;

internal static class TestRules
{
    public const string AnyAddress = "203.0.113.1";

    public static RuleCondition Condition(RuleField field, RuleOperator op, params string[] values) => new(field, op, values);

    /// <summary>A valid rate limit rule; each argument is a group of conditions.</summary>
    public static RuleDefinition Rule(params RuleCondition[][] groups) =>
        new(Guid.NewGuid(), "Test rule", RuleKind.RateLimit, RuleAction.Block, groups, new RateLimit(20, TimeSpan.FromMinutes(1)));

    /// <summary>A valid custom rule.</summary>
    public static RuleDefinition Custom(params RuleCondition[][] groups) =>
        Rule(groups) with { Name = "Custom rule", Kind = RuleKind.Custom, RateLimit = null };

    public static RuleRequest Request(string path = "/", string method = "GET", string? ip = AnyAddress) =>
        new(path, method, ip is null ? null : IPAddress.Parse(ip));
}
