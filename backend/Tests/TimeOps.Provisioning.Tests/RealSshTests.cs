using System.Net;
using System.Net.Sockets;
using System.Text;
using TimeOps.Provisioning.Ssh;
using TimeOps.Security.Tests;
using Xunit;

namespace TimeOps.Provisioning.Tests;

/// <summary>
/// The shell side of <see cref="SshNetConnector"/> against a real OpenSSH server in a container (<c>TIMEOPS_SFTP_E2E=1</c>,
/// needs Docker): login, host key, commands, streams, the terminal and port forwarding, as the server answers them. Shares
/// the server of <see cref="RealSftpTests"/> (<see cref="SshServerFixture"/>), reset before each test.
/// </summary>
[Collection(SshServerCollection.Name)]
public sealed class RealSshTests(SshServerFixture server) : IAsyncLifetime
{
    private const string KeyFile = "id_ed25519";

    private static readonly TimeSpan Timeout = SshServerFixture.Timeout;
    private static readonly TimeSpan Short = TimeSpan.FromSeconds(1);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        Assert.SkipUnless(SshServerFixture.Enabled, $"Set {SshServerFixture.EnableVariable}=1 to run against a real SSH server in Docker.");
        await server.ResetAsync();
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private Task<IRemoteShell> ConnectAsync() => new SshNetConnector().ConnectAsync(server.Target, server.Fingerprint, Timeout, Ct);

