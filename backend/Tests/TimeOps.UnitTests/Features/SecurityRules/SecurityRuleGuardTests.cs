using TimeOps.Domains.Entities;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.UnitTests.Features.SecurityRules;

/// <summary>The invariants <see cref="SecurityRule"/> keeps by itself, behind the validators.</summary>
[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class SecurityRuleGuardTests
{
    private const string Conditions = "[]";

    private static readonly DateTime Now = new(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);

    private static SecurityRule New(SecurityRuleKind kind, int? limit, int? window) =>
        new("rule", kind, default, true, 1, Conditions, limit, window, "tester", Now);

    private static SecurityRule System() =>
        SecurityRule.CreateSystem("sign_in", "Sign in", SecurityRuleKind.RateLimit, default, 10, 60, Now);

    [Fact]
    public void Update_SystemRule_KeepsItsConditions()
    {
        var rule = System();

        Assert.Throws<InvalidOperationException>(() => rule.Update("Sign in", default, true, Conditions, 10, 60, "tester", Now));
        rule.Update("Sign in", default, false, conditions: null, 20, 60, actor: null, Now);

        Assert.Equal((false, 20, SecurityRule.SystemActor), (rule.Enabled, rule.PermitLimit, rule.UpdatedBy));
        Assert.Null(rule.Conditions);
    }

    [Theory]
    [InlineData(null, 60)]
    [InlineData(10, null)]
    [InlineData(0, 60)]
    [InlineData(10, 0)]
    public void RateLimit_WithoutBothNumbers_Throws(int? limit, int? window) =>
        Assert.Throws<ArgumentException>(() => New(SecurityRuleKind.RateLimit, limit, window));

    [Fact]
    public void OtherKind_WithNumbers_Throws()
    {
        var other = Enum.GetValues<SecurityRuleKind>().First(k => k != SecurityRuleKind.RateLimit);

        Assert.Null(New(other, null, null).PermitLimit);
        Assert.Throws<ArgumentException>(() => New(other, 10, 60));
    }
}
