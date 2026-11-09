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
