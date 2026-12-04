using System.Collections.Concurrent;
using System.Threading.Channels;
using TimeOps.Application.Abstractions;
using TimeOps.Contracts.Runs;

namespace TimeOps.Infra.Services.Runs;

/// <summary>In-memory wake-up queue (single Api instance). Unbounded: ids are tiny and runs are persisted anyway.</summary>
public sealed class InMemoryRunQueue : IRunQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions { SingleReader = true });

    public void Enqueue(Guid runId) => _channel.Writer.TryWrite(runId);

    public IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
}

/// <summary>Application runs' wake-up queue (same behaviour as <see cref="InMemoryRunQueue"/>).</summary>
public sealed class InMemoryAppRunQueue : IAppRunQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions { SingleReader = true });

    public void Enqueue(Guid runId) => _channel.Writer.TryWrite(runId);

    public IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
}

/// <summary>Docker application runs' wake-up queue (same behaviour as <see cref="InMemoryRunQueue"/>).</summary>
public sealed class InMemoryDockerAppRunQueue : IDockerAppRunQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions { SingleReader = true });

    public void Enqueue(Guid runId) => _channel.Writer.TryWrite(runId);

    public IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
}

public sealed class InMemoryRunLogBuffer : IRunLogBuffer
{
    private readonly ConcurrentDictionary<Guid, List<RunLogLine>> _lines = new();

    public void Append(Guid runId, RunLogLine line)
    {
        var lines = _lines.GetOrAdd(runId, _ => []);
        lock (lines) lines.Add(line);
    }

    public IReadOnlyList<RunLogLine> After(Guid runId, long afterSeq)
    {
        if (!_lines.TryGetValue(runId, out var lines)) return [];
        lock (lines) return lines.Where(l => l.Seq > afterSeq).ToList();
    }

    public void Flushed(Guid runId, long seq)
    {
        if (!_lines.TryGetValue(runId, out var lines)) return;
        lock (lines) lines.RemoveAll(l => l.Seq <= seq);
    }

    public void Clear(Guid runId) => _lines.TryRemove(runId, out _);
}

public sealed class InMemoryRunCancellation : IRunCancellation
{
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _running = new();
    private readonly ConcurrentDictionary<Guid, bool> _userCancelled = new();

    public CancellationTokenSource Register(Guid runId, CancellationToken stopping) =>
        _running[runId] = CancellationTokenSource.CreateLinkedTokenSource(stopping);

    public bool Cancel(Guid runId)
    {
        if (!_running.TryGetValue(runId, out var cts)) return false;
        _userCancelled[runId] = true;
        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            return false; // finished in between
        }
        return true;
    }

    public bool WasCancelledByUser(Guid runId) => _userCancelled.ContainsKey(runId);

    public void Unregister(Guid runId)
    {
        _userCancelled.TryRemove(runId, out _);
        if (_running.TryRemove(runId, out var cts)) cts.Dispose();
    }
}
