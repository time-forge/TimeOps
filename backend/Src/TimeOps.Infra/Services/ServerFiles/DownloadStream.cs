namespace TimeOps.Infra.Services.ServerFiles;

/// <summary>
/// The content of a download. Stops at <paramref name="length"/> (a log may grow while it is sent, and the response
/// already promised a length); disposing it ends the SSH connection and frees the transfer's place.
/// </summary>
internal sealed class DownloadStream(Stream content, long? length, IAsyncDisposable session, IDisposable transfer) : Stream
{
    private long _read;
    private int _disposed;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => _read;
        set => throw new NotSupportedException();
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (length is { } total && total - _read < buffer.Length) buffer = buffer[..(int)(total - _read)];
        if (buffer.IsEmpty) return 0;
        var count = await content.ReadAsync(buffer, cancellationToken);
        _read += count;
        return count;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        try
        {
            await content.DisposeAsync();
        }
        catch (Exception)
        {
            // Closing the remote handle of a lost connection: the session below is closed anyway.
        }
        finally
        {
            await session.DisposeAsync();
            transfer.Dispose();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) DisposeAsync().AsTask().GetAwaiter().GetResult();
        base.Dispose(disposing);
    }
}
