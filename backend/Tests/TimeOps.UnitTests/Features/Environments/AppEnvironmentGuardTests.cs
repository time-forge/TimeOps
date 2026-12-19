using TimeOps.Domains.Entities;
using Xunit;

namespace TimeOps.UnitTests.Features.Environments;

/// <summary>The invariants <see cref="AppEnvironment"/> and its rules keep by themselves, and which place a rule matches.</summary>
public sealed class AppEnvironmentGuardTests
{
    private static readonly DateTime Now = new(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Workspace = Guid.NewGuid();
    private static readonly Guid Place = Guid.NewGuid();

    private static AppEnvironment New(string name = "prod", string? description = null, string? color = null, Guid? workspace = null,
        params EnvironmentRuleSpec[] rules) =>
        new(workspace ?? Workspace, name, description, color, isProtected: false, sortOrder: 0, rules, "tester", Now);

    private static EnvironmentRuleSpec ClusterRule(Guid? cluster = null, Guid? host = null, string pattern = "*") =>
        new(EnvironmentRuleTarget.Cluster, cluster, host, pattern, EnvironmentRuleMode.Only);

    private static EnvironmentRuleSpec HostRule(Guid? host = null, Guid? cluster = null) =>
        new(EnvironmentRuleTarget.DockerHost, cluster, host, "ignored", EnvironmentRuleMode.Only);

    [Fact]
    public void New_InvalidDetails_Throws()
    {
        Assert.Throws<ArgumentException>(() => New(workspace: Guid.Empty));
        Assert.Throws<ArgumentException>(() => New(name: null!));
        Assert.Throws<ArgumentException>(() => New(name: "  "));
        Assert.Throws<ArgumentException>(() => New(color: "chartreuse"));
        Assert.Throws<ArgumentOutOfRangeException>(() => New(description: new string('d', AppEnvironment.DescriptionMaxLength + 1)));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("#12345", false)]
    [InlineData("#1234567", false)]
    [InlineData("#a1B2c3", true)]
    [InlineData(EnvironmentColors.Danger, true)]
    public void ColorIsValid_OnlyATone_OrSixHexDigits(string? color, bool valid) => Assert.Equal(valid, EnvironmentColors.IsValid(color));

    [Fact]
    public void Rule_EmptyIds_OrIdsOfTheOtherTarget_Throws()
    {
        Assert.Throws<ArgumentException>(() => New(rules: ClusterRule(cluster: Guid.Empty)));
        Assert.Throws<ArgumentException>(() => New(rules: HostRule(host: Guid.Empty)));
        Assert.Throws<ArgumentException>(() => New(rules: ClusterRule(host: Place)));
        Assert.Throws<ArgumentException>(() => New(rules: HostRule(cluster: Place)));
        Assert.Throws<ArgumentException>(() => New(rules: ClusterRule(pattern: "Not A Namespace")));
    }

    [Fact]
    public void ClusterRule_MatchesItsClusterAndNamespace_NeverADockerHost()
    {
        var rule = Assert.Single(New(rules: ClusterRule(Place, pattern: "shop-*")).Rules);

        Assert.True(rule.Matches(Place, "shop-prod"));
        Assert.False(rule.Matches(Place, "blog"));
        Assert.False(rule.Matches(Guid.NewGuid(), "shop-prod"));
        Assert.False(rule.MatchesDockerHost(Place));
    }

    [Fact]
    public void DockerHostRule_MatchesItsHostOrAny_NeverACluster()
    {
        var one = Assert.Single(New(rules: HostRule(Place)).Rules);
        var any = Assert.Single(New(rules: HostRule()).Rules);

        Assert.True(one.MatchesDockerHost(Place));
        Assert.False(one.MatchesDockerHost(Guid.NewGuid()));
        Assert.True(any.MatchesDockerHost(Guid.NewGuid()));
        Assert.False(any.Matches(Place, "shop"));
        Assert.Equal("*", one.NamespacePattern);
    }
}
