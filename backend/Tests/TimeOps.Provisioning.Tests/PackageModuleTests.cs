using TimeOps.Provisioning.Modules;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Provisioning.Tests;

public sealed class PackageModuleTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly PackageModule Module = new();

    private static object Args(params (string, object?)[] values) => Module.ParseArgs(ModuleTestArgs.Of(PackageModule.ModuleName, values));

    [Fact]
    public async Task AllInstalled_NotChanged_NoApply()
    {
        var shell = new FakeModuleShell().On(PackageModule.Phases.Read, 0, "curl installed\nufw installed\n");

        var result = await Module.ExecuteAsync(Args(("name", new List<object> { "curl", "ufw" })), ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.False(result.Changed);
        Assert.DoesNotContain(PackageModule.Phases.Apply, shell.Phases);
    }

    [Fact]
    public async Task OneMissing_InstallsOnlyIt_AndVerifies()
    {
        var shell = new FakeModuleShell()
            .On(PackageModule.Phases.Read, 0, "curl installed\nufw missing\n")
            .On(PackageModule.Phases.Read, 0, "curl installed\nufw installed\n")
            .On(PackageModule.Phases.Apply, 0);

        var result = await Module.ExecuteAsync(Args(("name", new List<object> { "curl", "ufw" })), ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.True(result.Changed);
        Assert.Equal("install: ufw", result.Diff);
        var apply = shell.Calls.Single(c => c.Phase == PackageModule.Phases.Apply);
        Assert.Equal("ufw", apply.Env[PackageModule.NamesVariable]);
        Assert.Equal(PackageModule.StatePresent, apply.Env[PackageModule.StateVariable]);
    }

    [Fact]
    public async Task StillMissingAfterApply_Fails()
    {
        var shell = new FakeModuleShell().On(PackageModule.Phases.Read, 0, "ufw missing\n").On(PackageModule.Phases.Apply, 0);

        await Assert.ThrowsAsync<ModuleFailedException>(() =>
            Module.ExecuteAsync(Args(("name", "ufw")), ModuleTestArgs.Expand(), shell, false, Ct));
    }

    [Fact]
    public async Task ApplyFails_Fails()
    {
        var shell = new FakeModuleShell().On(PackageModule.Phases.Read, 0, "ufw missing\n").On(PackageModule.Phases.Apply, 100);

        var error = await Assert.ThrowsAsync<ModuleFailedException>(() =>
            Module.ExecuteAsync(Args(("name", "ufw")), ModuleTestArgs.Expand(), shell, false, Ct));

        Assert.Contains("100", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Plan_ReportsDiff_NoApply()
    {
        var shell = new FakeModuleShell().On(PackageModule.Phases.Read, 0, "ufw missing\n");

        var result = await Module.ExecuteAsync(Args(("name", "ufw"), ("update_cache", "true")), ModuleTestArgs.Expand(), shell, true, Ct);

        Assert.True(result.Changed);
        Assert.Equal("install: ufw", result.Diff);
        Assert.Equal([PackageModule.Phases.Read], shell.Phases);
    }

    [Fact]
    public async Task UpdateCache_RunsBeforeApplyOnly()
    {
        var shell = new FakeModuleShell()
            .On(PackageModule.Phases.Read, 0, "ufw missing\n").On(PackageModule.Phases.Read, 0, "ufw installed\n")
            .On(PackageModule.Phases.Update, 0).On(PackageModule.Phases.Apply, 0);

        await Module.ExecuteAsync(Args(("name", "ufw"), ("update_cache", true)), ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.Equal([PackageModule.Phases.Read, PackageModule.Phases.Update, PackageModule.Phases.Apply, PackageModule.Phases.Read], shell.Phases);
    }

    [Theory]
    [InlineData("curl; rm -rf /")]
    [InlineData("--allow-unauthenticated")]
    [InlineData("$(id)")]
    [InlineData("`id`")]
    [InlineData("curl\nwget")]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task HostileNameFromInput_FailsBeforeAnyCommand(string name)
    {
        var shell = new FakeModuleShell();

        await Assert.ThrowsAsync<ModuleFailedException>(() => Module.ExecuteAsync(Args(("name", "$TIMEOPS_INPUT_P")),
            ModuleTestArgs.Expand(("TIMEOPS_INPUT_P", name)), shell, false, Ct));

        Assert.Empty(shell.Calls);
    }

    [Fact]
    public async Task Absent_RemovesInstalled()
    {
        var shell = new FakeModuleShell()
            .On(PackageModule.Phases.Read, 0, "nano installed\n").On(PackageModule.Phases.Read, 0, "nano missing\n")
            .On(PackageModule.Phases.Apply, 0);

        var result = await Module.ExecuteAsync(Args(("name", "nano"), ("state", "absent")), ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.Equal("remove: nano", result.Diff);
        Assert.Equal(PackageModule.StateAbsent, shell.Calls.Single(c => c.Phase == PackageModule.Phases.Apply).Env[PackageModule.StateVariable]);
    }

    [Fact]
    public void BadState_IsAParseError() =>
        Assert.Throws<Profiles.ProfileFormatException>(() => Args(("name", "x"), ("state", "latest")));

    [Fact]
    public async Task AptCommands_WaitForTheDpkgLock()
    {
        var shell = new FakeModuleShell()
            .On(PackageModule.Phases.Read, 0, "ufw missing\n").On(PackageModule.Phases.Read, 0, "ufw installed\n")
            .On(PackageModule.Phases.Update, 0).On(PackageModule.Phases.Apply, 0);

        await Module.ExecuteAsync(Args(("name", "ufw"), ("update_cache", true)), ModuleTestArgs.Expand(), shell, false, Ct);

        // A fresh cloud VM's unattended-upgrades holds the lock right after boot: wait instead of failing at once.
        Assert.All(shell.Calls.Where(c => c.Phase != PackageModule.Phases.Read),
            c => Assert.Contains("DPkg::Lock::Timeout=300", c.Script, StringComparison.Ordinal));
    }
}