    private static async Task<SshFailure> FailureAsync(Func<Task> action) => (await Assert.ThrowsAsync<SshConnectException>(action)).Failure;

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Connect_AnotherHostKey_IsRefused()
    {
        var error = await Assert.ThrowsAsync<SshConnectException>(() =>
            new SshNetConnector().ConnectAsync(server.Target, "SHA256:other", Timeout, Ct));

        Assert.Equal(SshFailure.HostKeyMismatch, error.Failure);
        Assert.Equal(server.Fingerprint, error.PresentedHostKey!.Fingerprint);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Connect_WrongPassword_IsAuthFailed()
    {
        var target = server.Target with { Auth = new PasswordAuth("not-the-password") };

        Assert.Equal(SshFailure.AuthFailed, await FailureAsync(() => new SshNetConnector().ConnectAsync(target, server.Fingerprint, Timeout, Ct)));
    }

    /// <summary>A server that offers only one weak algorithm of a kind: TimeOps finds nothing in common and stops.</summary>
    [Theory]
    [Trait(TestTraits.Category, TestTraits.Security)]
    [InlineData("KexAlgorithms diffie-hellman-group14-sha1")]
    [InlineData("Ciphers aes128-cbc")]
    [InlineData("Ciphers 3des-cbc")]
    [InlineData("Ciphers aes128-ctr\\nMACs hmac-sha1")]
    [InlineData("HostKeyAlgorithms ssh-rsa\\nHostKey /etc/ssh/ssh_host_rsa_key")]
    public async Task Connect_ServerOfferingOnlyWeakAlgorithms_IsRefused(string settings)
    {
        await server.RootAsync($"printf '{settings}\\n' | cat - {SshServerFixture.ConfigPath} > /tmp/c && mv /tmp/c {SshServerFixture.ConfigPath}"
            + " && kill -HUP 1 && sleep 1");

        var error = await Assert.ThrowsAsync<SshConnectException>(() => new SshNetConnector().ConnectAsync(server.Target, null, Timeout, Ct));

        Assert.Equal(SshFailure.Unreachable, error.Failure);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Connect_RsaHostKeyShorterThan2048Bits_IsRefused()
    {
        await server.RootAsync("rm -f /tmp/weak_rsa* && ssh-keygen -q -t rsa -b 1024 -N '' -f /tmp/weak_rsa"
            + $" && printf 'HostKey /tmp/weak_rsa\\n' | cat - {SshServerFixture.ConfigPath} > /tmp/c && mv /tmp/c {SshServerFixture.ConfigPath}"
            + " && kill -HUP 1 && sleep 1");

        var error = await Assert.ThrowsAsync<SshConnectException>(() => new SshNetConnector().ConnectAsync(server.Target, null, Timeout, Ct));

        Assert.Equal(SshFailure.Unreachable, error.Failure);
        Assert.Contains("2048", error.Message, StringComparison.Ordinal);
        Assert.StartsWith("rsa-sha2", error.PresentedHostKey!.Algorithm, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Connect_WithAuthorizedKey_LogsIn()
    {
        var key = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Keys", KeyFile), Ct);
        var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(key));
        await server.RootAsync($"echo {encoded} | base64 -d > /tmp/key && chmod 600 /tmp/key && mkdir -p {SshServerFixture.Home}/.ssh"
            + $" && ssh-keygen -y -f /tmp/key > {SshServerFixture.Home}/.ssh/authorized_keys && rm /tmp/key"
            + $" && chown -R {SshServerFixture.User} {SshServerFixture.Home}/.ssh && chmod 700 {SshServerFixture.Home}/.ssh");
        var target = server.Target with { Auth = new PrivateKeyAuth(key, Passphrase: null) };

        await using var shell = await new SshNetConnector().ConnectAsync(target, server.Fingerprint, Timeout, Ct);

        Assert.Equal(SshServerFixture.User, (await shell.RunAsync("id -un", Timeout, Ct)).StdOut.Trim());
    }

    [Fact]
    public async Task Connect_NothingListening_IsUnreachable()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        var target = server.Target with { Port = port };

        Assert.Equal(SshFailure.Unreachable, await FailureAsync(() => new SshNetConnector().ConnectAsync(target, server.Fingerprint, Timeout, Ct)));
    }

    [Fact]
    public async Task Run_ReturnsExitCodeAndBothOutputs()
    {
        await using var shell = await ConnectAsync();

        var result = await shell.RunAsync("echo out; echo err >&2; exit 3", Timeout, Ct);

        Assert.Equal(new CommandResult(3, "out\n", "err\n"), result);
        Assert.Equal(server.Fingerprint, shell.HostKey.Fingerprint);
    }

    [Fact]
    public async Task Run_LongerThanTheTimeout_IsTimeout()
    {
        await using var shell = await ConnectAsync();

        Assert.Equal(SshFailure.Timeout, await FailureAsync(() => shell.RunAsync("sleep 10", Short, Ct)));
    }

    [Fact]
    public async Task Run_CallerCancels_IsCancelled()
    {
        await using var shell = await ConnectAsync();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cancel.CancelAfter(TimeSpan.FromMilliseconds(300));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => shell.RunAsync("sleep 10", Timeout, cancel.Token));
    }

    [Fact]
    public async Task RunStreaming_TextInput_ReportsEachLineAndTheExitCode()
    {
        await using var shell = await ConnectAsync();
        var lines = new List<(string Line, bool IsError)>();

        var exit = await shell.RunStreamingAsync("cat; echo done >&2; exit 2", "a\nb\n", Timeout, (line, isError) =>
        {
            lock (lines) lines.Add((line, isError));
        }, Ct);

        Assert.Equal(2, exit);
        Assert.Equal([("a", false), ("b", false), ("done", true)], lines.OrderBy(l => l.IsError));
    }

    [Fact]
    public async Task RunStreaming_StreamInput_SendsAllOfIt()
    {
        var bytes = new byte[2_000_000];
        new Random(3).NextBytes(bytes);
        await using var shell = await ConnectAsync();
        var lines = new List<string>();

        var exit = await shell.RunStreamingAsync("wc -c", new MemoryStream(bytes), Timeout, (line, _) => lines.Add(line), Ct);

        Assert.Equal(0, exit);
        Assert.Equal(bytes.Length.ToString(), Assert.Single(lines).Trim());
    }

    [Fact]
    public async Task RunStreaming_LongerThanTheTimeout_IsTimeout()
    {
        await using var shell = await ConnectAsync();

        Assert.Equal(SshFailure.Timeout, await FailureAsync(() => shell.RunStreamingAsync("sleep 10", (string?)null, Short, (_, _) => { }, Ct)));
        Assert.Equal(SshFailure.Timeout, await FailureAsync(() => shell.RunStreamingAsync("sleep 10", new MemoryStream(), Short, (_, _) => { }, Ct)));
    }

    [Fact]
    public async Task RunStreaming_CallerCancels_IsCancelled()
    {
        await using var shell = await ConnectAsync();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cancel.CancelAfter(TimeSpan.FromMilliseconds(300));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            shell.RunStreamingAsync("sleep 10", (string?)null, Timeout, (_, _) => { }, cancel.Token));
    }

