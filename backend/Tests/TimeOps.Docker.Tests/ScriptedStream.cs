using System.Text;

namespace TimeOps.Docker.Tests;

/// <summary>Answers reads from scripted chunks (each read returns at most one chunk); records what was written.</summary>
internal sealed class ScriptedStream(params string[] chunks) : IDockerStream
{
    private readonly Queue<byte[]> _chunks = new(chunks.Select(c => Encoding.UTF8.GetBytes(c)));
    private readonly MemoryStream _written = new();

    public string Written => Encoding.UTF8.GetString(_written.ToArray());

    public int? ExitStatus { get; set; }

    public ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken ct)
    {
        _written.Write(data.Span);
        return ValueTask.CompletedTask;
    }

    public ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct)
    {
        if (_chunks.Count == 0) return ValueTask.FromResult(0);
        var chunk = _chunks.Peek();
        var n = Math.Min(buffer.Length, chunk.Length);
        chunk.AsSpan(0, n).CopyTo(buffer.Span);
        if (n == chunk.Length) _chunks.Dequeue();
        else
        {
            _chunks.Dequeue();
            _chunks.Enqueue(chunk[n..]); // (only used with small buffers in tests)
        }
        return ValueTask.FromResult(n);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
