using TimeOps.Application.Features.Secrets;
using TimeOps.Application.Features.Variables;
using TimeOps.Domains.Entities;
using Xunit;

namespace TimeOps.UnitTests.Features.Variables;

public sealed class VariableResolutionTests
{
    private static readonly DateTime Now = new(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Workspace = Guid.NewGuid();
    private static readonly Guid Dev = Guid.NewGuid();
    private static readonly Guid Prod = Guid.NewGuid();

    private static WorkspaceVariable Variable(Guid group, string name, string value) => new(Workspace, group, name, null, value, "tester", Now);

    [Fact]
    public void Resolve_LastGroupWins_WhateverTheCandidateOrder()
    {
        WorkspaceVariable[] candidates = [Variable(Prod, "URL", "prod"), Variable(Dev, "URL", "dev"), Variable(Dev, "LEVEL", "debug")];

        var (found, missing) = GroupResolution.Resolve([Dev, Prod], ["URL", "LEVEL"], candidates);
        var (reversed, _) = GroupResolution.Resolve([Prod, Dev], ["URL"], candidates);

        Assert.Equal(("prod", "debug"), (found["URL"].Value, found["LEVEL"].Value));
        Assert.Equal("dev", reversed["URL"].Value);
        Assert.Empty(missing);
    }

    [Fact]
    public void Resolve_IgnoresGroupsNotAttached()
    {
        var (found, missing) = GroupResolution.Resolve([Dev], ["URL"], [Variable(Prod, "URL", "prod")]);

        Assert.Empty(found);
        Assert.Equal(["URL"], missing);
    }

    [Fact]
    public void Resolve_MissingSortedDistinct()
    {
        var (_, missing) = GroupResolution.Resolve<WorkspaceVariable>([Dev], ["B", "A", "B"], []);

        Assert.Equal(["A", "B"], missing);
    }

    [Fact]
    public void Values_RoundTrip_QuotesNewlinesUnicode()
    {
        var applied = new Dictionary<string, AppliedVariable>
        {
            ["B"] = new(Prod, "a \"b\" \\ {{ }}\n\tẩ 😀"),
            ["A"] = new(Dev, "x"),
        };

        var json = VariableValues.Write(applied);

        Assert.Equal(applied.OrderBy(p => p.Key), VariableValues.Read(json).OrderBy(p => p.Key));
        Assert.Contains("\"group\":", json, StringComparison.Ordinal);
        Assert.Contains("\"value\":", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void Values_ReadNull_IsEmpty(string? json) => Assert.Empty(VariableValues.Read(json));
}
