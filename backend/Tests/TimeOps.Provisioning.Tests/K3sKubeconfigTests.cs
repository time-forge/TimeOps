using System.Text;
using TimeOps.Provisioning.Ssh;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Provisioning.Tests;

public sealed class K3sKubeconfigTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class OneCommandShell(int exit, string stdout, string stderr) : IRemoteShell
    {
        public string? Command { get; private set; }
        public HostKeyInfo HostKey { get; } = new("ssh-ed25519", "SHA256:test");

        public Task<CommandResult> RunAsync(string command, TimeSpan timeout, CancellationToken ct)
        {
            Command = command;
            return Task.FromResult(new CommandResult(exit, stdout, stderr));
        }

        public Task<int> RunStreamingAsync(string command, string? stdin, TimeSpan timeout, Action<string, bool> onLine, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<ITerminalSession> OpenTerminalAsync(TerminalSize size, CancellationToken ct) => throw new NotSupportedException();

        public Task<ILocalForward> ForwardLocalAsync(string remoteHost, int remotePort, CancellationToken ct) => throw new NotSupportedException();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    [Fact]
    public async Task Read_RunsFixedScriptWithSudo_ReturnsYaml()
    {
        var shell = new OneCommandShell(0, "apiVersion: v1\nkind: Config\n", "");

        var yaml = await K3sKubeconfig.ReadAsync(shell, TimeSpan.FromSeconds(10), Ct);

        Assert.Equal("apiVersion: v1\nkind: Config\n", yaml);
        Assert.EndsWith("| base64 -d | sudo -n sh", shell.Command, StringComparison.Ordinal);
        var script = Encoding.UTF8.GetString(Convert.FromBase64String(shell.Command!.Split(' ')[1]));
        Assert.Contains(K3sKubeconfig.Path, script, StringComparison.Ordinal);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Read_SudoFails_ThrowsWithoutOutput()
    {
        var shell = new OneCommandShell(1, "secret-ish", "sudo: a password is required");

        var error = await Assert.ThrowsAsync<KubeconfigUnreadableException>(() => K3sKubeconfig.ReadAsync(shell, TimeSpan.FromSeconds(10), Ct));

        Assert.Contains("sudo: a password is required", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-ish", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Read_WithoutSudo_RunsPlainSh()
    {
        var shell = new OneCommandShell(0, "apiVersion: v1\n", "");

        await K3sKubeconfig.ReadAsync(shell, TimeSpan.FromSeconds(10), Ct, useSudo: false);

        Assert.EndsWith("| base64 -d | sh", shell.Command, StringComparison.Ordinal);
    }
}
