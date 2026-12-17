using System.Collections.Concurrent;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Api.Hubs;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Runs;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.Infrastructure;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.AppTest;

public sealed class AppRunsHubTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(30);

    private async Task<HubConnection> ConnectAsync()
    {
        var cookie = await api.GetAuthCookieAsync();
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(api.Server.BaseAddress, RunsHub.Route.TrimStart('/')), options =>
            {
                options.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.Headers["Cookie"] = cookie;
            })
            .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower)))
            .Build();
        await connection.StartAsync(Ct);
        return connection;
    }

    [Fact]
    public async Task SubscribeApp_ReceivesEveryLineOnce_AndFinalStatus()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.CreateAsync(ws);
        var app = await AppTests.CreateAsync(ws, new CreateAppRequest(cluster.Id, "web", "hub-" + Guid.NewGuid().ToString("N")[..10],
            AppSourceType.HelmRepo, "https://charts.example.com", "web", "1.0.0", null, null, false, false, null));
        var release = new TaskCompletionSource();
        var reached = api.Renderer.HoldNext(release.Task);

        await using var hub = await ConnectAsync();
        var lines = new ConcurrentDictionary<long, RunLogLine>();
        var steps = new ConcurrentQueue<RunStepResponse>();
        var finished = new TaskCompletionSource<AppRunResponse>();
        hub.On<Guid, RunLogLine>(RunsHub.Events.Log, (_, line) => lines.TryAdd(line.Seq, line));
        hub.On<Guid, RunStepResponse>(RunsHub.Events.Step, (_, step) => steps.Enqueue(step));
        hub.On<Guid, AppRunResponse>(RunsHub.Events.AppStatus, (_, run) =>
        {
            if (run.Status is not (RunStatus.Queued or RunStatus.Running)) finished.TrySetResult(run);
        });

        var started = await ApiAssert.Success<AppRunResponse>(await ws.Client.PostAsJsonAsync(
            ws.Url($"{AppEndpoints.Group}/{app.Id}{AppRunEndpoints.AppRuns}"), new StartAppRunRequest(AppRunMode.Apply), TestJson.Options, Ct));
        await reached.WaitAsync(WaitLimit, Ct);
        // Viewer protocol: stored lines over REST first, then subscribe after the last one.
        var stored = await ApiAssert.Success<List<RunLogLine>>(await ws.Client.GetAsync(
            ws.Url($"{AppRunEndpoints.Group}/{started.Id}/logs?afterSeq=0"), Ct));
        foreach (var line in stored) lines.TryAdd(line.Seq, line);
        var buffered = await hub.InvokeAsync<List<RunLogLine>>(nameof(RunsHub.SubscribeApp), ws.Id, started.Id,
            stored.Count == 0 ? 0L : stored[^1].Seq, Ct);
        foreach (var line in buffered) lines.TryAdd(line.Seq, line);
        release.SetResult();

        var final = await finished.Task.WaitAsync(WaitLimit, Ct);

        Assert.Equal(RunStatus.Succeeded, final.Status);
        Assert.True(final.LastSeq > 0);
        Assert.Equal(Enumerable.Range(1, (int)final.LastSeq).Select(i => (long)i), lines.Keys.Order());
        Assert.Contains(steps, st => st.Name == "Apply" && st.Status == "running");
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task SubscribeApp_RunOfAnotherWorkspace_IsRefused()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.CreateAsync(ws);
        var app = await AppTests.CreateAsync(ws, new CreateAppRequest(cluster.Id, "web", "hub-" + Guid.NewGuid().ToString("N")[..10],
            AppSourceType.Yaml, null, null, null, null, AppRunTests.ConfigMap(), false, false, null));
        var started = await ApiAssert.Success<AppRunResponse>(await ws.Client.PostAsJsonAsync(
            ws.Url($"{AppEndpoints.Group}/{app.Id}{AppRunEndpoints.AppRuns}"), new StartAppRunRequest(AppRunMode.Plan), TestJson.Options, Ct));
        await using var hub = await ConnectAsync();

        await Assert.ThrowsAsync<Microsoft.AspNetCore.SignalR.HubException>(() =>
            hub.InvokeAsync<List<RunLogLine>>(nameof(RunsHub.SubscribeApp), other.Id, started.Id, 0L, Ct));
    }
}
