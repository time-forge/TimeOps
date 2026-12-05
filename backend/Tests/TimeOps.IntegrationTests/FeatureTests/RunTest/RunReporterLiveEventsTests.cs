using System.Collections.Concurrent;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TimeOps.Application.Abstractions;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Runs;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using TimeOps.Provisioning.Ssh;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.ServerTest.ServerRequests;
using StepStatuses = TimeOps.Domains.Entities.StepStatuses;

namespace TimeOps.IntegrationTests.FeatureTests.RunTest;

/// <summary>
/// Live step events carry the step as it was when the event was raised, even when the sender is behind (a slow
/// connection, a busy machine): before 2026-12-05 the snapshot was taken when the event was sent, so a step's "running"
/// event could go out as "ok" (the flaky RunsHubTests counted 5 finished events for 4 steps).
/// </summary>
public sealed class RunReporterLiveEventsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);
    private static readonly string Hello = TimeOps.Provisioning.Profiles.ProfileCatalog.LoadBuiltIns().FindYaml("hello")!;

    /// <summary>
    /// Records step events; the first step event (sent by the reporter's queue) waits until <see cref="Release"/>, so every
    /// later reporter event queues behind it. Status events (also sent directly by the execution service) never wait.
    /// </summary>
    private sealed class SlowRunEvents : IRunEvents
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _sends;

        public ConcurrentQueue<RunStepResponse> Steps { get; } = new();

        public void Release() => _release.TrySetResult();

        public async Task StepAsync(Guid runId, RunStepResponse step)
        {
            if (Interlocked.Increment(ref _sends) == 1) await _release.Task;
            Steps.Enqueue(step);
        }

        public Task LineAsync(Guid runId, RunLogLine line) => Task.CompletedTask;

        public Task StatusAsync(Guid runId, RunResponse run) => Task.CompletedTask;

        public Task AppStatusAsync(Guid runId, AppRunResponse run) => Task.CompletedTask;

        public Task DockerAppStatusAsync(Guid runId, DockerAppRunResponse run) => Task.CompletedTask;
    }

    [Fact]
    public async Task StepEvents_SentLate_StillShowTheStepAsItWasWhenRaised()
    {
        var ssh = new FakeSshConnector();
        var events = new SlowRunEvents();
        await using var api = TimeOpsApiFactory.WithServices(s =>
        {
            s.Replace(ServiceDescriptor.Singleton<ISshConnector>(ssh));
            s.Replace(ServiceDescriptor.Singleton<IRunEvents>(events));
        });
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost()));

        var run = await ApiAssert.Success<RunResponse>(await ws.Client.PostAsJsonAsync(ws.Url($"/servers/{server.Id}/runs"),
            new StartRunRequest(Hello, null, false, null, "hello"), TestJson.Options, Ct));
        var deadline = DateTime.UtcNow + WaitLimit;
        RunDetailResponse detail;
        while ((detail = await ApiAssert.Success<RunDetailResponse>(await ws.Client.GetAsync(ws.Url($"/runs/{run.Id}"), Ct))).Run.Status
               is RunStatus.Queued or RunStatus.Running)
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException();
            await Task.Delay(50, Ct); // polling for completion, not a timing assertion
        }
        Assert.Equal(RunStatus.Succeeded, detail.Run.Status);

        events.Release(); // the sender now sends everything it queued while the run executed
        deadline = DateTime.UtcNow + WaitLimit;
        while (events.Steps.Count < detail.Steps.Count * 2)
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"{events.Steps.Count} step events");
            await Task.Delay(20, Ct);
        }

        // Each step: first its "running" event, then its finished one, once each.
        foreach (var step in detail.Steps)
        {
            var sent = events.Steps.Where(e => e.Id == step.Id).Select(e => e.Status).ToList();
            Assert.Equal([StepStatuses.Running, step.Status], sent);
        }
    }
}
