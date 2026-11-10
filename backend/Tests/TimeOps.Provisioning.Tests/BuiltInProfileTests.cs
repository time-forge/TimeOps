using TimeOps.Provisioning.Modules;
using TimeOps.Provisioning.Profiles;
using Xunit;

namespace TimeOps.Provisioning.Tests;

public sealed class BuiltInProfileTests
{
    private static readonly ProfileCatalog Catalog = ProfileCatalog.LoadBuiltIns();

    private static string? ModuleOf(ProfileStep step) => step.Module?.Module.Name;

    [Fact]
    public void Hello_UsesCopyAndShellModules()
    {
        var steps = Catalog.Find("hello")!.Steps;

        Assert.Equal([ShellModule.ModuleName, CopyModule.ModuleName, ShellModule.ModuleName, ShellModule.ModuleName], steps.Select(ModuleOf));
        Assert.Equal("uptime_seconds", steps[2].Output);
        Assert.True(steps[0].ChangedWhenFalse && steps[2].ChangedWhenFalse && steps[3].ChangedWhenFalse);
    }

    [Fact]
    public void Base_UsesPackageAndUfwModules()
    {
        var steps = Catalog.Find("base")!.Steps;

        Assert.Equal([PackageModule.ModuleName, UfwModule.ModuleName, UfwModule.ModuleName], steps.Select(ModuleOf));
        Assert.True(steps[2].VerifyConnectivity);
        Assert.All(steps, s => Assert.True(s.Become));
    }

    [Fact]
    public void K3sServer_WaitStepRetries60Every5s_TokenStaysSensitive()
    {
        var steps = Catalog.Find("k3s-server")!.Steps;

        Assert.Null(ModuleOf(steps[0])); // firewall stays shell: a no-op without ufw
        Assert.Null(ModuleOf(steps[1])); // install: shell check/run
        Assert.Equal(ShellModule.ModuleName, ModuleOf(steps[2]));
        Assert.Equal(60, steps[2].Retries);
        Assert.Equal(5, steps[2].DelaySeconds);
        Assert.True(steps[3].Sensitive && steps[3].ChangedWhenFalse);
        Assert.Equal("node_token", steps[3].Output);
    }

    [Fact]
    public void K3sUninstall_IsIdempotent_ClosesTheApiPort_AndVerifies()
    {
        var steps = Catalog.Find("k3s-uninstall")!.Steps;

        Assert.Equal([ShellModule.ModuleName, ShellModule.ModuleName, UfwModule.ModuleName, ShellModule.ModuleName], steps.Select(ModuleOf));
        Assert.Equal("/usr/local/bin/k3s-uninstall.sh", ((ShellModule.Args)steps[0].Module!.Args).Removes);
        Assert.Equal("/usr/local/bin/k3s-agent-uninstall.sh", ((ShellModule.Args)steps[1].Module!.Args).Removes);
        Assert.True(((UfwModule.Args)steps[2].Module!.Args).Delete);
        Assert.True(steps[3].ChangedWhenFalse);
        Assert.All(steps, s => Assert.True(s.Become));
    }
}
