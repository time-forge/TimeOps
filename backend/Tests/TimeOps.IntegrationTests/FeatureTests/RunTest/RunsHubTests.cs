using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Hubs;
using TimeOps.Contracts.Runs;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.ServerTest.ServerRequests;

namespace TimeOps.IntegrationTests.FeatureTests.RunTest;

public sealed class RunsHubTests(ServerApiFactory api) : IClassFixture<ServerApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);
    private static readonly string Hello = TimeOps.Provisioning.Profiles.ProfileCatalog.LoadBuiltIns().FindYaml("hello")!;

    private async Task<HubConnection> ConnectAsync()
    {
        var cookie = await api.GetAuthCookieAsync();
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(api.Server.BaseAddress, RunsHub.Route.TrimStart('/')), options =>
            {
                options.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling; // the test server has no real sockets
                options.Headers["Cookie"] = cookie;
            })
            .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower)))
            .Build();
        await connection.StartAsync(Ct);
        return connection;
    }

    [Fact]
    public async Task Subscribe_ReceivesEveryLineOnce_StepsAndFinalStatus()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        var server = await CreateAsync(ws, Create(host));
        var gate = new TaskCompletionSource();
        var executing = new TaskCompletionSource();
        api.Ssh.DuringNextRun(host, async () =>
        {
            executing.TrySetResult();
            await gate.Task;
        });

        await using var hub = await ConnectAsync();
        var lines = new ConcurrentDictionary<long, RunLogLine>();
        var steps = new ConcurrentQueue<RunStepResponse>();
        var finished = new TaskCompletionSource<RunResponse>();
        hub.On<Guid, RunLogLine>(RunsHub.Events.Log, (_, line) => lines.TryAdd(line.Seq, line));
        hub.On<Guid, RunStepResponse>(RunsHub.Events.Step, (_, step) => steps.Enqueue(step));
        hub.On<Guid, RunResponse>(RunsHub.Events.Status, (_, run) =>
        {
            if (run.Status is not (RunStatus.Queued or RunStatus.Running)) finished.TrySetResult(run);
        });

        var started = await ApiAssert.Success<RunResponse>(await ws.Client.PostAsJsonAsync(ws.Url($"/servers/{server.Id}/runs"),
            new StartRunRequest(Hello, null, false, null, "hello"), TestJson.Options, Ct));
        await executing.Task.WaitAsync(WaitLimit, Ct);
        var buffered = await hub.InvokeAsync<List<RunLogLine>>(nameof(RunsHub.Subscribe), ws.Id, started.Id, 0L, Ct);
        foreach (var line in buffered) lines.TryAdd(line.Seq, line);
        gate.SetResult();

        var final = await finished.Task.WaitAsync(WaitLimit, Ct);

        Assert.Equal(RunStatus.Succeeded, final.Status);
        Assert.Equal(Enumerable.Range(1, (int)final.LastSeq).Select(i => (long)i), lines.Keys.Order());
        Assert.Contains(steps, s => s.Status == "running");
        Assert.Equal(4, steps.Count(s => s.Status is "ok" or "changed"));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Subscribe_RunOfAnotherWorkspace_IsRefused()
    {
        var owner = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(owner, Create(NewHost()));
        var run = await ApiAssert.Success<RunResponse>(await owner.Client.PostAsJsonAsync(owner.Url($"/servers/{server.Id}/runs"),
            new StartRunRequest(Hello, null, true, null, "hello"), TestJson.Options, Ct));
        await using var hub = await ConnectAsync();

        await Assert.ThrowsAsync<HubException>(() => hub.InvokeAsync<List<RunLogLine>>(nameof(RunsHub.Subscribe), other.Id, run.Id, 0L, Ct));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Hub_WithoutSession_IsRejected()
    {
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(api.Server.BaseAddress, RunsHub.Route.TrimStart('/')), options =>
            {
                options.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
            })
            .Build();

        await Assert.ThrowsAnyAsync<Exception>(() => connection.StartAsync(Ct));
        await connection.DisposeAsync();
    }
}
