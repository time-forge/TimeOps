using System.Collections.Concurrent;
using System.Text;
using TimeOps.Provisioning.Ssh;

namespace TimeOps.IntegrationTests.Infrastructure.Fakes;

/// <summary>
/// Scripted SSH (no network). Behaviour by host name: <c>unreachable.*</c>, <c>timeout.*</c>, <c>bsd.*</c> (not Linux),
/// <c>alpine.*</c> (Linux, unsupported distribution); password <see cref="WrongPassword"/> fails authentication.
/// Every host presents <see cref="FingerprintOf"/> unless a test changes it with <see cref="RotateHostKey"/>.
/// </summary>
public sealed class FakeSshConnector : ISshConnector
{
    public const string WrongPassword = "wrong";
    public const string HostKeyAlgorithm = "ssh-ed25519";
    public const long MemoryTotalKib = 8_000_000;

    private readonly ConcurrentDictionary<string, string> _hostKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, int> _metricsFailures = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, Func<Task>> _onRun = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Exception> _runFailures = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Every connection attempt, for assertions ("no SSH on rename").</summary>
    public ConcurrentQueue<SshTarget> Connections { get; } = new();

    /// <summary>Every attempt with the fingerprint the caller required (null = accepted any key).</summary>
    public ConcurrentQueue<(SshTarget Target, string? ExpectedFingerprint)> Attempts { get; } = new();

    /// <summary>Runs <paramref name="action"/> while the next command on <paramref name="host"/> executes (races).</summary>
    public void DuringNextRun(string host, Func<Task> action) => _onRun[host] = action;

    /// <summary>The next command on <paramref name="host"/> throws (connection dropped, unexpected library error).</summary>
    public void FailNextRun(string host, Exception error) => _runFailures[host] = error;

    public static string FingerprintOf(string host) =>
        "SHA256:" + Convert.ToBase64String(Encoding.UTF8.GetBytes("key-of-" + host.ToLowerInvariant())).TrimEnd('=');

    public string CurrentFingerprint(string host) => _hostKeys.GetValueOrDefault(host, FingerprintOf(host));

    /// <summary>The machine at <paramref name="host"/> now presents a different host key.</summary>
    public string RotateHostKey(string host) => _hostKeys[host] = FingerprintOf(host + "-rotated");

    /// <summary>The next metrics read on <paramref name="host"/> prints garbage.</summary>
    public void BreakMetricsOnce(string host) => _metricsFailures[host] = 1;

    public Task<IRemoteShell> ConnectAsync(SshTarget target, string? expectedFingerprint, TimeSpan timeout, CancellationToken ct)
    {
        Connections.Enqueue(target);
        Attempts.Enqueue((target, expectedFingerprint));
        var host = target.Host;
        var presented = new HostKeyInfo(HostKeyAlgorithm, CurrentFingerprint(host));

        if (host.StartsWith("unreachable.", StringComparison.OrdinalIgnoreCase))
            throw new SshConnectException(SshFailure.Unreachable, "The server could not be reached. No route to host.");
        if (host.StartsWith("timeout.", StringComparison.OrdinalIgnoreCase))
            throw new SshConnectException(SshFailure.Timeout, "The server did not answer in time.");
        if (expectedFingerprint is not null && expectedFingerprint != presented.Fingerprint)
            throw new SshConnectException(SshFailure.HostKeyMismatch, "The server's host key does not match the trusted key.", presented);
        if (target.Auth is PasswordAuth { Password: WrongPassword })
            throw new SshConnectException(SshFailure.AuthFailed, "Authentication failed.", presented);
        if (target.Auth is PrivateKeyAuth key)
            SshKeyInspector.Inspect(key.PrivateKey, key.Passphrase); // invalid keys fail like the real connector

        return Task.FromResult<IRemoteShell>(new Shell(this, host, presented));
    }

    private sealed class Shell(FakeSshConnector owner, string host, HostKeyInfo hostKey) : IRemoteShell
    {
        public HostKeyInfo HostKey { get; } = hostKey;

        public async Task<CommandResult> RunAsync(string command, TimeSpan timeout, CancellationToken ct)
        {
            if (owner._onRun.TryRemove(host, out var action)) await action();
            if (owner._runFailures.TryRemove(host, out var failure)) throw failure;
            var script = Encoding.UTF8.GetString(Convert.FromBase64String(command.Split(' ')[1]));
            var output = script.Contains("uname_s", StringComparison.Ordinal) ? Facts(host) : Metrics();
            return new CommandResult(0, output, "");
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private string Metrics() =>
            owner._metricsFailures.TryRemove(host, out _)
                ? "permission denied"
                : $"""
                   cpu_a=cpu  1000 0 1000 7000 1000 0 0 0 0 0
                   cpu_b=cpu  1150 0 1100 7700 1050 0 0 0 0 0
                   loadavg=0.52 0.41 0.30 2/345 6789
                   mem_total_kb={MemoryTotalKib}
                   mem_available_kb=6000000
                   disk_total_kb=100000000
                   disk_used_kb=25000000
                   uptime=93784.21 300000.00
                   mount=/dev/sda1 / ext4 rw 0 0
                   mount=/dev/sdb1 /var/lib/rancher xfs rw 0 0
                   mount=tmpfs /run tmpfs rw 0 0
                   df=/dev/sda1|100000000|25000000|/
                   df=/dev/sdb1|200000000|170000000|/var/lib/rancher
                   df=tmpfs|800000|1000|/run
                   """;

        private static string Facts(string host)
        {
            var (kernel, osId, osName) = host.Split('.')[0].ToLowerInvariant() switch
            {
                "bsd" => ("FreeBSD", "", ""),
                "alpine" => ("Linux", "alpine", "Alpine Linux"),
                _ => ("Linux", "ubuntu", "Ubuntu"),
            };
            return $"""
                    uname_s={kernel}
                    uname_m=x86_64
                    kernel=6.8.0-45-generic
                    hostname={host.Split('.')[0]}
                    os_id={osId}
                    os_name={osName}
                    os_version=24.04
                    cpu_model=AMD EPYC 7B13
                    cpu_cores=4
                    mem_total_kb={MemoryTotalKib}
                    disk_total_kb=100000000
                    k3s=
                    docker=Docker version 27.3.1, build ce12230
                    disk=sda|102400000000|0|QEMU HARDDISK
                    part=sda|sda1|102398951424
                    disk=sdb|214748364800|1|
                    part=sdb|sdb1|214747316224
                    disk=sdc|80530636800|0|
                    mount=/dev/sda1|/|ext4
                    mount=/dev/sdb1|/var/lib/rancher|xfs
                    """;
        }
    }
}
