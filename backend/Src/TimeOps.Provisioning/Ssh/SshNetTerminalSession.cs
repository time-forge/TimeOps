using Renci.SshNet;

namespace TimeOps.Provisioning.Ssh;

/// <summary><see cref="ITerminalSession"/> over an SSH.NET <see cref="ShellStream"/>; owns the client.</summary>
internal sealed class SshNetTerminalSession : ITerminalSession
{
    public const string TerminalName = "xterm-256color";
    private const int BufferSize = 4096;
    private const string ConnectionLostMessage = "The connection to the server was lost.";

    private readonly SshClient _client;
    private readonly ShellStream _stream;
    private readonly HostKeyInfo _hostKey;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly DedicatedReader _reader;
    private int _disposed;

    private SshNetTerminalSession(SshClient client, ShellStream stream, HostKeyInfo hostKey)
    {
        _client = client;
        _stream = stream;
        _hostKey = hostKey;
        _reader = new DedicatedReader(buffer => stream.Read(buffer, 0, buffer.Length));
    }

    public static ITerminalSession Open(SshClient client, HostKeyInfo hostKey, TerminalSize size)
    {
        try
        {
            var stream = client.CreateShellStream(TerminalName, (uint)size.Columns, (uint)size.Rows, 0, 0, BufferSize);
            return new SshNetTerminalSession(client, stream, hostKey);
        }
        catch (Exception error)
        {
            client.Dispose();
            throw new SshConnectException(SshFailure.Unreachable, ConnectionLostMessage, hostKey, error);
        }
    }

    public async ValueTask WriteAsync(ReadOnlyMemory<byte> input, CancellationToken ct)
    {
        // One writer at a time keeps fast typing and pastes in order; ShellStream buffers until flushed.
        await _writeLock.WaitAsync(ct);
        try
        {
            await _stream.WriteAsync(input, ct);
            await _stream.FlushAsync(ct);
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

    public void Resize(TerminalSize size)
    {
        try
        {
            _stream.ChangeWindowSize((uint)size.Columns, (uint)size.Rows, 0, 0);
        }
        catch (Exception error)
        {
            throw new SshConnectException(SshFailure.Unreachable, ConnectionLostMessage, _hostKey, error);
        }
    }

    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
    {
        try
        {
            return await _reader.ReadAsync(buffer, ct);
        }
        catch (Exception error) when (error is not OperationCanceledException && (Volatile.Read(ref _disposed) == 1 || !_client.IsConnected))
        {
            return 0; // closed underneath the reader: end of output
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            throw new SshConnectException(SshFailure.Unreachable, ConnectionLostMessage, _hostKey, error);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        await _reader.DisposeAsync();
        _stream.Dispose(); // wakes the reader thread's blocking Read
        _client.Dispose();
        _writeLock.Dispose();
    }
}
