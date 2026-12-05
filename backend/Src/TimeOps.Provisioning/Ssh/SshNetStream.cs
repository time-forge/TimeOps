using Renci.SshNet;

namespace TimeOps.Provisioning.Ssh;

/// <summary>
/// A command's stdin / stdout as bytes over one SSH.NET exec channel, without a PTY (<see cref="IRemoteShell.OpenStreamAsync"/>).
/// The connection stays owned by the shell; disposing ends this channel only.
/// </summary>
internal sealed class SshNetStream : IRemoteStream
{
    private const string ConnectionLostMessage = "The connection to the server was lost.";

    private readonly SshCommand _command;
    private readonly Task _execution;
    private readonly Stream _input;
    private readonly HostKeyInfo _hostKey;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private int _disposed;

    private SshNetStream(SshCommand command, Task execution, Stream input, HostKeyInfo hostKey)
    {
        _command = command;
        _execution = execution;
        _input = input;
        _hostKey = hostKey;
    }

    public static SshNetStream Open(SshClient client, string command, HostKeyInfo hostKey)
    {
        var cmd = client.CreateCommand(command);
        try
        {
            // Infinite timeout: the stream lives as long as its owner (a terminal session); disposing ends it.
            var execution = cmd.ExecuteAsync(CancellationToken.None);
            var input = cmd.CreateInputStream();
            // Faults of the execution surface as reads returning 0; observe them so they are never unobserved.
            _ = execution.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            return new SshNetStream(cmd, execution, input, hostKey);
        }
        catch
        {
            cmd.Dispose();
            throw;
        }
    }

    public int? ExitStatus => _execution.IsCompletedSuccessfully ? _command.ExitStatus : null;

    public async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await _input.WriteAsync(data, ct);
            await _input.FlushAsync(ct);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            throw new SshConnectException(SshFailure.Unreachable, ConnectionLostMessage, _hostKey, error);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
    {
        try
        {
            return await _command.OutputStream.ReadAsync(buffer, ct);
        }
        catch (Exception error) when (error is ObjectDisposedException or IOException)
        {
            return 0; // the channel or the connection closed
        }
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return ValueTask.CompletedTask;
        try
        {
            _input.Dispose(); // end of input: the remote relay sees EOF
            _command.Dispose();
        }
        catch (Exception)
        {
            // The connection may already be gone: nothing left to close.
        }
        _writeLock.Dispose();
        return ValueTask.CompletedTask;
    }
}