    [Fact]
    public async Task OpenStream_RelaysBytesBothWays_AndEndsWithItsInput()
    {
        await using var shell = await ConnectAsync();
        var stream = await shell.OpenStreamAsync("cat", Ct);

        await stream.WriteAsync("ping\n"u8.ToArray(), Ct);
        Assert.Equal("ping\n", await ReadUntilAsync(stream.ReadAsync, "ping\n"));
        Assert.Null(stream.ExitStatus);
        await stream.DisposeAsync();
        await stream.DisposeAsync();

        // The stream ended its channel only: the shell's connection still runs commands.
        Assert.Equal(0, (await shell.RunAsync("true", Timeout, Ct)).ExitCode);
    }

    [Fact]
    public async Task Terminal_RunsWhatIsTyped_AndFollowsTheWindowSize()
    {
        var shell = await ConnectAsync();
        await using var terminal = await shell.OpenTerminalAsync(new TerminalSize(80, 24), Ct);
        // The terminal owns the connection now: disposing the shell must not close it.
        await shell.DisposeAsync();

        await terminal.WriteAsync("echo term=$TERM sum=$((40+2))\n"u8.ToArray(), Ct);
        Assert.Contains("term=xterm-256color sum=42", await ReadUntilAsync(terminal.ReadAsync, "sum=42"), StringComparison.Ordinal);

        terminal.Resize(new TerminalSize(100, 40));
        await terminal.WriteAsync("stty size\n"u8.ToArray(), Ct);
        Assert.Contains("40 100", await ReadUntilAsync(terminal.ReadAsync, "40 100"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Terminal_AfterDispose_ReadsWhatArrivedThenEndOfOutput()
    {
        await using var shell = await ConnectAsync();
        var terminal = await shell.OpenTerminalAsync(new TerminalSize(80, 24), Ct);
        await terminal.DisposeAsync();
        await terminal.DisposeAsync();

        // Output that arrived before (the prompt) is still handed out; then the end, never a hang or an error.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        deadline.CancelAfter(Timeout);
        var buffer = new byte[4096];
        for (var reads = 0; await terminal.ReadAsync(buffer, deadline.Token) > 0; reads++) Assert.True(reads < 100, "The output did not end.");
    }

    [Fact]
    public async Task ForwardLocal_ReachesTheServersLoopback()
    {
        await using var shell = await ConnectAsync();
        await using var forward = await shell.ForwardLocalAsync(LocalForward.LocalHost, 22, Ct);

        // The server's own sshd on its loopback answers through the forward with its banner.
        using var client = new TcpClient();
        await client.ConnectAsync(IPAddress.Loopback, forward.LocalPort, Ct);
        var banner = new byte[64];
        var read = await client.GetStream().ReadAsync(banner, Ct);

        Assert.StartsWith("SSH-2.0-", Encoding.ASCII.GetString(banner, 0, read), StringComparison.Ordinal);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task ForwardLocal_AnotherHost_IsRefusedBeforeAnyChannel()
    {
        await using var shell = await ConnectAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => shell.ForwardLocalAsync("10.0.0.1", 22, Ct));
        Assert.Equal(0, (await shell.RunAsync("true", Timeout, Ct)).ExitCode);
    }

    /// <summary>Reads until the text holds <paramref name="marker"/>, at most for the fixture's timeout.</summary>
    private static async Task<string> ReadUntilAsync(Func<Memory<byte>, CancellationToken, ValueTask<int>> read, string marker)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        deadline.CancelAfter(Timeout);
        var text = new StringBuilder();
        var buffer = new byte[4096];
        while (!text.ToString().Contains(marker, StringComparison.Ordinal))
        {
            var count = await read(buffer, deadline.Token);
            if (count == 0) break;
            text.Append(Encoding.UTF8.GetString(buffer, 0, count));
        }
        return text.ToString();
    }
}
