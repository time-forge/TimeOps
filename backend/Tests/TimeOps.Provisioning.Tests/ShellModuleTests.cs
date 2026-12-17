using TimeOps.Provisioning.Modules;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Provisioning.Tests;

public sealed class ShellModuleTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly ShellModule Module = new();

    private static object Args(params (string, object?)[] values) => Module.ParseArgs(ModuleTestArgs.Of(ShellModule.ModuleName, values));

    [Fact]
    public async Task Creates_PathExists_NotChangedAndNoRun()
    {
        var shell = new FakeModuleShell().On(ShellModule.Phases.Test, 0);

        var result = await Module.ExecuteAsync(Args(("cmd", "install"), ("creates", "/usr/bin/x")), ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.False(result.Changed);
        Assert.DoesNotContain(ShellModule.Phases.Run, shell.Phases);
        Assert.Equal("/usr/bin/x", shell.Calls[0].Env[ShellModule.PathVariable]);
    }

    [Fact]
    public async Task Removes_PathMissing_NotChanged()
    {
        var shell = new FakeModuleShell().On(ShellModule.Phases.Test, 1);

        var result = await Module.ExecuteAsync(Args(("cmd", "rm -f /a"), ("removes", "/a")), ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.False(result.Changed);
        Assert.DoesNotContain(ShellModule.Phases.Run, shell.Phases);
    }

    [Fact]
    public async Task PlainCommand_RunsAndReturnsOutput()
    {
        var shell = new FakeModuleShell().On(ShellModule.Phases.Run, 0, "42.5\n");

        var result = await Module.ExecuteAsync(Args(("cmd", "cut -d' ' -f1 /proc/uptime")), ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.True(result.Changed);
        Assert.Equal("42.5\n", result.Output);
        Assert.Equal("cut -d' ' -f1 /proc/uptime", shell.Calls.Single().Script);
    }

    [Fact]
    public async Task CommandFails_Throws()
    {
        var shell = new FakeModuleShell().On(ShellModule.Phases.Run, 3);

        var error = await Assert.ThrowsAsync<ModuleFailedException>(() =>
            Module.ExecuteAsync(Args(("cmd", "false")), ModuleTestArgs.Expand(), shell, false, Ct));

        Assert.Contains("3", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Plan_WithoutCreates_WouldRun()
    {
        var shell = new FakeModuleShell();

        var result = await Module.ExecuteAsync(Args(("cmd", "install")), ModuleTestArgs.Expand(), shell, true, Ct);

        Assert.True(result.WouldRun);
        Assert.Empty(shell.Calls);
    }

    [Fact]
    public async Task Plan_CreatesMissing_WouldChangeWithoutRunning()
    {
        var shell = new FakeModuleShell().On(ShellModule.Phases.Test, 1);

        var result = await Module.ExecuteAsync(Args(("cmd", "install x\nmore"), ("creates", "/usr/bin/x")), ModuleTestArgs.Expand(), shell, true, Ct);

        Assert.True(result.Changed);
        Assert.Equal("run: install x", result.Diff);
        Assert.DoesNotContain(ShellModule.Phases.Run, shell.Phases);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Cmd_IsNeverExpanded_ButPathsAre()
    {
        var shell = new FakeModuleShell().On(ShellModule.Phases.Test, 1).On(ShellModule.Phases.Run, 0);

        await Module.ExecuteAsync(Args(("cmd", "echo \"$TIMEOPS_INPUT_X\""), ("creates", "$TIMEOPS_INPUT_P")),
            ModuleTestArgs.Expand(("TIMEOPS_INPUT_X", "secret"), ("TIMEOPS_INPUT_P", "/opt/p")), shell, false, Ct);

        Assert.Equal("/opt/p", shell.Calls[0].Env[ShellModule.PathVariable]);
        Assert.Equal("echo \"$TIMEOPS_INPUT_X\"", shell.Calls[1].Script);
    }

    [Fact]
    public async Task RelativePath_Fails()
    {
        var shell = new FakeModuleShell();

        await Assert.ThrowsAsync<ModuleFailedException>(() =>
            Module.ExecuteAsync(Args(("cmd", "x"), ("creates", "rel/path")), ModuleTestArgs.Expand(), shell, false, Ct));
    }
}
