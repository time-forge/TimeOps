using System.Threading.Channels;

namespace TimeOps.Provisioning.Ssh;

/// <summary>
/// Turns a blocking read (SSH.NET's <c>ShellStream.Read</c>, which has no real async version) into a cancellable
/// <see cref="ReadAsync"/> without holding a thread-pool thread: the blocking reads run on one dedicated background
/// thread and hand chunks over through a small bounded channel. When the consumer falls behind, the thread waits.
/// </summary>
internal sealed class DedicatedReader : IAsyncDisposable
{
    private const int ChunkSize = 8192;
    private const int Capacity = 16;
    private const string ThreadName = "timeops-terminal-reader";

    private readonly Func<byte[], int> _read;
    private readonly Channel<byte[]> _chunks = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(Capacity)
    {
        SingleReader = true,
        SingleWriter = true,
        FullMode = BoundedChannelFullMode.Wait,
    });
    private readonly CancellationTokenSource _stopping = new();
    private byte[]? _pending;
    private int _offset;

    /// <param name="read">Blocking read into the buffer; returns the byte count, 0 at the end of the stream.</param>
    public DedicatedReader(Func<byte[], int> read)
    {
        _read = read;
        new Thread(Run) { IsBackground = true, Name = ThreadName }.Start();
    }

    /// <summary>Next bytes; 0 at the end of the stream. A failed read is rethrown here.</summary>
    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
    {
        if (_pending is null || _offset >= _pending.Length)
        {
            if (!await _chunks.Reader.WaitToReadAsync(ct)) return Completed();
            if (!_chunks.Reader.TryRead(out _pending)) return Completed();
            _offset = 0;
        }
        var count = Math.Min(buffer.Length, _pending.Length - _offset);
        _pending.AsMemory(_offset, count).CopyTo(buffer);
        _offset += count;
        return count;
    }

    /// <summary>Stops handing over chunks; the thread ends once the blocking read returns (close the stream first).</summary>
    public ValueTask DisposeAsync()
    {
        _stopping.Cancel();
        _chunks.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }

    private int Completed()
    {
        // WaitToReadAsync returns false at the end; a failure stored by the thread surfaces as its exception.
        if (_chunks.Reader.Completion is { IsFaulted: true } faulted) faulted.GetAwaiter().GetResult();
        return 0;
    }

    private void Run()
    {
        try
        {
            var buffer = new byte[ChunkSize];
            while (!_stopping.IsCancellationRequested)
            {
                var read = _read(buffer);
                if (read <= 0) break;
                // Blocks this (dedicated) thread while the consumer is behind: backpressure, not unbounded memory.
                _chunks.Writer.WriteAsync(buffer[..read], _stopping.Token).AsTask().GetAwaiter().GetResult();
            }
            _chunks.Writer.TryComplete();
        }
        catch (OperationCanceledException) when (_stopping.IsCancellationRequested)
        {
            _chunks.Writer.TryComplete();
        }
        catch (Exception error)
        {
            _chunks.Writer.TryComplete(error);
        }
    }
}
