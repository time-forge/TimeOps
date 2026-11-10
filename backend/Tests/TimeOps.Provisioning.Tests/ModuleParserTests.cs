using TimeOps.Provisioning.Profiles;
using Xunit;

namespace TimeOps.Provisioning.Tests;

public sealed class ModuleParserTests
{
    private static Profile Parse(string steps) => ProfileParser.Parse($"""
        apiVersion: timeops/v1
        kind: Profile
        metadata: {"{"} name: t {"}"}
        spec:
          steps:
        {steps}
        """, "t.yaml");

    private static string Error(string steps) => Assert.Throws<ProfileFormatException>(() => Parse(steps)).Message;

    [Fact]
    public void ModuleStep_Parses()
    {
        var step = Assert.Single(Parse("    - { name: S, module: { shell: { cmd: uptime } }, changedWhen: false, retries: 3, delaySeconds: 2 }").Steps);

        Assert.Equal("shell", step.Module!.Module.Name);
        Assert.True(step.ChangedWhenFalse);
        Assert.Equal(3, step.Retries);
        Assert.Equal(2, step.DelaySeconds);
    }

    [Fact]
    public void ModuleWithCheck_IsRejected() =>
        Assert.Contains("spec.steps[0] cannot combine module with check/run",
            Error("    - { name: S, check: x, module: { shell: { cmd: y } } }"), StringComparison.Ordinal);

    [Fact]
    public void TwoModulesInOneStep_IsRejected() =>
        Assert.Contains("spec.steps[0].module", Error("    - { name: S, module: { shell: { cmd: y }, copy: { dest: /a, content: b } } }"),
            StringComparison.Ordinal);

    [Fact]
    public void UnknownModule_IsRejected() =>
        Assert.Contains("spec.steps[0].module 'nope' is not a module", Error("    - { name: S, module: { nope: { a: 1 } } }"),
            StringComparison.Ordinal);

    [Fact]
    public void UnknownModuleArgument_IsRejectedWithItsPath() =>
        Assert.Contains("spec.steps[0].module.shell.foo", Error("    - { name: S, module: { shell: { cmd: x, foo: 1 } } }"),
            StringComparison.Ordinal);

    [Fact]
    public void Retries_OutOfRange_IsRejected() =>
        Assert.Contains("spec.steps[0].retries", Error("    - { name: S, run: x, retries: 101 }"), StringComparison.Ordinal);

    [Fact]
    public void DelaySeconds_OutOfRange_IsRejected() =>
        Assert.Contains("spec.steps[0].delaySeconds", Error("    - { name: S, run: x, delaySeconds: 0 }"), StringComparison.Ordinal);

    [Fact]
    public void Defaults_NoRetriesFiveSecondDelay()
    {
        var step = Assert.Single(Parse("    - { name: S, run: x }").Steps);

        Assert.Equal(0, step.Retries);
        Assert.Equal(5, step.DelaySeconds);
        Assert.False(step.ChangedWhenFalse);
        Assert.Null(step.Module);
    }
}
