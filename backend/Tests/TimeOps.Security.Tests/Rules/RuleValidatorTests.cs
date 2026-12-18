using TimeOps.Security.Rules;
using Xunit;
using static TimeOps.Security.Tests.Rules.TestRules;

namespace TimeOps.Security.Tests.Rules;

[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class RuleValidatorTests
{
    private static readonly RuleCondition Valid = Condition(RuleField.Path, RuleOperator.StartsWith, "/api");

    private static void AssertProblem(RuleDefinition rule, string field) =>
        Assert.Equal(field, Assert.Single(RuleValidator.Validate(rule)).Field);

    [Fact]
    public void Validate_ValidRule_HasNoProblem() =>
        Assert.Empty(RuleValidator.Validate(Rule(
            [Valid, Condition(RuleField.Method, RuleOperator.NotIn, "GET", "head")],
            [Condition(RuleField.ClientIp, RuleOperator.In, "203.0.113.7", "10.0.0.0/8", "2001:db8::/32", "::1")])));

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void Validate_WithoutName_IsRefused(string name) => AssertProblem(Rule([Valid]) with { Name = name }, "name");

    /// <summary>The name shows in the rules list and the audit: it must read as what it is (SEC-54).</summary>
    [Theory]
    [InlineData("allow-office\u202Ekcolb")]
    [InlineData("a\u2067b\u2069")]
    [InlineData("office\u200B")]
    [InlineData("office\U000E0041")]
    public void Validate_NameWithBidiOrInvisibleCharacter_IsRefused(string name) =>
        AssertProblem(Rule([Valid]) with { Name = name }, "name");

    [Fact]
    public void Validate_LongName_IsRefused() =>
        AssertProblem(Rule([Valid]) with { Name = new string('n', RuleLimits.NameMaxLength + 1) }, "name");

    [Fact]
    public void Validate_UnknownKindOrAction_IsRefused()
    {
        AssertProblem(Rule([Valid]) with { Kind = (RuleKind)99, RateLimit = null }, "kind");
        AssertProblem(Rule([Valid]) with { Action = (RuleAction)99 }, "action");
    }

    [Fact]
    public void Validate_Counts_AreBounded()
    {
        AssertProblem(Rule(), "conditions");
        AssertProblem(Rule(Enumerable.Repeat(new[] { Valid }, RuleLimits.MaxGroups + 1).ToArray()), "conditions");
        AssertProblem(Rule([Valid], []), "conditions[1]");
        AssertProblem(Rule(Enumerable.Repeat(Valid, RuleLimits.MaxConditionsPerGroup + 1).ToArray()), "conditions[0]");
        AssertProblem(Rule([Condition(RuleField.Path, RuleOperator.In)]), "conditions[0][0].values");
        AssertProblem(Rule([Condition(RuleField.Path, RuleOperator.In,
            Enumerable.Range(0, RuleLimits.MaxValuesPerCondition + 1).Select(i => $"/{i}").ToArray())]), "conditions[0][0].values");
    }

    [Fact]
    public void Validate_FieldAndOperator_MustFit()
    {
        AssertProblem(Rule([Condition((RuleField)99, RuleOperator.In, "x")]), "conditions[0][0].field");
        AssertProblem(Rule([Condition(RuleField.Path, (RuleOperator)99, "/x")]), "conditions[0][0].operator");
        AssertProblem(Rule([Condition(RuleField.Method, RuleOperator.StartsWith, "GET")]), "conditions[0][0].operator");
        AssertProblem(Rule([Condition(RuleField.ClientIp, RuleOperator.StartsWith, "10.0.0.1")]), "conditions[0][0].operator");
        AssertProblem(Rule([Condition(RuleField.Method, RuleOperator.Wildcard, "*")]), "conditions[0][0].operator");
        AssertProblem(Rule([Condition(RuleField.ClientIp, RuleOperator.NotStartsWith, "10.0.0.1")]), "conditions[0][0].operator");
    }

    [Theory]
    [InlineData("api/v1")] // not absolute
    [InlineData("")]
    [InlineData("/api?x=1")] // the query is not part of the path
    [InlineData("/api#x")]
    [InlineData("/api/*")] // only the wildcard operator reads it: here it would match a literal star
    [InlineData("/a%20b")] // compared decoded
    [InlineData("/api//v1")]
    [InlineData("//")]
    [InlineData("///")]
    [InlineData("/api/../x")]
    [InlineData("/api/./x")]
    [InlineData("/api /x\n")]
    public void Validate_PathThatNeverMatches_IsRefused(string path) =>
        AssertProblem(Rule([Condition(RuleField.Path, RuleOperator.In, "/ok", path)]), "conditions[0][0].values[1]");

    [Theory]
    [InlineData("/*")]
    [InlineData("/api/*")]
    [InlineData("/api/v1/workspaces/*/builds")]
    [InlineData("/api/v1/workspaces/*/builds/*")]
    [InlineData("/api")]
    public void Validate_Wildcard_AcceptsWholeSegments(string path) =>
        Assert.Empty(RuleValidator.Validate(Rule([Condition(RuleField.Path, RuleOperator.Wildcard, path)])));

    [Theory]
    [InlineData("*")]
    [InlineData("api/*")]
    [InlineData("/api/v1/bui*")] // part of a segment
    [InlineData("/api/**")]
    [InlineData("/api/*?x=1")]
    [InlineData("/api//*")]
    [InlineData("/api/../*")]
    public void Validate_WildcardOtherwise_IsRefused(string path) =>
        AssertProblem(Rule([Condition(RuleField.Path, RuleOperator.Wildcard, path)]), "conditions[0][0].values[0]");

    [Fact]
    public void Validate_NotStartsWithRoot_IsRefused() => // every path starts with it: the rule would protect nothing
        AssertProblem(Rule([Condition(RuleField.Path, RuleOperator.NotStartsWith, "/")]), "conditions[0][0].values[0]");

    [Fact]
    public void Validate_StarWithAnotherOperator_NamesTheWildcardOperator() =>
        Assert.Contains("wildcard", Assert.Single(RuleValidator.Validate(
            Rule([Condition(RuleField.Path, RuleOperator.StartsWith, "/api/*")]))).Message);

    [Fact]
    public void Validate_LongValue_IsRefused() =>
        AssertProblem(Rule([Condition(RuleField.Path, RuleOperator.In, "/" + new string('p', RuleLimits.ValueMaxLength))]),
            "conditions[0][0].values[0]");

    [Theory]
    [InlineData("FETCH")]
    [InlineData("")]
    public void Validate_UnknownMethod_IsRefused(string method) =>
        AssertProblem(Rule([Condition(RuleField.Method, RuleOperator.In, method)]), "conditions[0][0].values[0]");

    [Theory]
    [InlineData("office")]
    [InlineData("10.0.0.1/8")] // an address, not a network
    [InlineData("10.0.0.0/33")]
    [InlineData("10.1")] // .NET reads it as 10.0.0.1
    [InlineData("010.0.0.1")] // .NET reads it as octal: 8.0.0.1
    [InlineData("010.0.0.0/8")]
    [InlineData("1")]
    [InlineData("::ffff:10.0.0.0/104")] // clients are compared as IPv4, so it never matches
    [InlineData("fe80::1%eth0")]
    [InlineData(" 10.0.0.1")]
    [InlineData("")]
    public void Validate_InvalidAddress_IsRefused(string value) =>
        AssertProblem(Rule([Condition(RuleField.ClientIp, RuleOperator.In, value)]), "conditions[0][0].values[0]");

    [Theory]
    [InlineData(RuleLimits.MinPermitLimit - 1, 60, "rateLimit.permitLimit")]
    [InlineData(RuleLimits.MaxPermitLimit + 1, 60, "rateLimit.permitLimit")]
    [InlineData(20, 9, "rateLimit.window")]
    [InlineData(20, 3601, "rateLimit.window")]
    public void Validate_RateLimitOutOfBounds_IsRefused(int permits, int seconds, string field) =>
        AssertProblem(Rule([Valid]) with { RateLimit = new RateLimit(permits, TimeSpan.FromSeconds(seconds)) }, field);

    [Fact]
    public void Validate_CustomRule_HasNoNumbers()
    {
        Assert.Empty(RuleValidator.Validate(Custom([Valid])));
        AssertProblem(Custom([Valid]) with { RateLimit = new RateLimit(20, TimeSpan.FromMinutes(1)) }, "rateLimit");
    }

    [Fact]
    public void Validate_RateLimitRuleWithoutNumbers_IsRefused() => AssertProblem(Rule([Valid]) with { RateLimit = null }, "rateLimit");

    [Fact]
    public void Validate_NullFromDeserializedJson_IsAProblemNotACrash()
    {
        AssertProblem(Rule([Valid]) with { Name = null! }, "name");
        AssertProblem(Rule([Valid]) with { Conditions = null! }, "conditions");
        AssertProblem(Rule([Valid], null!), "conditions[1]");
        AssertProblem(Rule([Valid, null!]), "conditions[0][1]");
        AssertProblem(Rule([Valid with { Values = null! }]), "conditions[0][0].values");
        AssertProblem(Rule([Condition(RuleField.Path, RuleOperator.In, "/ok", null!)]), "conditions[0][0].values[1]");
    }

    [Fact]
    public void Validate_SeveralProblems_ReportsAll()
    {
        var problems = RuleValidator.Validate(Rule([Condition(RuleField.Path, RuleOperator.In, "x", "y")]) with { Name = "" });

        Assert.Equal(["name", "conditions[0][0].values[0]", "conditions[0][0].values[1]"], problems.Select(p => p.Field));
    }

    [Fact]
    public void Name_WithALineBreak_IsAProblem()
    {
        // The name is written to the log: a line break would forge a line.
        var rule = TestRules.Rule([TestRules.Condition(RuleField.Path, RuleOperator.StartsWith, "/")]) with { Name = "Limit\nforged" };

        Assert.Equal(nameof(RuleDefinition.Name), Assert.Single(RuleValidator.Validate(rule)).Field, ignoreCase: true);
    }
}
