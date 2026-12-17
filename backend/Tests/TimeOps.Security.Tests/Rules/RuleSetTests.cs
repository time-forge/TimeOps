using TimeOps.Security.Rules;
using Xunit;
using static TimeOps.Security.Tests.Rules.TestRules;

namespace TimeOps.Security.Tests.Rules;

[Trait(TestTraits.Category, TestTraits.Security)]
public sealed class RuleSetTests
{
    private static readonly RuleCondition Everything = Condition(RuleField.Path, RuleOperator.StartsWith, "/");

    [Fact]
    public void Create_KeepsTheOrder()
    {
        var first = Rule([Everything]);
        var second = Rule([Everything]);

        var set = RuleSet.Create([first, second], (_, _) => Assert.Fail("Both rules are valid."));

        Assert.Equal([first, second], set.RateLimits.Select(m => m.Rule));
    }

    [Fact]
    public void Create_SeparatesTheKinds()
    {
        var limit = Rule([Everything]);
        var custom = Custom([Everything]);

        var set = RuleSet.Create([limit, custom], (_, _) => Assert.Fail("Both rules are valid."));

        Assert.Equal((limit, custom), (Assert.Single(set.RateLimits).Rule, Assert.Single(set.Custom).Rule));
    }

    [Fact]
    public void Create_WithAnInvalidRule_ReportsItAndKeepsTheOthers()
    {
        // One bad row must not switch every other rule off.
        var valid = Rule([Everything]);
        var invalid = Rule();
        var reported = new List<(Guid Id, int Problems)>();

        var set = RuleSet.Create([invalid, valid], (rule, problems) => reported.Add((rule.Id, problems.Count)));

        Assert.Equal(valid, Assert.Single(set.RateLimits).Rule);
        Assert.Equal((invalid.Id, 1), Assert.Single(reported));
    }
}
