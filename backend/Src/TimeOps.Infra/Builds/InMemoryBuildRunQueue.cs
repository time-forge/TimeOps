using System.Threading.Channels;
using TimeOps.Application.Features.Builds;

namespace TimeOps.Infra.Builds;

/// <summary>Wakes the build worker (the table decides; a lost signal only waits for the next sweep).</summary>
public sealed class InMemoryBuildRunQueue : IBuildRunQueue
{
    private readonly Channel<Guid> _channel = Channel.CreateUnbounded<Guid>(new UnboundedChannelOptions { SingleReader = true });

    public void Enqueue(Guid runId) => _channel.Writer.TryWrite(runId);

    public IAsyncEnumerable<Guid> ReadAllAsync(CancellationToken ct) => _channel.Reader.ReadAllAsync(ct);
}
