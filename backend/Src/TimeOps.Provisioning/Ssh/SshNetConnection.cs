using System.Net.Sockets;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace TimeOps.Provisioning.Ssh;

/// <summary>
/// The one way to open an SSH.NET connection (shell and SFTP): authentication, the host key check during the handshake
/// and the translation of connection errors.
/// </summary>
internal static class SshNetConnection
{
    private const string UnreachableMessage = "The server could not be reached.";
    private const string TimeoutMessage = "The server did not answer in time.";
    private const string AuthFailedMessage = "Authentication failed: the user name, password or key was rejected.";
    private const string HostKeyMismatchMessage = "The server's host key does not match the trusted key.";
    private const string ShortHostKeyMessage =
        "The server's RSA host key is shorter than 2048 bits. Give the server an Ed25519 key, or an RSA key of at least 2048 bits.";
    private const string UnknownAuthMessage = "Unknown SSH authentication.";

    /// <summary>
    /// Connects the client <paramref name="create"/> makes. With <paramref name="expectedFingerprint"/> any other host key
    /// is refused. Failures are <see cref="SshConnectException"/>, unless <paramref name="translate"/> knows better.
    /// </summary>
    public static async Task<(TClient Client, HostKeyInfo HostKey)> OpenAsync<TClient>(Func<ConnectionInfo, TClient> create, SshTarget target,
        string? expectedFingerprint, TimeSpan timeout, CancellationToken ct, Func<ConnectionInfo, Exception, Exception?>? translate = null)
        where TClient : BaseClient
    {
        var info = new ConnectionInfo(target.Host, target.Port, target.Username, AuthenticationMethods(target)) { Timeout = timeout };
        SshAlgorithms.Restrict(info);
        var client = create(info);
        HostKeyInfo? presented = null;
        var shortHostKey = false;
        client.HostKeyReceived += (_, e) =>
        {
            presented = new HostKeyInfo(e.HostKeyName, SshKeyInspector.FingerprintPrefix + e.FingerPrintSHA256);
            shortHostKey = SshAlgorithms.IsTooShort(e.HostKeyName, e.KeyLength);
            e.CanTrust = !shortHostKey
                && (expectedFingerprint is null || string.Equals(presented.Fingerprint, expectedFingerprint, StringComparison.Ordinal));
        };

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timeout);
        try
        {
            await client.ConnectAsync(deadline.Token);
            return (client, presented!);
        }
        catch (Exception error)
        {
            var known = translate?.Invoke(info, error);
            client.Dispose();
            if (ct.IsCancellationRequested) throw;
            if (shortHostKey) throw new SshConnectException(SshFailure.Unreachable, ShortHostKeyMessage, presented);
            throw known ?? Map(error, presented, expectedFingerprint);
        }
    }

    private static AuthenticationMethod[] AuthenticationMethods(SshTarget target)
    {
        switch (target.Auth)
        {
            case PasswordAuth password:
                // Many servers only offer keyboard-interactive for passwords (PAM): answer every prompt with it.
                var interactive = new KeyboardInteractiveAuthenticationMethod(target.Username);
                interactive.AuthenticationPrompt += (_, e) =>
                {
                    foreach (var prompt in e.Prompts) prompt.Response = password.Password;
                };
                return [new PasswordAuthenticationMethod(target.Username, password.Password), interactive];
            case PrivateKeyAuth key:
                return [new PrivateKeyAuthenticationMethod(target.Username, SshKeyInspector.Load(key.PrivateKey, key.Passphrase))];
            default:
                throw new ArgumentOutOfRangeException(nameof(target), target.Auth.GetType().Name, UnknownAuthMessage);
        }
    }

    private static SshConnectException Map(Exception error, HostKeyInfo? presented, string? expectedFingerprint) => error switch
    {
        SshConnectException known => known,
        _ when expectedFingerprint is not null && presented is not null
               && !string.Equals(presented.Fingerprint, expectedFingerprint, StringComparison.Ordinal)
            => new SshConnectException(SshFailure.HostKeyMismatch, HostKeyMismatchMessage, presented),
        SshAuthenticationException => new SshConnectException(SshFailure.AuthFailed, AuthFailedMessage, presented),
        SshOperationTimeoutException or OperationCanceledException or TimeoutException
            => new SshConnectException(SshFailure.Timeout, TimeoutMessage, presented),
        SocketException { SocketErrorCode: SocketError.TimedOut } => new SshConnectException(SshFailure.Timeout, TimeoutMessage, presented),
        _ => new SshConnectException(SshFailure.Unreachable, $"{UnreachableMessage} {error.Message}", presented),
    };
}
