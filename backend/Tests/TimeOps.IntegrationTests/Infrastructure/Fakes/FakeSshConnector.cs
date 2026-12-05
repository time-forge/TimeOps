using System.Collections.Concurrent;
using System.Text;
using TimeOps.Provisioning.Modules;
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

    /// <summary>Hosts <c>k3s.*</c> report k3s in their facts and serve the test kubeconfig; <c>nosudo.*</c> too, but reading it fails.</summary>
    public const string K3sPrefix = "k3s";
    public const string NoSudoPrefix = "nosudo";

    /// <summary>Hosts <c>badkube.*</c> report k3s but serve a kubeconfig that does not parse.</summary>
    public const string BadKubeconfigPrefix = "badkube";
    public const string K3sVersionLine = "k3s version v1.33.1+k3s1 (a1b2c3d4)";

    private static string HostPrefix(string host) => host.Split('.')[0].ToLowerInvariant();
    public const string HostKeyAlgorithm = "ssh-ed25519";
    public const long MemoryTotalKib = 8_000_000;

    private readonly ConcurrentDictionary<string, string> _hostKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, int> _metricsFailures = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, Func<Task>> _onRun = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Exception> _runFailures = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Profile scripts run (host, decoded script), for assertions.</summary>
    public ConcurrentQueue<(string Host, string Script)> Scripts { get; } = new();

    /// <summary>Hosts whose k3s kubeconfig was read (one entry per read).</summary>
    public ConcurrentQueue<string> KubeconfigReads { get; } = new();

    /// <summary>Byte streams (<c>OpenStreamAsync</c>): host, command → stream; null = not supported.</summary>
    public Func<string, string, IRemoteStream>? StreamOpener { get; set; }

    /// <summary>
    /// How profile commands answer: by default every command succeeds and echoes its last line, so `check`-less steps
    /// change and `check` steps are ok. Tests replace it to script failures or slow steps.
    /// </summary>
    public Func<string, string, (int Exit, string Output)> ProfileRunner { get; set; } =
        (_, script) => (0, "ran: " + script.Split('\n', StringSplitOptions.RemoveEmptyEntries).Last());

    /// <summary>Local port the fake forward reports (a test points a stub API at it).</summary>
    public int ForwardedLocalPort { get; set; } = 16443;

    /// <summary>Forwards opened: (host, remote host, remote port, disposed?).</summary>
    public ConcurrentQueue<FakeLocalForward> Forwards { get; } = new();

    /// <summary>Terminal sessions opened, oldest first (echo shell, see <see cref="FakeTerminal"/>).</summary>
    public ConcurrentQueue<FakeTerminal> Terminals { get; } = new();

    /// <summary>Last terminal opened per host.</summary>
    public ConcurrentDictionary<string, FakeTerminal> TerminalHosts { get; } = new(StringComparer.OrdinalIgnoreCase);

    private readonly ConcurrentDictionary<string, (TaskCompletionSource Reached, Task Release)> _terminalGates =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The next terminal opened on <paramref name="host"/> waits for <paramref name="release"/> (a slow PTY handshake);
    /// the returned task completes when the open has started waiting.
    /// </summary>
    public Task HoldNextTerminalOpen(string host, Task release)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _terminalGates[host] = (reached, release);
        return reached.Task;
    }

    private readonly ConcurrentDictionary<string, FakeMachine> _machines = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<(string Host, string Module, string Phase), int> _moduleFailures = new();

    /// <summary>Module phases run, oldest first: (host, module, phase).</summary>
    public ConcurrentQueue<(string Host, string Module, string Phase)> ModulePhases { get; } = new();

    /// <summary>The machine at <paramref name="host"/> (files, packages, firewall) as module scripts see it.</summary>
    public FakeMachine Machine(string host) => _machines.GetOrAdd(host, _ => new FakeMachine());

    /// <summary>The next <paramref name="phase"/> of <paramref name="module"/> on <paramref name="host"/> exits 1.</summary>
    public void FailModulePhase(string host, string module, string phase) => _moduleFailures[(host, module, phase)] = 1;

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

    private (int Exit, string Output) RunModule(string host, string module, string phase, string script)
    {
        ModulePhases.Enqueue((host, module, phase));
        if (_moduleFailures.TryRemove((host, module, phase), out _)) return (1, "simulated failure");
        // `shell run` is the profile's own command: answered like a shell step.
        if (module == ShellModule.ModuleName && phase == ShellModule.Phases.Run) return ProfileRunner(host, script);
        return Machine(host).Answer(module, phase, FakeMachine.Exports(script));
    }

    private sealed class Shell(FakeSshConnector owner, string host, HostKeyInfo hostKey) : IRemoteShell
    {
        public HostKeyInfo HostKey { get; } = hostKey;

        public async Task<CommandResult> RunAsync(string command, TimeSpan timeout, CancellationToken ct)
        {
            if (owner._onRun.TryRemove(host, out var action)) await action();
            if (owner._runFailures.TryRemove(host, out var failure)) throw failure;
            var script = Encoding.UTF8.GetString(Convert.FromBase64String(command.Split(' ')[1]));
            if (script.Contains(K3sKubeconfig.Path, StringComparison.Ordinal))
            {
                owner.KubeconfigReads.Enqueue(host);
                return HostPrefix(host) switch
                {
                    NoSudoPrefix => new CommandResult(1, "", "sudo: a password is required"),
                    BadKubeconfigPrefix => new CommandResult(0, "this: is: not: a kubeconfig", ""),
                    _ => new CommandResult(0, TimeOps.Kubernetes.Tests.StubKubernetesApi.Kubeconfig, ""),
                };
            }
            var output = script.Contains("uname_s", StringComparison.Ordinal) ? Facts(host) : Metrics();
            return new CommandResult(0, output, "");
        }

        public async Task<int> RunStreamingAsync(string command, string? stdin, TimeSpan timeout, Action<string, bool> onLine, CancellationToken ct)
        {
            if (owner._onRun.TryRemove(host, out var action)) await action();
            if (owner._runFailures.TryRemove(host, out var failure)) throw failure;
            ct.ThrowIfCancellationRequested();
            var script = stdin ?? throw new InvalidOperationException("Profile scripts travel on stdin.");
            owner.Scripts.Enqueue((host, script));
            var result = FakeMachine.Marker(script) is { } marker
                ? owner.RunModule(host, marker.Module, marker.Phase, script)
                : owner.ProfileRunner(host, script);
            foreach (var line in result.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries)) onLine(line, false);
            return result.Exit;
        }

        public Task<ILocalForward> ForwardLocalAsync(string remoteHost, int remotePort, CancellationToken ct)
        {
            LocalForward.Validate(remoteHost, remotePort);
            var forward = new FakeLocalForward(host, remoteHost, remotePort, owner.ForwardedLocalPort);
            owner.Forwards.Enqueue(forward);
            return Task.FromResult<ILocalForward>(forward);
        }

        public Task<IRemoteStream> OpenStreamAsync(string command, CancellationToken ct) =>
            Task.FromResult(owner.StreamOpener?.Invoke(host, command) ?? throw new NotSupportedException("No stream opener set."));

        public async Task<ITerminalSession> OpenTerminalAsync(TerminalSize size, CancellationToken ct)
        {
            if (owner._terminalGates.TryRemove(host, out var gate))
            {
                gate.Reached.TrySetResult();
                await gate.Release; // like SSH.NET's CreateShellStream, the handshake ignores the token
            }
            var terminal = new FakeTerminal(size);
            owner.Terminals.Enqueue(terminal);
            owner.TerminalHosts[host] = terminal;
            return terminal;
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
            var k3s = HostPrefix(host) is K3sPrefix or NoSudoPrefix or BadKubeconfigPrefix ? K3sVersionLine : "";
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
                    k3s={k3s}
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

/// <summary>
/// Echo shell: prints <see cref="Prompt"/> on open, echoes every input chunk, and ends after <see cref="ExitInput"/>.
/// </summary>
public sealed class FakeTerminal : ITerminalSession
{
    public const string Prompt = "fake-shell$ ";
    public const string ExitInput = "exit\r";

    private readonly System.Threading.Channels.Channel<byte[]> _output = System.Threading.Channels.Channel.CreateUnbounded<byte[]>();
    private byte[]? _pending;
    private int _offset;

    public FakeTerminal(TerminalSize size)
    {
        Sizes.Enqueue(size);
        _output.Writer.TryWrite(Encoding.UTF8.GetBytes(Prompt));
    }

    public ConcurrentQueue<TerminalSize> Sizes { get; } = new();

    public bool Disposed { get; private set; }

    /// <summary>Completes when the session is disposed.</summary>
    public TaskCompletionSource DisposedSignal { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ValueTask WriteAsync(ReadOnlyMemory<byte> input, CancellationToken ct)
    {
        var text = Encoding.UTF8.GetString(input.Span);
        _output.Writer.TryWrite(input.ToArray());
        if (text == ExitInput) _output.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }

    public void Resize(TerminalSize size) => Sizes.Enqueue(size);

    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
    {
        if (_pending is null || _offset >= _pending.Length)
        {
            if (!await _output.Reader.WaitToReadAsync(ct) || !_output.Reader.TryRead(out _pending)) return 0;
            _offset = 0;
        }
        var count = Math.Min(buffer.Length, _pending.Length - _offset);
        _pending.AsMemory(_offset, count).CopyTo(buffer);
        _offset += count;
        return count;
    }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        _output.Writer.TryComplete();
        DisposedSignal.TrySetResult();
        return ValueTask.CompletedTask;
    }
}

/// <summary>A forward that listens nowhere; records what was asked and whether it was closed.</summary>
public sealed class FakeLocalForward(string host, string remoteHost, int remotePort, int localPort) : ILocalForward
{
    public string Host { get; } = host;

    public string RemoteHost { get; } = remoteHost;

    public int RemotePort { get; } = remotePort;

    public int LocalPort { get; } = localPort;

    public bool Disposed { get; private set; }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ValueTask.CompletedTask;
    }
}
