using System.Threading.Channels;
using TimeOps.Application.Features.Pipelines;

namespace TimeOps.Infra.Pipelines;

/// <summary>Wakes the pipeline worker (the table decides; queued runs are read from it again on start).</summary>
public sealed class InMemoryPipelineRunQueue : IPipelineRunQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions { SingleReader = true });

    public void Enqueue(Guid runId) => _channel.Writer.TryWrite(runId);

    public IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
}
