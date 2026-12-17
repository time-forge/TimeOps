using TimeOps.Security.Rules;
using Xunit;
using static TimeOps.Security.Tests.Rules.TestRules;

namespace TimeOps.Security.Tests.Rules;

/// <summary>A condition that can be got around is worse than none: paths and addresses compare like routing does.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class RuleMatcherTests
{
    private const string Login = "/api/v1/auth/login";

    private static bool Matches(RuleRequest request, params RuleCondition[][] groups) =>
        RuleMatcher.Create(Rule(groups)).Matches(request);

    [Theory]
    [InlineData(Login, true)]
    [InlineData("/API/v1/Auth/LOGIN", true)]
    [InlineData(Login + "/", true)]
    [InlineData(Login + "/other", false)]
    [InlineData("/api/v1/auth/logins", false)]
    [InlineData("", false)]
    public void Path_In_IgnoresCaseAndTrailingSlash(string path, bool expected) =>
        Assert.Equal(expected, Matches(Request(path), [Condition(RuleField.Path, RuleOperator.In, Login)]));

    [Fact]
    public void Path_In_AcceptsAValueWithTrailingSlash() =>
        Assert.True(Matches(Request(Login), [Condition(RuleField.Path, RuleOperator.In, Login + "/")]));

    [Theory]
    [InlineData("/api/v1/builds", true)]
    [InlineData("/api/v1/builds/", true)]
    [InlineData("/api/v1/Builds/42/logs", true)]
    [InlineData("/api/v1/builds-old", false)]
    [InlineData("/api/v1", false)]
    public void Path_StartsWith_EndsOnASegment(string path, bool expected) =>
        Assert.Equal(expected, Matches(Request(path), [Condition(RuleField.Path, RuleOperator.StartsWith, "/api/v1/builds")]));

    [Theory]
    [InlineData("/")]
    [InlineData("")]
    [InlineData("/api/v1/builds")]
    public void Path_StartsWithRoot_MatchesEverything(string path) =>
        Assert.True(Matches(Request(path), [Condition(RuleField.Path, RuleOperator.StartsWith, "/")]));

    [Fact]
    public void Path_NotIn_IsTheOpposite()
    {
        RuleCondition[] notLogin = [Condition(RuleField.Path, RuleOperator.NotIn, Login)];

        Assert.False(Matches(Request(Login + "/"), notLogin));
        Assert.True(Matches(Request("/other"), notLogin));
    }

    [Theory]
    [InlineData("/api/v1/auth", false)]
    [InlineData("/API/v1/Auth/login/", false)]
    [InlineData("/api/v1/authors", true)]
    [InlineData("/api/v1", true)]
    public void Path_NotStartsWith_IsTheOpposite(string path, bool expected) =>
        Assert.Equal(expected, Matches(Request(path), [Condition(RuleField.Path, RuleOperator.NotStartsWith, "/api/v1/auth")]));

    [Theory]
    [InlineData("/api/v1/workspaces/1/builds", true)]
    [InlineData("/API/v1/Workspaces/1/BUILDS/", true)]
    [InlineData("/api/v1/workspaces/*/builds", true)]
    [InlineData("/api/v1/workspaces/1/builds/42", false)]
    [InlineData("/api/v1/workspaces/1/builds-old", false)]
    [InlineData("/api/v1/workspaces/1/2/builds", false)] // one segment, not several
    [InlineData("/api/v1/workspaces//builds", false)]
    [InlineData("/api/v1/workspaces/builds", false)]
    [InlineData("/api/v1/workspaces/1", false)]
    [InlineData("", false)]
    public void Path_Wildcard_StandsForOneSegment(string path, bool expected) =>
        Assert.Equal(expected, Matches(Request(path),
            [Condition(RuleField.Path, RuleOperator.Wildcard, "/api/v1/workspaces/*/builds")]));

    [Theory]
    [InlineData("/workspaces/1/builds/42/logs", true)]
    [InlineData("/workspaces/1/builds/42", true)]
    [InlineData("/workspaces/1/builds/", true)]
    [InlineData("/workspaces/1/builds", true)] // the same request as with the slash, so no way around the rule
    [InlineData("/workspaces/1/builds-old/42", false)]
    [InlineData("/workspaces/1", false)]
    public void Path_WildcardAtTheEnd_HoldsEverythingBelow(string path, bool expected) =>
        Assert.Equal(expected, Matches(Request(path), [Condition(RuleField.Path, RuleOperator.Wildcard, "/workspaces/*/builds/*")]));

    [Theory]
    [InlineData("/")]
    [InlineData("")]
    [InlineData("/api/v1/builds")]
    public void Path_WildcardAtTheRoot_MatchesEverything(string path) =>
        Assert.True(Matches(Request(path), [Condition(RuleField.Path, RuleOperator.Wildcard, "/*")]));

    [Theory]
    [InlineData("/a/*/*", "/a/1", true)]
    [InlineData("/a/*/*", "/a/1/2/3", true)]
    [InlineData("/a/*/*", "/a", false)]
    [InlineData("/a/*/b/", "/a/1/b", true)] // a trailing slash in the value does not matter
    [InlineData("/a/*/", "/a/1", true)]
    public void Path_Wildcard_SeveralStarsAndTrailingSlash(string value, string path, bool expected) =>
        Assert.Equal(expected, Matches(Request(path), [Condition(RuleField.Path, RuleOperator.Wildcard, value)]));

    [Fact]
    public void Path_Wildcard_WithSeveralValues_NeedsOne()
    {
        RuleCondition[] condition = [Condition(RuleField.Path, RuleOperator.Wildcard, "/a/*/b", "/plain")];

        Assert.True(Matches(Request("/plain"), condition));
        Assert.True(Matches(Request("/a/1/b"), condition));
        Assert.False(Matches(Request("/plain/1"), condition));
    }

    [Theory]
    [InlineData("POST", true)]
    [InlineData("post", true)]
    [InlineData("PUT", true)]
    [InlineData("GET", false)]
    public void Method_In_IgnoresCase(string method, bool expected) =>
        Assert.Equal(expected, Matches(Request(method: method), [Condition(RuleField.Method, RuleOperator.In, "POST", "put")]));

    [Theory]
    [InlineData("203.0.113.7", true)]
    [InlineData("::ffff:203.0.113.7", true)]
    [InlineData("10.1.2.3", true)]
    [InlineData("::ffff:10.1.2.3", true)]
    [InlineData("2001:db8:1::5", true)]
    [InlineData("203.0.113.8", false)]
    [InlineData("11.0.0.1", false)]
    [InlineData("2001:db8:2::5", false)]
    public void ClientIp_In_MatchesAddressesAndNetworks(string ip, bool expected) =>
        Assert.Equal(expected, Matches(Request(ip: ip),
            [Condition(RuleField.ClientIp, RuleOperator.In, "203.0.113.7", "10.0.0.0/8", "2001:db8:1::/48")]));

    [Fact]
    public void ClientIp_In_WithAScopeId_StillMatches() =>
        Assert.True(Matches(Request(ip: "fe80::1%3"), [Condition(RuleField.ClientIp, RuleOperator.In, "fe80::1")]));

    [Fact]
    public void ClientIp_Unknown_IsInNoNetwork()
    {
        Assert.False(Matches(Request(ip: null), [Condition(RuleField.ClientIp, RuleOperator.In, "0.0.0.0/0", "::/0")]));
        // "Everyone but the office" must include a client nobody can name.
        Assert.True(Matches(Request(ip: null), [Condition(RuleField.ClientIp, RuleOperator.NotIn, "10.0.0.0/8")]));
    }

    [Fact]
    public void Group_NeedsAllItsConditions()
    {
        RuleCondition[] group = [Condition(RuleField.Path, RuleOperator.In, Login), Condition(RuleField.Method, RuleOperator.In, "POST")];

        Assert.True(Matches(Request(Login, "POST"), group));
        Assert.False(Matches(Request(Login, "GET"), group));
        Assert.False(Matches(Request("/other", "POST"), group));
    }

    [Fact]
    public void Rule_NeedsOneOfItsGroups()
    {
        RuleCondition[] login = [Condition(RuleField.Path, RuleOperator.In, Login), Condition(RuleField.Method, RuleOperator.In, "POST")];
        RuleCondition[] builds = [Condition(RuleField.Path, RuleOperator.StartsWith, "/api/v1/builds")];

        Assert.True(Matches(Request(Login, "POST"), login, builds));
        Assert.True(Matches(Request("/api/v1/builds/1"), login, builds));
        Assert.False(Matches(Request(Login, "GET"), login, builds));
    }

    [Fact]
    public void Create_WithInvalidRule_Throws()
    {
        // An unknown operator must never become a rule that matches nothing in silence.
        var rule = Rule([Condition(RuleField.Method, RuleOperator.StartsWith, "PO")]);

        Assert.Throws<ArgumentException>(() => RuleMatcher.Create(rule));
    }
}
