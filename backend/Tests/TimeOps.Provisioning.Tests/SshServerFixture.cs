using System.Diagnostics;
using TimeOps.Provisioning.Ssh;
using Xunit;

namespace TimeOps.Provisioning.Tests;

/// <summary>
/// One real OpenSSH server in a container, shared by <see cref="RealSftpTests"/> and <see cref="RealSshTests"/> through
/// <see cref="SshServerCollection"/> (<c>TIMEOPS_SFTP_E2E=1</c>, needs Docker): OpenSSH is installed once, not once per test.
/// Each test calls <see cref="ResetAsync"/> first, so no test sees what another one left behind.
/// </summary>
public sealed class SshServerFixture : IAsyncLifetime
{
    public const string EnableVariable = "TIMEOPS_SFTP_E2E";
    public const string User = "deploy";
    public const string Home = "/home/deploy";

    private const string Image = "alpine:3.21";
    private const string Password = "Sftp-Passw0rd!";
    public const string ConfigPath = "/etc/ssh/sshd_config";
    private const string Config = ConfigPath;
    private const string Restarted = "restarted";
    private const int MaxAttempts = 60;

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private string? _container;

    public static bool Enabled => Environment.GetEnvironmentVariable(EnableVariable) == "1";

    public SshTarget Target { get; private set; } = null!;

    public string Fingerprint { get; private set; } = "";

    public async ValueTask InitializeAsync()
    {
        if (!Enabled) return;
        // Alpine turns TCP forwarding off; RealSshTests forwards a port, as TimeOps does to reach the k3s API.
        var start = $"apk add --no-cache openssh >/dev/null && ssh-keygen -A >/dev/null"
            + $" && sed -i '/^AllowTcpForwarding/d' {Config} && sed -i '1i AllowTcpForwarding yes' {Config} && cp {Config} {Config}.orig"
            + $" && adduser -D {User} && echo '{User}:{Password}' | chpasswd && exec /usr/sbin/sshd -D -e";
        _container = (await DockerAsync("run", "-d", "--rm", "-p", "127.0.0.1::22", Image, "sh", "-c", start)).Trim();
        var port = int.Parse((await DockerAsync("port", _container, "22")).Trim().Split(':')[^1]);
        Target = new SshTarget("127.0.0.1", port, User, new PasswordAuth(Password));
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await using var shell = await new SshNetConnector().ConnectAsync(Target, null, Timeout, CancellationToken.None);
                Fingerprint = shell.HostKey.Fingerprint;
                return;
            }
            catch (SshConnectException) when (attempt < MaxAttempts)
            {
                await Task.Delay(500);
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null) await DockerAsync("rm", "-f", _container);
    }

    /// <summary>
    /// Empties the login user's home (authorized keys included) and <c>/srv/app</c>, and puts the server's configuration back (then waits until SFTP
    /// answers again), so each test starts from the same server.
    /// </summary>
    public async Task ResetAsync()
    {
        var output = await RootAsync($"rm -rf {Home}/* {Home}/.[!.]* /srv/app;"
            + $" if ! cmp -s {Config}.orig {Config}; then cp {Config}.orig {Config}; kill -HUP 1; echo {Restarted}; fi");
        if (!output.Contains(Restarted, StringComparison.Ordinal)) return;
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                // An SFTP session, not only SSH: until sshd has reloaded, it still answers without the subsystem.
                await using var sftp = await new SshNetSftpConnector().ConnectAsync(Target, Fingerprint, Timeout, Timeout, CancellationToken.None);
                return;
            }
            catch (Exception e) when ((e is SshConnectException or SftpOperationException) && attempt < MaxAttempts)
            {
                await Task.Delay(500);
            }
        }
    }

    /// <summary>Runs a script as root on the server and returns its output.</summary>
    public Task<string> RootAsync(string script) => DockerAsync("exec", _container!, "sh", "-c", script);

    /// <summary>Runs a script as the login user in its home and returns its output.</summary>
    public Task<string> UserAsync(string script) => DockerAsync("exec", "-u", User, "-w", Home, _container!, "sh", "-c", script);

    private static async Task<string> DockerAsync(params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("docker", arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var error = process.StandardError.ReadToEndAsync();
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, $"docker {arguments[0]}: {await error}");
        return output;
    }
}

/// <summary>The tests that use the real SSH server: one server for all of them, and they run one after another.</summary>
[CollectionDefinition(Name)]
public sealed class SshServerCollection : ICollectionFixture<SshServerFixture>
{
    public const string Name = "Real SSH server";
}
