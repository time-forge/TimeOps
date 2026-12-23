using TimeOps.Provisioning.Modules;
using TimeOps.Provisioning.Profiles;
using Xunit;

namespace TimeOps.Provisioning.Tests;

public sealed class BuiltInProfileTests
{
    private static readonly ProfileCatalog Catalog = ProfileCatalog.LoadBuiltIns();

    private static string? ModuleOf(ProfileStep step) => step.Module?.Module.Name;

    private const string AptMarkHold = "apt-mark -o DPkg::Lock::Timeout=300 hold ";

    [Fact]
    public void BuiltIns_AptCallsThatTakeTheDpkgLock_WaitForIt()
    {
        // A fresh cloud VM's unattended-upgrades holds the dpkg lock right after boot: apt-get and apt-mark (un)hold
        // must wait for it (as PackageModule does) instead of failing at once with exit 100.
        var scripts = Catalog.All
            .SelectMany(p => p.Steps.Select(s => (Profile: p.Name, Step: s.Name, Text: string.Join('\n',
                s.Check ?? string.Empty,
                s.Run ?? string.Empty,
                (s.Module?.Args as ShellModule.Args)?.Cmd ?? string.Empty))));

        var calls = scripts
            .SelectMany(x => System.Text.RegularExpressions.Regex.Matches(x.Text, @"\bapt-(?:get|mark)\b[^\n|;&]*")
                .Select(m => (x.Profile, x.Step, Call: m.Value)))
            .Where(c => !c.Call.Contains("showhold", StringComparison.Ordinal))
            .ToArray();

        Assert.NotEmpty(calls);
        Assert.All(calls, c => Assert.True(
            c.Call.Contains("-o DPkg::Lock::Timeout=300", StringComparison.Ordinal),
            $"{c.Profile} / {c.Step}: `{c.Call.Trim()}` does not wait for the dpkg lock"));
    }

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

    [Fact]
    public void HelmCli_PinsAVersion_ChecksBeforeInstalling()
    {
        var profile = Catalog.Find("helm-cli")!;

        Assert.Equal("v4.3.3", profile.Inputs.Single(i => i.Name == "version").Default);
        Assert.Equal([PackageModule.ModuleName, null], profile.Steps.Select(ModuleOf));
        Assert.NotNull(profile.Steps[1].Check);
        Assert.Contains("sha256sum -c", profile.Steps[1].Run, StringComparison.Ordinal);
        Assert.All(profile.Steps, s => Assert.True(s.Become));
    }

    [Fact]
    public void Docker_PinsAVersion_ChecksTheKey_KeepsPodTrafficOnKubernetesNodes_AndSetsSmallAddressPools()
    {
        var profile = Catalog.Find("docker")!;
        var steps = profile.Steps;

        Assert.Equal("29.10.1", profile.Inputs.Single(i => i.Name == "version").Default);
        Assert.Equal("10.200.0.0/16", profile.Inputs.Single(i => i.Name == "address_pool").Default);
        Assert.Equal([PackageModule.ModuleName, null, null, null, null, null, ShellModule.ModuleName], steps.Select(ModuleOf));
        Assert.Contains("ip-forward-no-drop", steps[1].Run, StringComparison.Ordinal);
        Assert.Contains("/var/lib/kubelet", steps[1].Check, StringComparison.Ordinal);
        Assert.Contains("default-address-pools", steps[2].Check, StringComparison.Ordinal);
        Assert.Contains("setdefault(\"default-address-pools\"", steps[2].Run, StringComparison.Ordinal);
        Assert.Contains("docker ps -q", steps[2].Run, StringComparison.Ordinal);
        Assert.Contains("9DC858229FC7DD38854AE2D88D81803C0EBFCD88", steps[3].Run, StringComparison.Ordinal);
        Assert.Contains(AptMarkHold, steps[4].Run, StringComparison.Ordinal);
        Assert.All(steps.Skip(1).Take(5), s => Assert.NotNull(s.Check));
        Assert.True(steps[^1].ChangedWhenFalse);
        Assert.All(steps, s => Assert.True(s.Become));
    }

    [Fact]
    public void DockerUninstall_IsIdempotent_KeepsDataByDefault_AndVerifies()
    {
        var profile = Catalog.Find("docker-uninstall")!;
        var steps = profile.Steps;

        Assert.Equal("false", profile.Inputs.Single(i => i.Name == "delete_data").Default);
        var packages = steps.Single(s => ModuleOf(s) == PackageModule.ModuleName);
        Assert.False(((PackageModule.Args)packages.Module!.Args).Present);
        var wipe = steps.Single(s => s.Run?.Contains("/var/lib/docker", StringComparison.Ordinal) == true);
        Assert.Contains("TIMEOPS_INPUT_DELETE_DATA", wipe.Check, StringComparison.Ordinal);
        Assert.DoesNotContain(steps, s => (s.Run ?? string.Empty).Contains("rancher", StringComparison.Ordinal));
        Assert.True(steps[^1].ChangedWhenFalse);
        Assert.All(steps, s => Assert.True(s.Become));
    }

    [Fact]
    public void DockerUninstall_UnholdsEveryHeldPackageItRemoves_OnlyWhenHeld()
    {
        // apt refuses to remove a held package ("Held packages were changed and -y was used ..."), and apt-mark fails
        // on a name it does not know (docker-ce on a docker.io install): unhold only what `apt-mark showhold` lists.
        var held = Catalog.Find("docker")!.Steps
            .SelectMany(s => (s.Run ?? string.Empty).Split('\n'))
            .Select(l => l.Trim())
            .Where(l => l.StartsWith(AptMarkHold, StringComparison.Ordinal))
            .SelectMany(l => l[AptMarkHold.Length..].Split(' ').TakeWhile(w => !w.StartsWith('>')))
            .ToArray();
        var steps = Catalog.Find("docker-uninstall")!.Steps;
        var unhold = ((ShellModule.Args)steps.Single(s => s.Name == "Release the version pin").Module!.Args).Cmd;
        var pattern = System.Text.RegularExpressions.Regex.Match(unhold, "grep -xE '([^']+)'").Groups[1].Value;
        var removed = ((PackageModule.Args)steps.Single(s => ModuleOf(s) == PackageModule.ModuleName).Module!.Args).Names;

        Assert.StartsWith("apt-mark showhold", unhold, StringComparison.Ordinal);
        Assert.Contains("xargs -r apt-mark -o DPkg::Lock::Timeout=300 unhold", unhold, StringComparison.Ordinal);
        Assert.NotEmpty(held);
        Assert.All(held, p => Assert.Contains(p, removed));
        Assert.All(removed, p => Assert.Matches($"^(?:{pattern})$", p));
    }

    [Fact]
    public void HelmCliUninstall_IsIdempotent_KeepsReleases_AndVerifies()
    {
        var steps = Catalog.Find("helm-cli-uninstall")!.Steps;

        Assert.All(steps, s => Assert.Equal(ShellModule.ModuleName, ModuleOf(s)));
        Assert.Equal("/usr/local/bin/helm", ((ShellModule.Args)steps[0].Module!.Args).Removes);
        Assert.All(steps.Take(steps.Count - 1), s => Assert.NotNull(((ShellModule.Args)s.Module!.Args).Removes));
        Assert.True(steps[^1].ChangedWhenFalse);
        Assert.DoesNotContain(steps, s => ((ShellModule.Args)s.Module!.Args).Cmd.Contains("helm uninstall", StringComparison.Ordinal));
        Assert.All(steps, s => Assert.True(s.Become));
    }
}
