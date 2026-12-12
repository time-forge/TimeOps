namespace TimeOps.Provisioning.Ssh;

/// <summary>Where and how to log in. Only these values reach SSH.NET's connection info; never a remote command.</summary>
public sealed record SshTarget(string Host, int Port, string Username, SshAuth Auth);

/// <summary>How to authenticate: a password or a private key. Never logged or put in an exception.</summary>
public abstract record SshAuth
{
    /// <summary>Keeps secrets out of logs and exception messages that format the record.</summary>
    public sealed override string ToString() => GetType().Name;
}

public sealed record PasswordAuth(string Password) : SshAuth;

/// <summary>OpenSSH or PEM private key text, with its passphrase when the key is encrypted.</summary>
public sealed record PrivateKeyAuth(string PrivateKey, string? Passphrase) : SshAuth;

/// <summary>The server's host key: algorithm ("ssh-ed25519") and OpenSSH fingerprint ("SHA256:…").</summary>
public sealed record HostKeyInfo(string Algorithm, string Fingerprint);

/// <summary>A private key's algorithm ("ed25519" | "rsa" | "ecdsa") and public key fingerprint ("SHA256:…").</summary>
public sealed record SshKeyInfo(string Algorithm, string Fingerprint);

public sealed record CommandResult(int ExitCode, string StdOut, string StdErr);

public enum SshFailure
{
    Unreachable,
    Timeout,
    AuthFailed,
    HostKeyMismatch,
    InvalidKey,
}

/// <summary>Connecting or authenticating failed. The message never contains secrets.</summary>
public sealed class SshConnectException(SshFailure failure, string message, HostKeyInfo? presentedHostKey = null, Exception? inner = null)
    : Exception(message, inner)
{
    public SshFailure Failure { get; } = failure;

    /// <summary>The host key the server presented, when the handshake got that far.</summary>
    public HostKeyInfo? PresentedHostKey { get; } = presentedHostKey;
}

/// <summary>An authenticated SSH session. Commands are fixed strings owned by the engine (no user input).</summary>
public interface IRemoteShell : IAsyncDisposable
{
    HostKeyInfo HostKey { get; }

    Task<CommandResult> RunAsync(string command, TimeSpan timeout, CancellationToken ct);

    /// <summary>
    /// Runs a command, writes <paramref name="stdin"/> to it (then end of input), and reports each output line as it
    /// arrives (stdout and stderr); returns the exit code. Secrets travel on stdin, never on the command line.
    /// </summary>
    Task<int> RunStreamingAsync(string command, string? stdin, TimeSpan timeout, Action<string, bool> onLine, CancellationToken ct);

    /// <summary>
    /// As <see cref="RunStreamingAsync(string, string?, TimeSpan, Action{string, bool}, CancellationToken)"/> with stdin copied
    /// from a stream (large input, e.g. a build context). Cancelling <paramref name="ct"/> sends a signal to the remote
    /// command before the channel closes. Shells that cannot do it (test doubles) keep this default.
    /// </summary>
    Task<int> RunStreamingAsync(string command, Stream stdin, TimeSpan timeout, Action<string, bool> onLine, CancellationToken ct) =>
        throw new NotSupportedException("This shell does not stream stdin.");

    /// <summary>
    /// Opens an interactive shell with a PTY (<see cref="TerminalSize"/>), driven by the user's keystrokes. The session
    /// takes over this connection: disposing the session closes it, and the shell must not be used or disposed after.
    /// </summary>
    Task<ITerminalSession> OpenTerminalAsync(TerminalSize size, CancellationToken ct);

    /// <summary>
    /// Forwards a random port on this machine's loopback (127.0.0.1) to <paramref name="remoteHost"/>:<paramref name="remotePort"/>
    /// on the server, through this connection. Loopback only on both ends (<see cref="LocalForward.Validate"/>). The forward
    /// belongs to this shell: dispose it (or the shell) to close it.
    /// </summary>
    Task<ILocalForward> ForwardLocalAsync(string remoteHost, int remotePort, CancellationToken ct);

    /// <summary>
    /// Runs a fixed command without a PTY and returns its stdin / stdout as a byte stream (several may share this
    /// connection). For relays such as <c>docker system dial-stdio</c>; stderr is discarded. Disposing the stream ends the
    /// channel. Shells that cannot do it (test doubles) keep this default.
    /// </summary>
    Task<IRemoteStream> OpenStreamAsync(string command, CancellationToken ct) =>
        throw new NotSupportedException("This shell does not open byte streams.");
}

/// <summary>A running command's stdin and stdout as raw bytes (<see cref="IRemoteShell.OpenStreamAsync"/>).</summary>
public interface IRemoteStream : IAsyncDisposable
{
    ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct);

    /// <summary>Reads the next output; 0 once the command ended or the connection closed.</summary>
    ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct);

    /// <summary>The command's exit status once it ended; null while it runs.</summary>
    int? ExitStatus { get; }
}

/// <summary>An open local port forward; disposing closes the listening port.</summary>
public interface ILocalForward : IAsyncDisposable
{
    int LocalPort { get; }
}

public static class LocalForward
{
    public const string LocalHost = "127.0.0.1";
    private const string LoopbackName = "localhost";

    /// <summary>Only the server's own loopback can be reached (e.g. the k3s API on 127.0.0.1:6443), never another host.</summary>
    public static void Validate(string remoteHost, int remotePort)
    {
        if (remoteHost != LocalHost && remoteHost != LoopbackName)
            throw new ArgumentException($"Only {LocalHost} or {LoopbackName} can be forwarded to.", nameof(remoteHost));
        ArgumentOutOfRangeException.ThrowIfLessThan(remotePort, 1, nameof(remotePort));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(remotePort, 65535, nameof(remotePort));
    }
}

/// <summary>Size of a terminal window in character cells.</summary>
public readonly record struct TerminalSize
{
    public const int MaxCells = 1000;

    public TerminalSize(int columns, int rows)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(columns, 1, nameof(columns));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(columns, MaxCells, nameof(columns));
        ArgumentOutOfRangeException.ThrowIfLessThan(rows, 1, nameof(rows));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rows, MaxCells, nameof(rows));
        Columns = columns;
        Rows = rows;
    }

    public int Columns { get; }

    public int Rows { get; }

    public static bool IsValid(int columns, int rows) => columns is >= 1 and <= MaxCells && rows is >= 1 and <= MaxCells;
}

/// <summary>
/// An interactive shell (PTY) on a server. Input and output are raw bytes (UTF-8 in practice) and never logged.
/// Owns its SSH connection.
/// </summary>
public interface ITerminalSession : IAsyncDisposable
{
    /// <summary>Sends keystrokes (or pasted text) to the shell.</summary>
    ValueTask WriteAsync(ReadOnlyMemory<byte> input, CancellationToken ct);

    /// <summary>Tells the shell the window size changed (SSH <c>window-change</c>).</summary>
    void Resize(TerminalSize size);

    /// <summary>Reads the next output; returns 0 once the remote shell has exited or the connection closed.</summary>
    ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct);
}

public interface ISshConnector
{
    /// <summary>
    /// Connects and authenticates. With <paramref name="expectedFingerprint"/>, any other host key is refused
    /// (<see cref="SshFailure.HostKeyMismatch"/>, presented key attached); without it, any key is accepted and
    /// reported in <see cref="IRemoteShell.HostKey"/> for the user to confirm.
    /// </summary>
    Task<IRemoteShell> ConnectAsync(SshTarget target, string? expectedFingerprint, TimeSpan timeout, CancellationToken ct);
}
