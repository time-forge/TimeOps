using Renci.SshNet;
using Renci.SshNet.Common;

namespace TimeOps.Provisioning.Ssh;

/// <summary><see cref="ISftpConnector"/> over SSH.NET: an SSH connection of its own with the SFTP subsystem.</summary>
public sealed class SshNetSftpConnector : ISftpConnector
{
    private const string UnavailableMessage =
        "The server does not offer SFTP. Enable the sftp subsystem in its SSH server (sshd_config: Subsystem sftp internal-sftp).";

    public async Task<ISftpSession> ConnectAsync(SshTarget target, string expectedFingerprint, TimeSpan timeout, TimeSpan operationTimeout,
        CancellationToken ct)
    {
        var (client, hostKey) = await SshNetConnection.OpenAsync(info => new SftpClient(info) { OperationTimeout = operationTimeout },
            target, expectedFingerprint, timeout, ct, WithoutSubsystem);
        return new SshNetSftpSession(client, hostKey);
    }

    /// <summary>Logged in, then refused: only the SFTP subsystem is missing.</summary>
    private static Exception? WithoutSubsystem(ConnectionInfo info, Exception error) =>
        info.IsAuthenticated && error is SshException and not (SshConnectionException or SshOperationTimeoutException)
            ? new SftpOperationException(SftpFailure.Unavailable, UnavailableMessage, error)
            : null;
}
