using System.Security.Cryptography;
using System.Text;
using TimeOps.Provisioning.Modules;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Provisioning.Tests;

public sealed class CopyModuleTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly CopyModule Module = new();

    private static object Args(params (string, object?)[] values) => Module.ParseArgs(ModuleTestArgs.Of(CopyModule.ModuleName, values));

    /// <summary>Content travels base64 (shell command substitution would drop trailing newlines).</summary>
    private static string Decode(string base64) => Encoding.UTF8.GetString(Convert.FromBase64String(base64));

    private static string Sha(string content) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    [Fact]
    public async Task Missing_Creates_AndVerifies()
    {
        var shell = new FakeModuleShell()
            .On(CopyModule.Phases.Read, 0, "missing\n").On(CopyModule.Phases.Read, 0, $"{Sha("hi\n")} 644\n").On(CopyModule.Phases.Apply, 0);

        var result = await Module.ExecuteAsync(Args(("content", "hi\n"), ("dest", "/tmp/f"), ("mode", "0644")), ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.True(result.Changed);
        Assert.Equal("create /tmp/f", result.Diff);
        var apply = shell.Calls.Single(c => c.Phase == CopyModule.Phases.Apply);
        Assert.Equal("hi\n", Decode(apply.Env[CopyModule.ContentVariable]));
        Assert.Equal("/tmp/f", apply.Env[CopyModule.DestVariable]);
        Assert.Equal("644", apply.Env[CopyModule.ModeVariable]);
    }

    [Fact]
    public async Task SameContentAndMode_NotChanged()
    {
        var shell = new FakeModuleShell().On(CopyModule.Phases.Read, 0, $"{Sha("hi\n")} 644\n");

        var result = await Module.ExecuteAsync(Args(("content", "hi\n"), ("dest", "/tmp/f"), ("mode", "644")), ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.False(result.Changed);
        Assert.DoesNotContain(CopyModule.Phases.Apply, shell.Phases);
    }

    [Fact]
    public async Task ContentDiffers_UpdatesContent()
    {
        var shell = new FakeModuleShell()
            .On(CopyModule.Phases.Read, 0, $"{Sha("old")} 644\n").On(CopyModule.Phases.Read, 0, $"{Sha("new")} 644\n").On(CopyModule.Phases.Apply, 0);

        var result = await Module.ExecuteAsync(Args(("content", "new"), ("dest", "/tmp/f")), ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.Equal("update /tmp/f (content)", result.Diff);
    }

    [Fact]
    public async Task ModeDiffers_UpdatesMode()
    {
        var shell = new FakeModuleShell()
            .On(CopyModule.Phases.Read, 0, $"{Sha("x")} 600\n").On(CopyModule.Phases.Read, 0, $"{Sha("x")} 644\n").On(CopyModule.Phases.Apply, 0);

        var result = await Module.ExecuteAsync(Args(("content", "x"), ("dest", "/tmp/f"), ("mode", "0644")), ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.Equal("update /tmp/f (mode)", result.Diff);
    }

    [Fact]
    public async Task Content_KeepsShellTextVerbatim_AndExpandsOnlyTimeOpsReferences()
    {
        const string content = "$HOME $(id) 'q' \"d\" tiếng $TIMEOPS_INPUT_M\n";
        var shell = new FakeModuleShell().On(CopyModule.Phases.Read, 0, "missing\n")
            .On(CopyModule.Phases.Read, 0, $"{Sha("$HOME $(id) 'q' \"d\" tiếng hi\n")} 644\n").On(CopyModule.Phases.Apply, 0);

        await Module.ExecuteAsync(Args(("content", content), ("dest", "/tmp/f")), ModuleTestArgs.Expand(("TIMEOPS_INPUT_M", "hi")), shell, false, Ct);

        Assert.Equal("$HOME $(id) 'q' \"d\" tiếng hi\n", Decode(shell.Calls.Single(c => c.Phase == CopyModule.Phases.Apply).Env[CopyModule.ContentVariable]));
    }

    [Fact]
    public async Task StillDifferentAfterApply_Fails()
    {
        var shell = new FakeModuleShell().On(CopyModule.Phases.Read, 0, "missing\n").On(CopyModule.Phases.Apply, 0);

        await Assert.ThrowsAsync<ModuleFailedException>(() =>
            Module.ExecuteAsync(Args(("content", "x"), ("dest", "/tmp/f")), ModuleTestArgs.Expand(), shell, false, Ct));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Plan_Missing_WouldCreate_NoApply_DiffWithoutContent()
    {
        var shell = new FakeModuleShell().On(CopyModule.Phases.Read, 0, "missing\n");

        var result = await Module.ExecuteAsync(Args(("content", "top-secret"), ("dest", "/tmp/f")), ModuleTestArgs.Expand(), shell, true, Ct);

        Assert.True(result.Changed);
        Assert.DoesNotContain("top-secret", result.Diff, StringComparison.Ordinal);
        Assert.Equal([CopyModule.Phases.Read], shell.Phases);
    }

    [Fact]
    public async Task RelativeDest_Fails() =>
        await Assert.ThrowsAsync<ModuleFailedException>(() =>
            Module.ExecuteAsync(Args(("content", "x"), ("dest", "etc/x")), ModuleTestArgs.Expand(), new FakeModuleShell(), false, Ct));

    [Fact]
    public void BadMode_IsAParseError() =>
        Assert.Throws<Profiles.ProfileFormatException>(() => Args(("content", "x"), ("dest", "/a"), ("mode", "rwx")));

    [Fact]
    public async Task NonAsciiContent_OverByteLimit_FailsBeforeAnyCommand()
    {
        var shell = new FakeModuleShell();
        var content = new string('ü', 40_000); // 40k chars but 80k UTF-8 bytes: its base64 would exceed the env limit

        await Assert.ThrowsAsync<ModuleFailedException>(() =>
            Module.ExecuteAsync(Args(("content", content), ("dest", "/tmp/f")), ModuleTestArgs.Expand(), shell, false, Ct));

        Assert.Empty(shell.Calls);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task NewFileWithoutMode_IsPrivate600()
    {
        var shell = new FakeModuleShell().On(CopyModule.Phases.Read, 0, "missing\n")
            .On(CopyModule.Phases.Read, 0, $"{Sha("s3cret")} 600\n").On(CopyModule.Phases.Apply, 0);

        await Module.ExecuteAsync(Args(("content", "s3cret"), ("dest", "/etc/app/token")), ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.Equal("600", shell.Calls.Single(c => c.Phase == CopyModule.Phases.Apply).Env[CopyModule.ModeVariable]);
    }

    [Fact]
    public async Task ExistingFileWithoutMode_KeepsItsMode()
    {
        var shell = new FakeModuleShell().On(CopyModule.Phases.Read, 0, $"{Sha("old")} 640\n")
            .On(CopyModule.Phases.Read, 0, $"{Sha("new")} 640\n").On(CopyModule.Phases.Apply, 0);

        await Module.ExecuteAsync(Args(("content", "new"), ("dest", "/etc/app/conf")), ModuleTestArgs.Expand(), shell, false, Ct);

        Assert.Equal("640", shell.Calls.Single(c => c.Phase == CopyModule.Phases.Apply).Env[CopyModule.ModeVariable]);
    }
}
