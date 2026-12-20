using TimeOps.Domains.Entities;
using Xunit;

namespace TimeOps.UnitTests.Features.VariableGroups;

/// <summary>
/// The invariants <see cref="VariableGroup"/> and its scopes keep by themselves, behind the validators, and the namespace
/// pattern rule that decides where a group's secrets may be used.
/// </summary>
public sealed class VariableGroupGuardTests
{
    private const string Actor = "tester";

    private static readonly DateTime Now = new(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Workspace = Guid.NewGuid();

    private static VariableGroup New(string name = "prod", params (Guid? ClusterId, string NamespacePattern, Guid? EnvironmentId)[] scopes) =>
        new(Workspace, name, null, scopes, Actor, Now);

    [Fact]
    public void New_MissingWorkspace_Throws() =>
        Assert.Throws<ArgumentException>(() => new VariableGroup(Guid.Empty, "prod", null, [], Actor, Now));

    [Theory]
    [InlineData("")]
    [InlineData("Prod")]
    [InlineData("-prod")]
    [InlineData("prod_1")]
    public void New_InvalidName_Throws(string name) => Assert.Throws<ArgumentException>(() => New(name));

    [Fact]
    public void IsValidName_LongestName_IsTrue_OneMore_IsFalse()
    {
        Assert.True(VariableGroup.IsValidName(new string('a', VariableGroup.NameMaxLength)));
        Assert.False(VariableGroup.IsValidName(new string('a', VariableGroup.NameMaxLength + 1)));
        Assert.False(VariableGroup.IsValidName(null));
    }

    [Fact]
    public void New_ScopeWithEmptyIdsOrAnInvalidPattern_Throws()
    {
        Assert.Throws<ArgumentException>(() => New("prod", (Guid.Empty, "*", null)));
        Assert.Throws<ArgumentException>(() => New("prod", (null, "*", Guid.Empty)));
        Assert.Throws<ArgumentException>(() => New("prod", (null, "Team-*", null)));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("team_*")]
    [InlineData("-team")]
    public void NamespacePatterns_Invalid_IsFalse(string? pattern) => Assert.False(NamespacePatterns.IsValid(pattern));

    [Fact]
    public void NamespacePatterns_LongestPattern_IsValid_OneMore_IsNot()
    {
        Assert.True(NamespacePatterns.IsValid(new string('a', VariableGroupScope.NamespacePatternMaxLength)));
        Assert.False(NamespacePatterns.IsValid(new string('a', VariableGroupScope.NamespacePatternMaxLength + 1)));
    }

    [Theory]
    [InlineData("team-*-prd", "team-a-prd", true)]
    [InlineData("team-*-*-prd", "team-a-b-prd", true)]
    [InlineData("team-*-db-*", "team-a-web-prd", false)]
    [InlineData("*-prd", "prd", false)]
    [InlineData("a*a", "a", false)]
    [InlineData("team-*", "other-a", false)]
    [InlineData("web", "web", true)]
    public void NamespacePatterns_Matches_TheWholeName(string pattern, string @namespace, bool expected) =>
        Assert.Equal(expected, NamespacePatterns.Matches(pattern, @namespace));

    [Fact]
    public void Allows_EveryPartOfAScopeMustMatch()
    {
        var cluster = Guid.NewGuid();
        var environment = Guid.NewGuid();
        var group = New("prod", (cluster, "shop-*", environment));

        Assert.True(group.Allows(cluster, "shop-api", environment));
        Assert.False(group.Allows(Guid.NewGuid(), "shop-api", environment));
        Assert.False(group.Allows(cluster, "blog-api", environment));
        Assert.False(group.Allows(cluster, "shop-api", Guid.NewGuid()));
        Assert.False(group.Allows(cluster, "shop-api", null));
        Assert.True(New("any").Allows(Guid.NewGuid(), "anything", null));
    }

    [Fact]
    public void ScopesAllow_ScopesNotStoredYet_FollowTheSameRule()
    {
        var cluster = Guid.NewGuid();
        var environment = Guid.NewGuid();
        (Guid? ClusterId, string NamespacePattern, Guid? EnvironmentId)[] scopes = [(cluster, "shop-*", environment), (null, "blog", null)];

        Assert.True(VariableGroup.ScopesAllow(scopes, cluster, "shop-api", environment));
        Assert.True(VariableGroup.ScopesAllow(scopes, Guid.NewGuid(), "blog", null));
        Assert.False(VariableGroup.ScopesAllow(scopes, Guid.NewGuid(), "shop-api", environment));
        Assert.False(VariableGroup.ScopesAllow(scopes, cluster, "shop-api", null));
        Assert.False(VariableGroup.ScopesAllow(scopes, cluster, "news", environment));
        Assert.True(VariableGroup.ScopesAllow([], cluster, "news", null));
    }
}
