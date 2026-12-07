using Microsoft.Extensions.DependencyInjection;
using TimeOps.Application.Features.Outbox;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;

namespace TimeOps.Infra.Services.Outbox;

/// <summary>Scoped: <see cref="EnqueueAsync"/> joins the scope's unit of work (the same DbContext as the caller's repositories).</summary>
public sealed class Outbox(
    IOutboxMessageRepository messages,
    IServiceScopeFactory scopes,
    IOutboxSignal signal,
    TimeProvider time) : IOutbox
{
    public ValueTask EnqueueAsync(Guid workspaceId, string type, Guid aggregateId, CancellationToken ct) =>
        messages.AddAsync(new OutboxMessage(workspaceId, type, aggregateId, time.GetUtcNow().UtcDateTime), ct);

    public async Task PublishAsync(Guid workspaceId, string type, Guid aggregateId, CancellationToken ct)
    {
        // Its own scope: never saves whatever else the caller's DbContext tracks.
        await using (var scope = scopes.CreateAsyncScope())
        {
            var own = scope.ServiceProvider.GetRequiredService<IOutboxMessageRepository>();
            await own.AddAsync(new OutboxMessage(workspaceId, type, aggregateId, time.GetUtcNow().UtcDateTime), ct);
            await own.SaveChangesAsync(ct);
        }
        signal.Notify();
    }
}

/// <summary>Wakes the outbox worker (a wake-up only: claims are decided in the database).</summary>
public sealed class InMemoryOutboxSignal : IOutboxSignal, IDisposable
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

    public void Dispose() => _signal.Dispose();
}
