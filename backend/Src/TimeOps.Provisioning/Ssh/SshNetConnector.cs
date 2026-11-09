using System.Net.Sockets;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace TimeOps.Provisioning.Ssh;

/// <summary><see cref="ISshConnector"/> over SSH.NET. Host keys are checked during the handshake.</summary>
public sealed class SshNetConnector : ISshConnector
{
    private const string UnreachableMessage = "The server could not be reached.";
    private const string TimeoutMessage = "The server did not answer in time.";
    private const string AuthFailedMessage = "Authentication failed: the user name, password or key was rejected.";
    private const string HostKeyMismatchMessage = "The server's host key does not match the trusted key.";
    private const string UnknownAuthMessage = "Unknown SSH authentication.";
    private const string ConnectionLostMessage = "The connection to the server was lost.";
    private const string CommandTimeoutMessage = "The server did not finish the command in time.";

    public async Task<IRemoteShell> ConnectAsync(SshTarget target, string? expectedFingerprint, TimeSpan timeout, CancellationToken ct)
    {
        var info = new ConnectionInfo(target.Host, target.Port, target.Username, AuthenticationMethods(target)) { Timeout = timeout };
        var client = new SshClient(info);
        HostKeyInfo? presented = null;
        client.HostKeyReceived += (_, e) =>
        {
            presented = new HostKeyInfo(e.HostKeyName, SshKeyInspector.FingerprintPrefix + e.FingerPrintSHA256);
            e.CanTrust = expectedFingerprint is null || string.Equals(presented.Fingerprint, expectedFingerprint, StringComparison.Ordinal);
        };

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(timeout);
        try
        {
            await client.ConnectAsync(deadline.Token);
            return new SshNetShell(client, presented!);
        }
        catch (Exception error)
        {
            client.Dispose();
            if (ct.IsCancellationRequested) throw;
            throw Map(error, presented, expectedFingerprint);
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

    private sealed class SshNetShell(SshClient client, HostKeyInfo hostKey) : IRemoteShell
    {
        public HostKeyInfo HostKey { get; } = hostKey;

        public async Task<CommandResult> RunAsync(string command, TimeSpan timeout, CancellationToken ct)
        {
            try
            {
                using var cmd = client.CreateCommand(command);
                cmd.CommandTimeout = timeout;
                await cmd.ExecuteAsync(ct);
                return new CommandResult(cmd.ExitStatus ?? -1, cmd.Result, cmd.Error);
            }
            catch (Exception error) when (!ct.IsCancellationRequested && error is not SshConnectException)
            {
                // After login, every failure is "timed out" or "connection lost" for callers (no library types leak).
                throw error is SshOperationTimeoutException or TimeoutException or OperationCanceledException
                    ? new SshConnectException(SshFailure.Timeout, CommandTimeoutMessage, HostKey)
                    : new SshConnectException(SshFailure.Unreachable, ConnectionLostMessage, HostKey);
            }
        }

        public ValueTask DisposeAsync()
        {
            client.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
