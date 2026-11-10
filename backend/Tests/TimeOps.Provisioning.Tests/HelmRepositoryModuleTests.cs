using TimeOps.Provisioning.Modules;
using TimeOps.Provisioning.Profiles;
using Xunit;

namespace TimeOps.Provisioning.Tests;

public sealed class HelmRepositoryModuleTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly HelmRepositoryModule Module = new();
    private const string Url = "https://charts.jetstack.io";

    private static object Args(params (string, object?)[] values) =>
        Module.ParseArgs(ModuleTestArgs.Of(HelmRepositoryModule.ModuleName, values));

    private static string List(string? name, string? url = Url) =>
        name is null ? "[]\n" : $$"""[{"name":"{{name}}","url":"{{url}}"}]""" + "\n";

    [Fact]
    public void ParseArgs_AcceptsAnsibleAliases()
    {
        var args = (HelmRepositoryModule.Args)Args(("repo_name", "jetstack"), ("repo_url", Url), ("repo_state", "present"));

        Assert.Equal("jetstack", args.Name);
    }

    [Fact]
    public void ParseArgs_CredentialsAreNotSupportedYet() =>
        Assert.Throws<ProfileFormatException>(() => Args(("name", "jetstack"), ("url", Url), ("repo_password", "x")));

    [Fact]
    public async Task Missing_AddsAndVerifies()
    {
        var shell = new FakeModuleShell()
            .On(HelmRepositoryModule.Phases.Read, 0, List(null))
            .On(HelmRepositoryModule.Phases.Read, 0, List("jetstack"))
            .On(HelmRepositoryModule.Phases.Apply, 0);

        var result = await Module.ExecuteAsync(Args(("name", "jetstack"), ("url", Url)), ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.True(result.Changed);
        Assert.Equal($"add repo jetstack ({Url})", result.Diff);
        var apply = shell.Calls.Single(c => c.Phase == HelmRepositoryModule.Phases.Apply).Env;
        Assert.Equal("jetstack", apply[HelmRepositoryModule.NameVariable]);
        Assert.Equal(Url, apply[HelmRepositoryModule.UrlVariable]);
        Assert.Equal(HelmRepositoryModule.StatePresent, apply[HelmRepositoryModule.StateVariable]);
    }

    [Fact]
    public async Task SameUrl_NotChanged()
    {
        var shell = new FakeModuleShell().On(HelmRepositoryModule.Phases.Read, 0, List("jetstack"));

        var result = await Module.ExecuteAsync(Args(("name", "jetstack"), ("url", Url)), ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.False(result.Changed);
    }

    [Fact]
    public async Task OtherUrl_WithoutForceUpdate_Fails()
    {
        var shell = new FakeModuleShell().On(HelmRepositoryModule.Phases.Read, 0, List("jetstack", "https://old.example"));

        await Assert.ThrowsAsync<ModuleFailedException>(() =>
            Module.ExecuteAsync(Args(("name", "jetstack"), ("url", Url)), ModuleTestArgs.Expand(), shell, true, Ct));
    }

    [Fact]
    public async Task OtherUrl_WithForceUpdate_Replaces()
    {
        var shell = new FakeModuleShell().On(HelmRepositoryModule.Phases.Read, 0, List("jetstack", "https://old.example"));

        var result = await Module.ExecuteAsync(Args(("name", "jetstack"), ("url", Url), ("force_update", true)),
            ModuleTestArgs.Expand(), shell, checkMode: true, Ct);

        Assert.Equal($"update repo jetstack: https://old.example → {Url}", result.Diff);
    }

    [Fact]
    public async Task Absent_Removes()
    {
        var shell = new FakeModuleShell()
            .On(HelmRepositoryModule.Phases.Read, 0, List("jetstack"))
            .On(HelmRepositoryModule.Phases.Read, 0, List(null))
            .On(HelmRepositoryModule.Phases.Apply, 0);

        var result = await Module.ExecuteAsync(Args(("name", "jetstack"), ("state", "absent")), ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.True(result.Changed);
        Assert.Equal("remove repo jetstack", result.Diff);
        Assert.Equal(HelmRepositoryModule.StateAbsent,
            shell.Calls.Single(c => c.Phase == HelmRepositoryModule.Phases.Apply).Env[HelmRepositoryModule.StateVariable]);
    }

    [Fact]
    public async Task InvalidUrl_Fails() =>
        await Assert.ThrowsAsync<ModuleFailedException>(() => Module.ExecuteAsync(Args(("name", "jetstack"), ("url", "ftp://x")),
            ModuleTestArgs.Expand(), new FakeModuleShell(), false, Ct));
}
