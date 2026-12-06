using TimeOps.Application.Features.Docker;

namespace TimeOps.Infra.DomainNames;

/// <summary>Wakes the route sync worker (single Api instance; the worker's timer covers missed signals).</summary>
public sealed class InMemoryDockerRouteSyncSignal : IDockerRouteSyncSignal
{
    private readonly SemaphoreSlim _signal = new(0, 1);

    public void Notify()
    {
        try
        {
            _signal.Release();
        }
        catch (SemaphoreFullException)
        {
            // Already signalled.
        }
    }

    public async Task WaitAsync(TimeSpan timeout, CancellationToken ct) => await _signal.WaitAsync(timeout, ct);
}
