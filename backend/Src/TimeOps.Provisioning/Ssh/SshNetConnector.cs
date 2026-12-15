using Renci.SshNet;
using Renci.SshNet.Common;

namespace TimeOps.Provisioning.Ssh;

/// <summary><see cref="ISshConnector"/> over SSH.NET. Host keys are checked during the handshake.</summary>
public sealed class SshNetConnector : ISshConnector
{
    private const string ConnectionLostMessage = "The connection to the server was lost.";
    private const string CommandTimeoutMessage = "The server did not finish the command in time.";

    public async Task<IRemoteShell> ConnectAsync(SshTarget target, string? expectedFingerprint, TimeSpan timeout, CancellationToken ct)
    {
        var (client, hostKey) = await SshNetConnection.OpenAsync(info => new SshClient(info), target, expectedFingerprint, timeout, ct);
        return new SshNetShell(client, hostKey);
    }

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
            catch (Exception error) when (ct.IsCancellationRequested && error is not OperationCanceledException)
            {
                // The caller gave up (e.g. the browser left): SSH.NET fails in its own ways on a cancelled command; say so plainly.
                throw new OperationCanceledException(ct);
            }
            catch (Exception error) when (!ct.IsCancellationRequested && error is not SshConnectException)
            {
                // After login, every failure is "timed out" or "connection lost" for callers (no library types leak).
                throw error is SshOperationTimeoutException or TimeoutException or OperationCanceledException
                    ? new SshConnectException(SshFailure.Timeout, CommandTimeoutMessage, HostKey)
                    : new SshConnectException(SshFailure.Unreachable, ConnectionLostMessage, HostKey);
            }
        }

        public async Task<int> RunStreamingAsync(string command, string? stdin, TimeSpan timeout, Action<string, bool> onLine, CancellationToken ct)
        {
            // The step timeout also bounds reading: a process holding its streams open cannot outlive it.
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(timeout);
            try
            {
                using var cmd = client.CreateCommand(command);
                cmd.CommandTimeout = timeout;
                var execution = cmd.ExecuteAsync(deadline.Token);
                if (stdin is not null)
                {
                    await using var input = cmd.CreateInputStream();
                    await input.WriteAsync(System.Text.Encoding.UTF8.GetBytes(stdin), deadline.Token);
                } // disposing sends end of input
                // Both streams are read while the command runs, so lines reach the reporter live.
                await Task.WhenAll(PumpAsync(cmd.OutputStream, false), PumpAsync(cmd.ExtendedOutputStream, true));
                await execution;
                return cmd.ExitStatus ?? -1;

                async Task PumpAsync(Stream stream, bool isError)
                {
                    using var reader = new StreamReader(stream);
                    while (await reader.ReadLineAsync(deadline.Token) is { } line) onLine(line, isError);
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new SshConnectException(SshFailure.Timeout, CommandTimeoutMessage, HostKey);
            }
            catch (Exception error) when (ct.IsCancellationRequested && error is not OperationCanceledException)
            {
                // The caller gave up (e.g. the browser left): a cancelled command closes its channel at once, so
                // CreateInputStream throws InvalidOperationException; report the cancellation, not that.
                throw new OperationCanceledException(ct);
            }
            catch (Exception error) when (!ct.IsCancellationRequested && error is not SshConnectException)
            {
                throw error is SshOperationTimeoutException or TimeoutException or OperationCanceledException
                    ? new SshConnectException(SshFailure.Timeout, CommandTimeoutMessage, HostKey)
                    : new SshConnectException(SshFailure.Unreachable, ConnectionLostMessage, HostKey);
            }
        }

        /// <summary>
        /// Stdin from a stream (a build context): output is read while the input is still being sent, so a long upload
        /// cannot block on a full output window. Cancelling <paramref name="ct"/> makes <c>ExecuteAsync</c> send a signal to
        /// the remote command. Errors map as in the string overload.
        /// </summary>
        public async Task<int> RunStreamingAsync(string command, Stream stdin, TimeSpan timeout, Action<string, bool> onLine, CancellationToken ct)
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(timeout);
            try
            {
                using var cmd = client.CreateCommand(command);
                cmd.CommandTimeout = timeout;
                var execution = cmd.ExecuteAsync(deadline.Token);
                var output = PumpAsync(cmd.OutputStream, false);
                var errors = PumpAsync(cmd.ExtendedOutputStream, true);
                await using (var input = cmd.CreateInputStream())
                {
                    await stdin.CopyToAsync(input, deadline.Token);
                } // disposing sends end of input
                await Task.WhenAll(output, errors);
                await execution;
                return cmd.ExitStatus ?? -1;

                async Task PumpAsync(Stream stream, bool isError)
                {
                    using var reader = new StreamReader(stream);
                    while (await reader.ReadLineAsync(deadline.Token) is { } line) onLine(line, isError);
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                throw new SshConnectException(SshFailure.Timeout, CommandTimeoutMessage, HostKey);
            }
            catch (Exception error) when (ct.IsCancellationRequested && error is not OperationCanceledException)
            {
                throw new OperationCanceledException(ct);
            }
            catch (Exception error) when (!ct.IsCancellationRequested && error is not SshConnectException)
            {
                throw error is SshOperationTimeoutException or TimeoutException or OperationCanceledException
                    ? new SshConnectException(SshFailure.Timeout, CommandTimeoutMessage, HostKey)
                    : new SshConnectException(SshFailure.Unreachable, ConnectionLostMessage, HostKey);
            }
        }

        public Task<ITerminalSession> OpenTerminalAsync(TerminalSize size, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            _handedOver = true;
            return Task.FromResult(SshNetTerminalSession.Open(client, HostKey, size));
        }

        public Task<ILocalForward> ForwardLocalAsync(string remoteHost, int remotePort, CancellationToken ct)
        {
            LocalForward.Validate(remoteHost, remotePort);
            ct.ThrowIfCancellationRequested();
            var port = new ForwardedPortLocal(LocalForward.LocalHost, 0, remoteHost, (uint)remotePort);
            client.AddForwardedPort(port);
            try
            {
                port.Start();
            }
            catch
            {
                client.RemoveForwardedPort(port);
                port.Dispose();
                throw;
            }
            return Task.FromResult<ILocalForward>(new SshNetLocalForward(client, port));
        }

        public Task<IRemoteStream> OpenStreamAsync(string command, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                return Task.FromResult<IRemoteStream>(SshNetStream.Open(client, command, HostKey));
            }
            catch (Exception error) when (error is not SshConnectException)
            {
                throw new SshConnectException(SshFailure.Unreachable, ConnectionLostMessage, HostKey, error);
            }
        }

        private bool _handedOver;

        public ValueTask DisposeAsync()
        {
            // After OpenTerminalAsync the terminal session owns the client.
            if (!_handedOver) client.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    private sealed class SshNetLocalForward(SshClient client, ForwardedPortLocal port) : ILocalForward
    {
        public int LocalPort { get; } = (int)port.BoundPort;

        public ValueTask DisposeAsync()
        {
            if (port.IsStarted) port.Stop();
            if (client.IsConnected) client.RemoveForwardedPort(port);
            port.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
