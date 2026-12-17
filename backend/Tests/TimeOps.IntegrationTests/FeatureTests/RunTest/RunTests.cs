using TimeOps.Application.Abstractions;
using TimeOps.IntegrationTests.FeatureTests.ProfileTest;
using TimeOps.Contracts.Profiles;
using TimeOps.Application.Features.Profiles;
using TimeOps.Provisioning.Profiles;
using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Features.Runs;
using TimeOps.Contracts.Runs;
using TimeOps.Contracts.Servers;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.Provisioning.Modules;
using Xunit;
using static TimeOps.IntegrationTests.FeatureTests.ServerTest.ServerRequests;

namespace TimeOps.IntegrationTests.FeatureTests.RunTest;

/// <summary>Runs end to end through the real worker, with the scripted SSH fake.</summary>
public sealed class RunTests(ServerApiFactory api) : IClassFixture<ServerApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);

    private static string StartUrl(TestWorkspace ws, Guid serverId) => ws.Url($"/servers/{serverId}/runs");
    private static string RunUrl(TestWorkspace ws, Guid runId) => ws.Url($"{RunEndpoints.Group}/{runId}");

    private static readonly ProfileCatalog Templates = ProfileCatalog.LoadBuiltIns();

    /// <summary>Starts a built-in template by name (its YAML, as the UI sends it).</summary>
    private static Task<HttpResponseMessage> StartAsync(TestWorkspace ws, Guid serverId, string template,
        Dictionary<string, string>? inputs = null, bool checkMode = false) =>
        StartYamlAsync(ws, serverId, Templates.FindYaml(template)!, inputs, checkMode, template: template);

    private static Task<HttpResponseMessage> StartYamlAsync(TestWorkspace ws, Guid serverId, string yaml,
        Dictionary<string, string>? inputs = null, bool checkMode = false, Guid? profileId = null, string? template = null) =>
        ws.Client.PostAsJsonAsync(StartUrl(ws, serverId), new StartRunRequest(yaml, inputs, checkMode, profileId, template), TestJson.Options, Ct);

    private static async Task<RunDetailResponse> WaitForEndAsync(TestWorkspace ws, Guid runId)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while (true)
        {
            var detail = await ApiAssert.Success<RunDetailResponse>(await ws.Client.GetAsync(RunUrl(ws, runId), Ct));
            if (detail.Run.Status is not (RunStatus.Queued or RunStatus.Running)) return detail;
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Run {runId} still {detail.Run.Status}.");
            await Task.Delay(50, Ct); // polling for completion, not a timing assertion
        }
    }

    private static async Task<List<RunLogLine>> LogsAsync(TestWorkspace ws, Guid runId, long afterSeq = 0) =>
        await ApiAssert.Success<List<RunLogLine>>(await ws.Client.GetAsync($"{RunUrl(ws, runId)}/logs?afterSeq={afterSeq}", Ct));

    [Fact]
    public async Task Hello_Succeeds_WithStepsAndOrderedLogs()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost()));

        var started = await ApiAssert.Success<RunResponse>(await StartAsync(ws, server.Id, "hello"));
        var done = await WaitForEndAsync(ws, started.Id);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal(4, done.Steps.Count);
        Assert.Equal([1, 2, 3, 4], done.Steps.Select(s => s.Sequence));
        Assert.All(done.Steps, s => Assert.Contains(s.Status, new[] { "ok", "changed" }));
        Assert.Equal(server.Name, done.Run.ServerName);
        Assert.Equal("hello from TimeOps", done.Run.Inputs["message"]);
        var lines = await LogsAsync(ws, started.Id);
        Assert.NotEmpty(lines);
        Assert.Equal(Enumerable.Range(1, lines.Count).Select(i => (long)i), lines.Select(l => l.Seq));
        Assert.Equal(done.Run.LastSeq, lines[^1].Seq);
        Assert.Equal(lines.Skip(2), await LogsAsync(ws, started.Id, afterSeq: 2));
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Run_SensitiveOutput_NeverStored()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        var server = await CreateAsync(ws, Create(host));
        const string token = "K10secret::server:abcdef";
        api.Ssh.ProfileRunner = (h, script) => h == host && script.Contains("node-token", StringComparison.Ordinal)
            ? (0, token)
            : (0, "ok " + script.Split('\n', StringSplitOptions.RemoveEmptyEntries).Last());

        var started = await ApiAssert.Success<RunResponse>(await StartAsync(ws, server.Id, "k3s-server",
            new Dictionary<string, string> { ["version"] = "v1.37.2+k3s1" }));
        var done = await WaitForEndAsync(ws, started.Id);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        var lines = await LogsAsync(ws, started.Id);
        Assert.DoesNotContain(lines, l => l.Text.Contains(token, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Run_FailingStep_FailsTheRunAndStops()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        var server = await CreateAsync(ws, Create(host));
        api.Ssh.FailModulePhase(host, CopyModule.ModuleName, CopyModule.Phases.Apply);

        var started = await ApiAssert.Success<RunResponse>(await StartAsync(ws, server.Id, "hello"));
        var done = await WaitForEndAsync(ws, started.Id);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Equal(2, done.Steps.Count);
        Assert.Equal("failed", done.Steps[1].Status);
        Assert.NotNull(done.Run.ErrorMessage);
    }

    [Fact]
    public async Task Start_UnknownProfile_NotFound()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost()));

        await ApiAssert.Error(await StartYamlAsync(ws, server.Id, Templates.FindYaml("hello")!, template: "nope"), HttpStatusCode.NotFound,
            ProfileErrors.Codes.TemplateNotFound);
    }

    [Fact]
    public async Task Start_MissingRequiredInput_IsAFieldError()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost()));

        var error = await ApiAssert.Error(await StartAsync(ws, server.Id, "k3s-server"), HttpStatusCode.BadRequest, RunErrors.Codes.InputInvalid);

        Assert.True(error.Details!.ContainsKey("inputs.version"));
    }

    [Fact]
    public async Task Start_UnsupportedServer_IsRejected()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost("alpine")));

        await ApiAssert.Error(await StartAsync(ws, server.Id, "base"), HttpStatusCode.BadRequest, RunErrors.Codes.UnsupportedServer);
    }

    [Fact]
    public async Task Start_WhileAnotherRunIsActive_IsConflict_ThenCancelStopsIt()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        var server = await CreateAsync(ws, Create(host));
        var executing = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        api.Ssh.DuringNextRun(host, async () =>
        {
            executing.TrySetResult();
            await release.Task;
        });

        var first = await ApiAssert.Success<RunResponse>(await StartAsync(ws, server.Id, "hello"));
        await executing.Task.WaitAsync(WaitLimit, Ct);
        await ApiAssert.Error(await StartAsync(ws, server.Id, "hello"), HttpStatusCode.Conflict, RunErrors.Codes.ServerBusy);

        await ApiAssert.Success<RunResponse>(await ws.Client.PostAsync($"{RunUrl(ws, first.Id)}/cancel", null, Ct));
        release.SetResult();
        var done = await WaitForEndAsync(ws, first.Id);

        Assert.Equal(RunStatus.Cancelled, done.Run.Status);
        await ApiAssert.Error(await ws.Client.PostAsync($"{RunUrl(ws, first.Id)}/cancel", null, Ct), HttpStatusCode.Conflict, RunErrors.Codes.NotCancellable);
        // The server is free again.
        var again = await ApiAssert.Success<RunResponse>(await StartAsync(ws, server.Id, "hello", checkMode: true));
        Assert.Equal(RunStatus.Succeeded, (await WaitForEndAsync(ws, again.Id)).Run.Status);
    }

    [Fact]
    public async Task CheckMode_NeverRunsChangingCommands()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        var server = await CreateAsync(ws, Create(host));
        var started = await ApiAssert.Success<RunResponse>(await StartAsync(ws, server.Id, "hello", checkMode: true));
        var done = await WaitForEndAsync(ws, started.Id);

        Assert.True(done.Run.CheckMode);
        // The copy step would change (counted as changed, as in check mode); the shell steps cannot be predicted.
        Assert.Equal(["skipped", "changed", "skipped", "skipped"], done.Steps.Select(s => s.Status));
        Assert.StartsWith("would change: create /tmp/timeops-hello", done.Steps[1].Message, StringComparison.Ordinal);
        Assert.Equal(1, done.Run.CountChanged);
        Assert.Equal(3, done.Run.CountSkipped);
        Assert.DoesNotContain((host, CopyModule.ModuleName, CopyModule.Phases.Apply), api.Ssh.ModulePhases);
    }

    [Fact]
    public async Task Start_OversizedInputs_IsAValidationError()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost()));

        var error = await ApiAssert.Error(await StartAsync(ws, server.Id, "hello",
                new Dictionary<string, string> { ["message"] = new string('x', 20000) }),
            HttpStatusCode.BadRequest, TimeOps.Application.Common.CommonErrors.Codes.ValidationFailed);

        Assert.NotEmpty(error.Details!);
    }

    [Fact]
    public async Task CancelledRun_ClosesTheStepThatWasRunning()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        var server = await CreateAsync(ws, Create(host));
        var executing = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        api.Ssh.DuringNextRun(host, async () =>
        {
            executing.TrySetResult();
            await release.Task;
        });
        var run = await ApiAssert.Success<RunResponse>(await StartAsync(ws, server.Id, "hello"));
        await executing.Task.WaitAsync(WaitLimit, Ct);

        await ws.Client.PostAsync($"{RunUrl(ws, run.Id)}/cancel", null, Ct);
        release.SetResult();
        var done = await WaitForEndAsync(ws, run.Id);

        Assert.Equal(RunStatus.Cancelled, done.Run.Status);
        Assert.DoesNotContain(done.Steps, s => s.Status == "running");
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Run_OfAnotherWorkspace_IsNotFound()
    {
        var owner = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(owner, Create(NewHost()));
        var run = await ApiAssert.Success<RunResponse>(await StartAsync(owner, server.Id, "hello"));

        await ApiAssert.Error(await other.Client.GetAsync(RunUrl(other, run.Id), Ct), HttpStatusCode.NotFound, RunErrors.Codes.NotFound);
        await WaitForEndAsync(owner, run.Id);
    }

    [Fact]
    public async Task ProvisionRun_WithoutProfileYaml_IsRefused()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var created = await CreateAsync(ws, Create(NewHost()));
        await using var scope = api.Services.CreateAsyncScope();
        var server = (await scope.ServiceProvider.GetRequiredService<IServerRepository>().FindAsync(ws.Id, created.Id, Ct))!;

        // Every run executes its own YAML snapshot; there is no "built-in profile by name" fallback any more.
        Assert.ThrowsAny<ArgumentException>(() => new TimeOps.Domains.Entities.ProvisionRun(ws.Id, server, "hello", "h", false, "{}", 4, "test",
            DateTime.UtcNow, profileYaml: null!));
        Assert.ThrowsAny<ArgumentException>(() => new TimeOps.Domains.Entities.ProvisionRun(ws.Id, server, "hello", "h", false, "{}", 4, "test",
            DateTime.UtcNow, profileYaml: " "));
    }

    [Fact]
    public async Task ExpiredLease_IsInterrupted_NeverRerun()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost()));
        var run = await ApiAssert.Success<RunResponse>(await StartAsync(ws, server.Id, "hello"));
        await WaitForEndAsync(ws, run.Id);
        await using var scope = api.Services.CreateAsyncScope();
        var runs = scope.ServiceProvider.GetRequiredService<IRunRepository>();
        // Simulate a dead owner: a running row whose lease is in the past.
        var orphan = new TimeOps.Domains.Entities.ProvisionRun(ws.Id,
            (await scope.ServiceProvider.GetRequiredService<IServerRepository>().FindAsync(ws.Id, server.Id, Ct))!,
            "hello", "h", false, "{}", 4, "test", DateTime.UtcNow, Templates.FindYaml("hello")!);
        await runs.TryAddAsync(orphan, Ct);
        // The dead owner had started a step, then its lease ran out (step first: a live owner only adds steps while it holds the lease).
        await runs.AddStepAsync(new TimeOps.Domains.Entities.ProvisionRunStep(ws.Id, orphan.Id, 1, "s", "Step", DateTime.UtcNow), Ct);
        await runs.SaveChangesAsync(Ct);
        Assert.True(await runs.TryClaimAsync(orphan.Id, "dead-process", DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow, Ct));

        // The worker sweeps expired leases periodically (not only at startup).
        var detail = await WaitForEndAsync(ws, orphan.Id);

        Assert.Equal(RunStatus.Interrupted, detail.Run.Status);
        var step = Assert.Single(detail.Steps);
        Assert.Equal("failed", step.Status);
        Assert.NotNull(step.FinishedAt);
    }

    [Fact]
    public async Task Start_FromInlineYaml_StoresSnapshot_AndRunsIt()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost()));
        var yaml = ProfileTests.Yaml("custom", "echo custom-step");

        var started = await ApiAssert.Success<RunResponse>(await StartYamlAsync(ws, server.Id, yaml, new() { ["token"] = "t0k" }));
        var done = await WaitForEndAsync(ws, started.Id);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal("custom", done.Run.Profile);
        Assert.Equal(yaml, done.ProfileYaml);
        Assert.Contains(await LogsAsync(ws, started.Id), l => l.Text.Contains("echo custom-step", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Start_EditingProfileAfterQueue_DoesNotChangeTheRun()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var host = NewHost();
        var server = await CreateAsync(ws, Create(host));
        var profile = await ApiAssert.Success<WorkspaceProfileDetailResponse>(await ws.Client.PostAsJsonAsync(ws.Url(ProfileEndpoints.Group),
            new CreateProfileRequest(ProfileTests.Yaml("mine", "echo original"), null), TestJson.Options, Ct));
        var gate = new TaskCompletionSource();
        api.Ssh.DuringNextRun(host, () => gate.Task);

        var started = await ApiAssert.Success<RunResponse>(await StartYamlAsync(ws, server.Id, profile.Yaml, new() { ["token"] = "x" },
            profileId: profile.Profile.Id));
        await ApiAssert.Success<WorkspaceProfileDetailResponse>(await ws.Client.PutAsJsonAsync(ws.Url($"{ProfileEndpoints.Group}/{profile.Profile.Id}"),
            new UpdateProfileRequest(ProfileTests.Yaml("mine", "echo edited")), TestJson.Options, Ct));
        gate.SetResult();
        var done = await WaitForEndAsync(ws, started.Id);

        var lines = await LogsAsync(ws, started.Id);
        Assert.Contains(lines, l => l.Text.Contains("echo original", StringComparison.Ordinal));
        Assert.DoesNotContain(lines, l => l.Text.Contains("echo edited", StringComparison.Ordinal));
        Assert.Contains("echo original", done.ProfileYaml, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Start_InvalidYaml_IsAFieldError()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost()));

        await ApiAssert.Error(await StartYamlAsync(ws, server.Id, "kind: nope"), HttpStatusCode.BadRequest, ProfileErrors.Codes.Invalid);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Start_ProfileIdOfAnotherWorkspace_IsNotFound()
    {
        var owner = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        var profile = await ApiAssert.Success<WorkspaceProfileDetailResponse>(await owner.Client.PostAsJsonAsync(owner.Url(ProfileEndpoints.Group),
            new CreateProfileRequest(ProfileTests.Yaml("theirs"), null), TestJson.Options, Ct));
        var server = await CreateAsync(other, Create(NewHost()));

        await ApiAssert.Error(await StartYamlAsync(other, server.Id, profile.Yaml, new() { ["token"] = "x" }, profileId: profile.Profile.Id),
            HttpStatusCode.NotFound, ProfileErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Start_NameLongerThan100_IsAFieldErrorNot500()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await CreateAsync(ws, Create(NewHost()));

        await ApiAssert.Error(await StartYamlAsync(ws, server.Id, ProfileTests.Yaml(new string('n', 101)), new() { ["token"] = "x" }),
            HttpStatusCode.BadRequest, ProfileErrors.Codes.Invalid);
    }
}
