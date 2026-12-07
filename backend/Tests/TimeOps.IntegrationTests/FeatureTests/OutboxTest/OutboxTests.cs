using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using TimeOps.Api.Workers;
using TimeOps.Application.Features.Settings;
using TimeOps.Application.Features.Outbox;
using TimeOps.Domains.Entities;
using TimeOps.Domains.Repositories;
using TimeOps.Infra.Services.Outbox;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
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

    /// <summary>The shortest lease allowed: the heartbeat renews every 5 s (real time: timers are not faked).</summary>
    private const int LeaseSeconds = 15;
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);

    private sealed record Setup(TimeOpsApiFactory Api, FakeTime Time, FakeOutboxHandler Handler, TestWorkspace Ws) : IAsyncDisposable
    {
        public Guid WorkspaceId => Ws.Id;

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
            s.PostConfigure<OutboxOptions>(o => o.LeaseSeconds = LeaseSeconds);
            s.Replace(ServiceDescriptor.Singleton<TimeOps.Provisioning.Ssh.ISshConnector>(new FakeSshConnector())); // servers of the sweep test
            foreach (var worker in s.Where(d => d.ServiceType == typeof(IHostedService)
                                                && (d.ImplementationType == typeof(OutboxWorker) || d.ImplementationType == typeof(DockerRouteSyncWorker))).ToList())
                s.Remove(worker);
        });
        var ws = await TestWorkspace.CreateAsync(api);
        return new Setup(api, time, handler, ws);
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

    private static async Task WaitAsync(Func<Task<bool>> condition, string what)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException(what);
            await Task.Delay(100, Ct); // polling the worker, not a timing assertion
        }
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
    public async Task Round_LongHandler_HeartbeatRenewsLease_ThenProcessed()
    {
        await using var setup = await SetupAsync();
        var a = Guid.NewGuid();
        var gate = setup.Handler.Block(a);
        await EnqueueAsync(setup, a);

        var round = setup.Processor.RunRoundAsync(Ct);
        await gate.Entered.Task.WaitAsync(WaitLimit, Ct);
        var first = Assert.Single(await MessagesAsync(setup, a)).LockedUntil;
        setup.Time.Advance(TimeSpan.FromMinutes(1)); // past the first lease: only a renewal keeps the claim

        await WaitAsync(async () => Assert.Single(await MessagesAsync(setup, a)).LockedUntil > first, "Lease not renewed.");
        await using (var scope = setup.Api.Services.CreateAsyncScope())
            Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<IOutboxMessageRepository>()
                .ReleaseExpiredAsync(setup.Time.GetUtcNow().UtcDateTime, "x", Ct));
        gate.Release();
        Assert.Equal(1, await round);

        var message = Assert.Single(await MessagesAsync(setup, a));
        Assert.Equal(OutboxStatus.Processed, message.Status);
        Assert.Equal(1, message.Attempts);
    }

    [Fact]
    public async Task Round_ClaimLostDuringRun_HandlerCancelled_NewOwnerKeepsMessage()
    {
        await using var setup = await SetupAsync();
        var a = Guid.NewGuid();
        var gate = setup.Handler.Block(a);
        await EnqueueAsync(setup, a);

        var round = setup.Processor.RunRoundAsync(Ct);
        await gate.Entered.Task.WaitAsync(WaitLimit, Ct);
        // The lease runs out (e.g. the process froze); another worker sweeps and claims the message.
        setup.Time.Advance(TimeSpan.FromMinutes(1));
        var now = setup.Time.GetUtcNow().UtcDateTime;
        await using (var scope = setup.Api.Services.CreateAsyncScope())
        {
            var messages = scope.ServiceProvider.GetRequiredService<IOutboxMessageRepository>();
            Assert.Equal(1, await messages.ReleaseExpiredAsync(now, OutboxProcessor.LeaseExpiredError, Ct));
            Assert.Equal(1, await messages.TryClaimAsync(new OutboxGroup(setup.WorkspaceId, FakeOutboxHandler.MessageType, a), "other", now,
                now.AddMinutes(10), Ct));
        }

        await round.WaitAsync(WaitLimit, Ct);

        Assert.True(gate.Cancelled);
        var message = Assert.Single(await MessagesAsync(setup, a));
        Assert.Equal(OutboxStatus.Processing, message.Status);
        Assert.Equal("other", message.LockedBy);
    }

    [Fact]
    public async Task Round_HandlerTimesOut_Failure_WithTimeoutError()
    {
        await using var setup = await SetupAsync();
        var a = Guid.NewGuid();
        setup.Handler.Timeout = TimeSpan.FromMilliseconds(200);
        var gate = setup.Handler.Block(a);
        await EnqueueAsync(setup, a);

        await setup.Processor.RunRoundAsync(Ct).WaitAsync(WaitLimit, Ct);

        Assert.True(gate.Cancelled);
        var message = Assert.Single(await MessagesAsync(setup, a));
        Assert.Equal(OutboxStatus.Pending, message.Status);
        Assert.Equal(1, message.Attempts);
        Assert.StartsWith("Timed out after", message.Error);
        Assert.Null(message.LockedBy);
    }

    [Fact]
    public async Task Round_WorkerStopping_PendingAgain_AttemptNotCounted()
    {
        await using var setup = await SetupAsync();
        var a = Guid.NewGuid();
        var gate = setup.Handler.Block(a);
        await EnqueueAsync(setup, a);
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var round = setup.Processor.RunRoundAsync(stopping.Token);
        await gate.Entered.Task.WaitAsync(WaitLimit, Ct);
        await stopping.CancelAsync();
        await round.WaitAsync(WaitLimit, Ct);

        var message = Assert.Single(await MessagesAsync(setup, a));
        Assert.Equal(OutboxStatus.Pending, message.Status);
        Assert.Equal(0, message.Attempts);
        Assert.Equal(OutboxProcessor.ShutdownReason, message.Error);
        Assert.True(message.NextAttemptAt <= setup.Time.GetUtcNow().UtcDateTime);
    }

    [Fact]
    public async Task RouteSyncSweep_HostWithPendingDomain_EnqueuesOnce()
    {
        await using var setup = await SetupAsync();
        var now = setup.Time.GetUtcNow().UtcDateTime;
        var server = await ServerRequests.CreateAsync(setup.Ws, ServerRequests.Create(ServerRequests.NewHost("docker")));
        var host = new DockerHost(setup.WorkspaceId, "docker", server.Id, "tester", now);
        await using (var scope = setup.Api.Services.CreateAsyncScope())
        {
            var hosts = scope.ServiceProvider.GetRequiredService<IDockerHostRepository>();
            await hosts.AddAsync(host, Ct);
            await hosts.SaveChangesAsync(Ct);
            var app = new DockerApp(setup.WorkspaceId, host.Id, "shop", "dp1:ciphertext", DockerApp.DefaultTimeoutSeconds, "tester", now);
            app.RecordApply(1, app.ConfigVersion, now);
            app.AddDomain(Hostname.Parse("shop.example.com"), DockerAppDomain.RootPath, false, "web", 80, true, null, false, "tester", now);
            var apps = scope.ServiceProvider.GetRequiredService<IDockerAppRepository>();
            await apps.AddAsync(app, Ct);
            await apps.SaveChangesAsync(Ct);
        }
        var sweep = ActivatorUtilities.CreateInstance<DockerRouteSyncWorker>(setup.Api.Services);

        Assert.Equal(1, await sweep.RunRoundAsync(Ct));
        Assert.Equal(0, await sweep.RunRoundAsync(Ct)); // one open message is enough

        var message = Assert.Single(await MessagesAsync(setup, host.Id));
        Assert.Equal(OutboxMessageTypes.DockerRouteSync, message.Type);
        Assert.Equal(OutboxStatus.Pending, message.Status);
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
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, Gate> _gates = new();

    /// <summary>The handler waits until <see cref="Release"/> or its cancellation.</summary>
    public sealed class Gate
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool Cancelled { get; private set; }

        public void Release() => _release.TrySetResult();

        public async Task WaitAsync(CancellationToken ct)
        {
            Entered.TrySetResult();
            try
            {
                await _release.Task.WaitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                Cancelled = true;
                throw;
            }
        }
    }

    public Gate Block(Guid aggregateId) => _gates[aggregateId] = new Gate();

    public string Type => MessageType;

    public int MaxAttempts => Max;

    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(30);

    public int Calls(Guid aggregateId) => _calls.GetValueOrDefault(aggregateId);

    public void Throw(Guid aggregateId, string message) => _script[aggregateId] = message;

    public void Busy(Guid aggregateId) => _script[aggregateId] = null;

    public async Task<OutboxOutcome> HandleAsync(OutboxWork work, CancellationToken ct)
    {
        _calls.AddOrUpdate(work.AggregateId, 1, (_, n) => n + 1);
        if (_gates.TryGetValue(work.AggregateId, out var gate)) await gate.WaitAsync(ct);
        if (!_script.TryGetValue(work.AggregateId, out var error)) return OutboxOutcome.Done;
        if (error is null) return OutboxOutcome.Retry(TimeSpan.FromMinutes(1), BusyReason);
        throw new InvalidOperationException(error);
    }
}
