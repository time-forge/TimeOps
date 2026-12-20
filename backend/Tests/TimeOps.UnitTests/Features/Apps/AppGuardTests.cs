using TimeOps.Domains.Entities;
using Xunit;

namespace TimeOps.UnitTests.Features.Apps;

/// <summary>
/// The invariants <see cref="App"/> keeps by itself, behind the validators: a value no request can send (the validator
/// refuses it first) must still never reach the entity.
/// </summary>
public sealed class AppGuardTests
{
    private const string Actor = "tester";
    private const int Timeout = 300;

    private static readonly DateTime Now = new(2026, 12, 19, 0, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Workspace = Guid.NewGuid();
    private static readonly Guid Cluster = Guid.NewGuid();

    private static App Helm(string? repoUrl = "https://charts.example.com", string? chart = "web", string? version = "1.0.0",
        Guid? workspace = null, Guid? cluster = null) =>
        new(workspace ?? Workspace, cluster ?? Cluster, "web", "default", AppSourceType.HelmRepo, repoUrl, chart, version, null, null, false, false,
            Timeout, Actor, Now);

    private static App Git(AppGitSource? git) =>
        new(Workspace, Cluster, "web", "default", AppSourceType.Git, null, null, null, null, null, false, false, Timeout, Actor, Now, git);

    [Fact]
    public void New_MissingIds_Throws()
    {
        Assert.Throws<ArgumentException>(() => Helm(workspace: Guid.Empty));
        Assert.Throws<ArgumentException>(() => Helm(cluster: Guid.Empty));
    }

    [Fact]
    public void New_HelmRepository_WithoutUrlChartOrVersion_Throws()
    {
        Assert.ThrowsAny<ArgumentException>(() => Helm(repoUrl: null));
        Assert.ThrowsAny<ArgumentException>(() => Helm(chart: null));
        Assert.ThrowsAny<ArgumentException>(() => Helm(version: null));
    }

    [Fact]
    public void New_Oci_ChartIsOptional()
    {
        var app = new App(Workspace, Cluster, "web", "default", AppSourceType.Oci, "oci://registry.example.com/charts/web", null, "1.0.0",
            null, null, false, false, Timeout, Actor, Now);

        Assert.Null(app.Chart);
    }

    [Fact]
    public void New_Git_WithoutSourceOrRepository_OrWithABlankValueFile_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => Git(null));
        Assert.Throws<ArgumentException>(() => Git(new AppGitSource(Guid.Empty, null, "main", [])));
        Assert.Throws<ArgumentException>(() => Git(new AppGitSource(Guid.NewGuid(), null, "main", ["values.yaml", " "])));
    }

    [Fact]
    public void New_Git_BlankRevision_IsTheDefault()
    {
        var app = Git(new AppGitSource(Guid.NewGuid(), " charts/web ", " ", [" values.yaml "]));

        Assert.Equal((App.DefaultSourceRevision, "charts/web"), (app.SourceRevision, app.SourcePath));
    }

    [Fact]
    public void SetVariableGroups_Repeated_Throws() =>
        Assert.Throws<ArgumentException>(() => Helm().SetVariableGroups([Workspace, Workspace]));

    [Fact]
    public void SetEnvironment_EmptyId_Throws() =>
        Assert.Throws<ArgumentException>(() => Helm().SetEnvironment(Guid.Empty));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("null")]
    public void ReadVariableGroupIds_NoneStored_IsTheDefaultGroup(string? json) =>
        Assert.Equal([Workspace], App.ReadVariableGroupIds(json, Workspace));

    [Fact]
    public void FitsSecretNames_TooManyOrTooLong_IsFalse()
    {
        Assert.True(App.FitsSecretNames(Enumerable.Range(0, App.MaxSecretNames).Select(i => $"N{i}")));
        Assert.False(App.FitsSecretNames(Enumerable.Range(0, App.MaxSecretNames + 1).Select(i => $"N{i}")));
        Assert.False(App.FitsSecretNames(Enumerable.Range(0, 50).Select(i => $"N{i}_" + new string('X', 100))));
    }
}
