using TimeOps.Provisioning.Modules;
using Xunit;

namespace TimeOps.Provisioning.Tests;

public sealed class UfwModuleTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly UfwModule Module = new();

    private static object Args(params (string, object?)[] values) => Module.ParseArgs(ModuleTestArgs.Of(UfwModule.ModuleName, values));

    [Fact]
    public async Task RulePresent_NotChanged()
    {
        var shell = new FakeModuleShell().On(UfwModule.Phases.Read, 0, "status=inactive\nufw allow 22/tcp\nufw allow 6443/tcp\n");

        var result = await Module.ExecuteAsync(Args(("rule", "allow"), ("port", "6443"), ("proto", "tcp")), ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.False(result.Changed);
    }

    [Fact]
    public async Task RuleMissing_Adds_AndVerifies()
    {
        var shell = new FakeModuleShell()
            .On(UfwModule.Phases.Read, 0, "status=active\nufw allow 22/tcp\n")
            .On(UfwModule.Phases.Read, 0, "status=active\nufw allow 22/tcp\nufw allow 6443/tcp\n")
            .On(UfwModule.Phases.Apply, 0);

        var result = await Module.ExecuteAsync(Args(("rule", "allow"), ("port", 6443), ("proto", "tcp")), ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.Equal("ufw allow 6443/tcp", result.Diff);
        var apply = shell.Calls.Single(c => c.Phase == UfwModule.Phases.Apply);
        Assert.Equal("allow", apply.Env[UfwModule.RuleVariable]);
        Assert.Equal("6443/tcp", apply.Env[UfwModule.TargetVariable]);
    }

    [Fact]
    public async Task ProtoAny_MatchesBarePort()
    {
        var shell = new FakeModuleShell().On(UfwModule.Phases.Read, 0, "status=active\nufw allow 8080\n");

        var result = await Module.ExecuteAsync(Args(("rule", "allow"), ("port", "8080")), ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.False(result.Changed);
    }

    [Fact]
    public async Task PortFromFallbackReference_UsesSshPort()
    {
        var shell = new FakeModuleShell().On(UfwModule.Phases.Read, 0, "status=active\nufw allow 2222/tcp\n");

        var result = await Module.ExecuteAsync(Args(("rule", "allow"), ("port", "${TIMEOPS_INPUT_SSH_PORT:-$TIMEOPS_SSH_PORT}"), ("proto", "tcp")),
            ModuleTestArgs.Expand(("TIMEOPS_SSH_PORT", "2222")), shell, false, Ct);

        Assert.False(result.Changed);
    }

    [Fact]
    public async Task Enable_WhileInactive_Enables()
    {
        var shell = new FakeModuleShell()
            .On(UfwModule.Phases.Read, 0, "status=inactive\n").On(UfwModule.Phases.Read, 0, "status=active\n").On(UfwModule.Phases.Apply, 0);

        var result = await Module.ExecuteAsync(Args(("state", "enabled")), ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.Equal("enable firewall", result.Diff);
        Assert.Equal(UfwModule.EnableAction, shell.Calls.Single(c => c.Phase == UfwModule.Phases.Apply).Env[UfwModule.RuleVariable]);
    }

    [Fact]
    public async Task Missing_Apply_Fails()
    {
        var shell = new FakeModuleShell().On(UfwModule.Phases.Read, 0, "status=missing\n");

        var error = await Assert.ThrowsAsync<ModuleFailedException>(() =>
            Module.ExecuteAsync(Args(("state", "enabled")), ModuleTestArgs.Expand(), shell, false, Ct));

        Assert.Contains("ufw is not installed", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Missing_Plan_WouldChange()
    {
        var shell = new FakeModuleShell().On(UfwModule.Phases.Read, 0, "status=missing\n");

        var result = await Module.ExecuteAsync(Args(("rule", "allow"), ("port", "22"), ("proto", "tcp")), ModuleTestArgs.Expand(), shell, true, Ct);

        Assert.True(result.Changed);
        Assert.Equal("ufw allow 22/tcp", result.Diff);
    }

    [Fact]
    public async Task BadPortAfterExpansion_Fails() =>
        await Assert.ThrowsAsync<ModuleFailedException>(() => Module.ExecuteAsync(Args(("rule", "allow"), ("port", "70000")),
            ModuleTestArgs.Expand(), new FakeModuleShell(), false, Ct));

    [Fact]
    public void RuleAndState_IsAParseError() =>
        Assert.Throws<Profiles.ProfileFormatException>(() => Args(("rule", "allow"), ("port", "22"), ("state", "enabled")));

    [Fact]
    public void Neither_IsAParseError() => Assert.Throws<Profiles.ProfileFormatException>(() => Args(("proto", "tcp")));

    [Fact]
    public async Task Delete_RulePresent_Deletes_AndVerifies()
    {
        var shell = new FakeModuleShell()
            .On(UfwModule.Phases.Read, 0, "status=active\nufw allow 22/tcp\nufw allow 6443/tcp\n")
            .On(UfwModule.Phases.Read, 0, "status=active\nufw allow 22/tcp\n")
            .On(UfwModule.Phases.Apply, 0);

        var result = await Module.ExecuteAsync(Args(("rule", "allow"), ("port", "6443"), ("proto", "tcp"), ("delete", "true")),
            ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.Equal("ufw delete allow 6443/tcp", result.Diff);
        Assert.Equal(UfwModule.DeleteFlag, shell.Calls.Single(c => c.Phase == UfwModule.Phases.Apply).Env[UfwModule.DeleteVariable]);
    }

    [Fact]
    public async Task Delete_RuleAbsent_NotChanged()
    {
        var shell = new FakeModuleShell().On(UfwModule.Phases.Read, 0, "status=active\nufw allow 22/tcp\n");

        var result = await Module.ExecuteAsync(Args(("rule", "allow"), ("port", "6443"), ("proto", "tcp"), ("delete", true)),
            ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.False(result.Changed);
    }

    [Fact]
    public async Task Delete_UfwMissing_NothingToDelete()
    {
        var shell = new FakeModuleShell().On(UfwModule.Phases.Read, 0, "status=missing\n");

        var apply = await Module.ExecuteAsync(Args(("rule", "allow"), ("port", "6443"), ("delete", true)), ModuleTestArgs.Expand(), shell, false, Ct);
        var plan = await Module.ExecuteAsync(Args(("rule", "allow"), ("port", "6443"), ("delete", true)), ModuleTestArgs.Expand(), shell, true, Ct);

        Assert.False(apply.Changed);
        Assert.False(plan.Changed);
    }

    [Fact]
    public void DeleteWithState_IsAParseError() =>
        Assert.Throws<Profiles.ProfileFormatException>(() => Args(("state", "enabled"), ("delete", true)));
}
