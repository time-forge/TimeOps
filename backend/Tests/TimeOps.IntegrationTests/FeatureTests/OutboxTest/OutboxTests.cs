using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using TimeOps.Api.Workers;
using TimeOps.Application.Features.Outbox;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Services.Outbox;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.OutboxTest;

/// <summary>
/// The outbox mechanism (docs/outbox.md) over the real database: claims, coalescing, retries, failures, expired leases.
/// Each test has its own factory with a hand-moved clock and the background worker removed, so only the test runs rounds.
/// </summary>
public sealed class OutboxTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Setup(TimeOpsApiFactory Api, FakeTime Time, FakeOutboxHandler Handler, Guid WorkspaceId) : IAsyncDisposable
    {
        public IOutboxProcessor Processor => Api.Services.GetRequiredService<IOutboxProcessor>();

        public async ValueTask DisposeAsync() => await Api.DisposeAsync();
    }

    private static async Task<Setup> SetupAsync()
    {
        var time = new FakeTime(DateTime.UtcNow);
        var handler = new FakeOutboxHandler();
        var api = TimeOpsApiFactory.WithServices(s =>
        {
            s.Replace(ServiceDescriptor.Singleton<TimeProvider>(time));
            s.AddSingleton(handler);
            s.AddScoped<IOutboxHandler>(sp => sp.GetRequiredService<FakeOutboxHandler>());
            foreach (var worker in s.Where(d => d.ServiceType == typeof(IHostedService)
                                                && (d.ImplementationType == typeof(OutboxWorker) || d.ImplementationType == typeof(DockerRouteSyncWorker))).ToList())
                s.Remove(worker);
        });
        var ws = await TestWorkspace.CreateAsync(api);
        return new Setup(api, time, handler, ws.Id);
    }

    private static async Task EnqueueAsync(Setup setup, Guid aggregateId, string type = FakeOutboxHandler.MessageType, int count = 1)
    {
        await using var scope = setup.Api.Services.CreateAsyncScope();
        var outbox = scope.ServiceProvider.GetRequiredService<IOutbox>();
        for (var i = 0; i < count; i++) await outbox.EnqueueAsync(setup.WorkspaceId, type, aggregateId, Ct);
        await scope.ServiceProvider.GetRequiredService<IOutboxMessageRepository>().SaveChangesAsync(Ct);
    }

    private static async Task<List<OutboxMessage>> MessagesAsync(Setup setup, Guid aggregateId)
    {
        await using var scope = setup.Api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IOutboxMessageRepository>().QueryNoTracking()
            .Where(m => m.AggregateId == aggregateId).ToListAsync(Ct);
    }

    [Fact]
    public async Task Round_SeveralMessagesOfOneAggregate_RunHandlerOnce_AllProcessed()
    {
        await using var setup = await SetupAsync();
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        await EnqueueAsync(setup, a, count: 3);
        await EnqueueAsync(setup, b);

        Assert.Equal(2, await setup.Processor.RunRoundAsync(Ct));

        Assert.Equal(1, setup.Handler.Calls(a));
        Assert.Equal(1, setup.Handler.Calls(b));
        var messages = await MessagesAsync(setup, a);
        Assert.Equal(3, messages.Count);
        Assert.All(messages, m =>
        {
            Assert.Equal(OutboxStatus.Processed, m.Status);
            Assert.Null(m.LockedBy);
            Assert.NotNull(m.ProcessedAt);
        });
        Assert.Equal(0, await setup.Processor.RunRoundAsync(Ct));
    }

    [Fact]
    public async Task Round_HandlerThrows_BackoffThenRetried_ThenFailedAfterMaxAttempts()
    {
        await using var setup = await SetupAsync();
        var a = Guid.NewGuid();
        setup.Handler.Throw(a, "host unreachable");
        await EnqueueAsync(setup, a);

        await setup.Processor.RunRoundAsync(Ct);
        var first = Assert.Single(await MessagesAsync(setup, a));
        Assert.Equal(OutboxStatus.Pending, first.Status);
        Assert.Equal(1, first.Attempts);
        Assert.Equal("host unreachable", first.Error);
        Assert.True(first.NextAttemptAt > setup.Time.GetUtcNow().UtcDateTime);

        // Not due yet: nothing runs.
        Assert.Equal(0, await setup.Processor.RunRoundAsync(Ct));
        Assert.Equal(1, setup.Handler.Calls(a));

        setup.Time.Advance(TimeSpan.FromMinutes(10));
        await setup.Processor.RunRoundAsync(Ct);
        var second = Assert.Single(await MessagesAsync(setup, a));
        Assert.Equal(OutboxStatus.Failed, second.Status);
        Assert.Equal(FakeOutboxHandler.Max, second.Attempts);
        Assert.Equal(2, setup.Handler.Calls(a));
    }

    [Fact]
    public async Task Round_HandlerAsksRetry_PendingAgain_AttemptNotCounted()
    {
        await using var setup = await SetupAsync();
        var a = Guid.NewGuid();
        setup.Handler.Busy(a);
        await EnqueueAsync(setup, a);

        await setup.Processor.RunRoundAsync(Ct);

        var message = Assert.Single(await MessagesAsync(setup, a));
        Assert.Equal(OutboxStatus.Pending, message.Status);
        Assert.Equal(0, message.Attempts);
        Assert.Equal(FakeOutboxHandler.BusyReason, message.Error);
        Assert.Null(message.LockedBy);
    }

    [Fact]
    public async Task Round_ExpiredLease_PendingAgain_AndRunAgain()
    {
        await using var setup = await SetupAsync();
        var a = Guid.NewGuid();
        await EnqueueAsync(setup, a);
        var now = setup.Time.GetUtcNow().UtcDateTime;
        await using (var scope = setup.Api.Services.CreateAsyncScope())
        {
            // A worker claimed it, then the process died: nobody renews the lease.
            var messages = scope.ServiceProvider.GetRequiredService<IOutboxMessageRepository>();
            Assert.Equal(1, await messages.TryClaimAsync(new OutboxGroup(setup.WorkspaceId, FakeOutboxHandler.MessageType, a), "dead", now, now.AddMinutes(2), Ct));
        }

        // Lease still live: the group is skipped.
        Assert.Equal(0, await setup.Processor.RunRoundAsync(Ct));
        Assert.Equal(OutboxStatus.Processing, Assert.Single(await MessagesAsync(setup, a)).Status);

        setup.Time.Advance(TimeSpan.FromMinutes(3));
        Assert.Equal(1, await setup.Processor.RunRoundAsync(Ct));

        var message = Assert.Single(await MessagesAsync(setup, a));
        Assert.Equal(OutboxStatus.Processed, message.Status);
        Assert.Equal(2, message.Attempts);
        Assert.Equal(OutboxProcessor.LeaseExpiredError, message.Error);
        Assert.Equal(1, setup.Handler.Calls(a));
    }

    [Fact]
    public async Task TryClaim_GroupHeldByAnotherWorker_ClaimsNothing_EvenNewMessages()
    {
        await using var setup = await SetupAsync();
        var a = Guid.NewGuid();
        await EnqueueAsync(setup, a);
        var group = new OutboxGroup(setup.WorkspaceId, FakeOutboxHandler.MessageType, a);
        var now = setup.Time.GetUtcNow().UtcDateTime;
        await using var scope = setup.Api.Services.CreateAsyncScope();
        var messages = scope.ServiceProvider.GetRequiredService<IOutboxMessageRepository>();

        Assert.Equal(1, await messages.TryClaimAsync(group, "first", now, now.AddMinutes(2), Ct));
        Assert.Equal(0, await messages.TryClaimAsync(group, "second", now, now.AddMinutes(2), Ct));

        // A change during the run: its message waits for the next claim (the running handler may have read before it).
        await EnqueueAsync(setup, a);
        Assert.Equal(0, await messages.TryClaimAsync(group, "second", now, now.AddMinutes(2), Ct));
        Assert.Empty(await messages.ListDueAsync(now, 10, Ct));

        await messages.CompleteAsync("first", now, Ct);
        Assert.Equal(1, await messages.TryClaimAsync(group, "second", now, now.AddMinutes(2), Ct));
        Assert.False(await messages.RenewAsync("first", now.AddMinutes(5), Ct));
        Assert.True(await messages.RenewAsync("second", now.AddMinutes(5), Ct));
    }

    [Fact]
    public async Task Round_UnknownType_Failed()
    {
        await using var setup = await SetupAsync();
        var a = Guid.NewGuid();
        await EnqueueAsync(setup, a, "test.unknown");

        await setup.Processor.RunRoundAsync(Ct);

        var message = Assert.Single(await MessagesAsync(setup, a));
        Assert.Equal(OutboxStatus.Failed, message.Status);
        Assert.Contains("test.unknown", message.Error);
    }

    [Fact]
    public async Task Round_ProcessedOlderThanRetention_Deleted()
    {
        await using var setup = await SetupAsync();
        var a = Guid.NewGuid();
        await EnqueueAsync(setup, a);
        await setup.Processor.RunRoundAsync(Ct);
        Assert.Single(await MessagesAsync(setup, a));

        setup.Time.Advance(TimeSpan.FromHours(25));
        await setup.Processor.RunRoundAsync(Ct);

        Assert.Empty(await MessagesAsync(setup, a));
    }
}

/// <summary>A scripted handler: succeeds unless told to throw or to ask for a retry, per aggregate.</summary>
public sealed class FakeOutboxHandler : IOutboxHandler
{
    public const string MessageType = "test.fake";
    public const string BusyReason = "busy";
    public const int Max = 2;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, int> _calls = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, string?> _script = new();

    public string Type => MessageType;

    public int MaxAttempts => Max;

    public TimeSpan Timeout => TimeSpan.FromSeconds(30);

    public int Calls(Guid aggregateId) => _calls.GetValueOrDefault(aggregateId);

    public void Throw(Guid aggregateId, string message) => _script[aggregateId] = message;

    public void Busy(Guid aggregateId) => _script[aggregateId] = null;

    public Task<OutboxOutcome> HandleAsync(OutboxWork work, CancellationToken ct)
    {
        _calls.AddOrUpdate(work.AggregateId, 1, (_, n) => n + 1);
        if (!_script.TryGetValue(work.AggregateId, out var error)) return Task.FromResult(OutboxOutcome.Done);
        if (error is null) return Task.FromResult(OutboxOutcome.Retry(TimeSpan.FromMinutes(1), BusyReason));
        throw new InvalidOperationException(error);
    }
}
