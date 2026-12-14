using System.Net;
using System.Net.Http.Json;
using System.Text;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Docker;
using TimeOps.Application.Features.Servers;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Runs;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.DockerTest;

/// <summary>Docker hosts, Docker applications and their runs end to end: real worker, scripted SSH and Docker daemon.</summary>
public sealed class DockerTests(DockerApiFactory api) : IClassFixture<DockerApiFactory>
{
    /// <summary>A password the remote shell must only ever see base64-encoded.</summary>
    private const string Password = "s3cr3t-'$(rm -rf /)'";
    private static readonly string Compose = $"services:\n  web:\n    image: nginx:1.27\n    environment:\n      DB_PASSWORD: \"{Password}\"\n";
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string HostsUrl(TestWorkspace ws) => ws.Url(DockerHostEndpoints.Group);
    private static string AppsUrl(TestWorkspace ws) => ws.Url(DockerAppEndpoints.Group);
    private static string AppUrl(TestWorkspace ws, Guid appId) => ws.Url($"{DockerAppEndpoints.Group}/{appId}");
    private static string RunUrl(TestWorkspace ws, Guid runId) => ws.Url($"{DockerAppRunEndpoints.Group}/{runId}");

    private async Task<(TestWorkspace Ws, DockerHostResponse Host)> HostAsync(string prefix = "docker")
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost(prefix)));
        var host = await ApiAssert.Success<DockerHostResponse>(
            await ws.Client.PostAsJsonAsync(HostsUrl(ws), new CreateDockerHostRequest(server.Id, null), TestJson.Options, Ct));
        return (ws, host);
    }

    private static Task<HttpResponseMessage> PostAppAsync(TestWorkspace ws, Guid hostId, string name, string? compose = null) =>
        ws.Client.PostAsJsonAsync(AppsUrl(ws), new CreateDockerAppRequest(hostId, name, compose ?? Compose, null), TestJson.Options, Ct);

    private static async Task<DockerAppResponse> AppAsync(TestWorkspace ws, Guid hostId, string name = "shop", string? compose = null) =>
        await ApiAssert.Success<DockerAppResponse>(await PostAppAsync(ws, hostId, name, compose));

    private static Task<HttpResponseMessage> StartAsync(TestWorkspace ws, Guid appId, DockerAppRunMode mode) =>
        ws.Client.PostAsJsonAsync($"{AppUrl(ws, appId)}{DockerAppRunEndpoints.AppRuns}", new StartDockerAppRunRequest(mode), TestJson.Options, Ct);

    private static async Task<DockerAppRunDetailResponse> RunToEndAsync(TestWorkspace ws, Guid appId, DockerAppRunMode mode)
    {
        var started = await ApiAssert.Success<DockerAppRunResponse>(await StartAsync(ws, appId, mode));
        var deadline = DateTime.UtcNow + WaitLimit;
        while (true)
        {
            var detail = await ApiAssert.Success<DockerAppRunDetailResponse>(await ws.Client.GetAsync(RunUrl(ws, started.Id), Ct));
            if (detail.Run.Status is not (RunStatus.Queued or RunStatus.Running)) return detail;
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Run {started.Id} still {detail.Run.Status}.");
            await Task.Delay(50, Ct); // polling for completion, not a timing assertion
        }
    }

    [Fact]
    public async Task CreateHost_ChecksDocker_ReportsVersions()
    {
        var (ws, host) = await HostAsync();

        Assert.Equal(FakeDockerDaemon.DockerVersion, host.DockerVersion);
        Assert.Equal(FakeDockerDaemon.ComposeVersion, host.ComposeVersion);
        Assert.Null(host.CheckError);
        Assert.NotNull(host.CheckedAt);
        var list = await ApiAssert.Success<List<DockerHostResponse>>(await ws.Client.GetAsync(HostsUrl(ws), Ct));
        Assert.Equal(host.Id, Assert.Single(list).Id);
    }

    [Fact]
    public async Task CreateHost_WithoutDocker_RecordsCheckError()
    {
        var (_, host) = await HostAsync(FakeDockerDaemon.NoDockerPrefix);

        Assert.Null(host.DockerVersion);
        Assert.Contains("Docker is not installed", host.CheckError);
    }

    [Fact]
    public async Task CreateHost_ServerAlreadyHost_ReturnsConflict_AndUnknownServer_ReturnsNotFound()
    {
        var (ws, host) = await HostAsync();

        await ApiAssert.Error(await ws.Client.PostAsJsonAsync(HostsUrl(ws), new CreateDockerHostRequest(host.ServerId, "again"), TestJson.Options, Ct),
            HttpStatusCode.Conflict, DockerHostErrors.Codes.ServerTaken);
        await ApiAssert.Error(await ws.Client.PostAsJsonAsync(HostsUrl(ws), new CreateDockerHostRequest(Guid.NewGuid(), null), TestJson.Options, Ct),
            HttpStatusCode.NotFound, ServerErrors.Codes.NotFound);
    }

    [Fact]
    public async Task CreateApp_InvalidInput_ReturnsValidationErrors()
    {
        var (ws, host) = await HostAsync();

        await ApiAssert.Error(await PostAppAsync(ws, host.Id, "Bad_Name"), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await PostAppAsync(ws, host.Id, "shop", "version: '3'\n"), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await PostAppAsync(ws, host.Id, "shop", "services: [\n"), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await PostAppAsync(ws, Guid.NewGuid(), "shop"), HttpStatusCode.NotFound, DockerHostErrors.Codes.NotFound);
        await AppAsync(ws, host.Id);
        await ApiAssert.Error(await PostAppAsync(ws, host.Id, "shop"), HttpStatusCode.Conflict, DockerAppErrors.Codes.NameTaken);
    }

    [Fact]
    public async Task CreateApp_RoundTripsComposeByteForByte()
    {
        var (ws, host) = await HostAsync();
        const string compose = "services:\r\n  web:\r\n    image: nginx\r\n\r\n";

        var app = await AppAsync(ws, host.Id, compose: compose);
        var read = await ApiAssert.Success<DockerAppResponse>(await ws.Client.GetAsync(AppUrl(ws, app.Id), Ct));

        Assert.Equal(compose, read.Compose);
        Assert.False(read.Deployed);
    }

    [Fact]
    public async Task Apply_WritesComposeStartsServices_AndRecordsRevisionAndContainers()
    {
        var (ws, host) = await HostAsync();
        var app = await AppAsync(ws, host.Id);

        var done = await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal(1, done.Run.Revision);
        Assert.Equal([DockerAppRunSteps.Connect, DockerAppRunSteps.CheckDocker, DockerAppRunSteps.Validate, DockerAppRunSteps.Plan,
            DockerAppRunSteps.Write, DockerAppRunSteps.Pull, DockerAppRunSteps.Up, DockerAppRunSteps.Status], done.Steps.Select(s => s.Name));
        Assert.Equal(new DockerPlannedChangeResponse(DockerPlannedKind.Container, $"{app.ComposeProject}-web-1", "web", DockerPlannedAction.Create),
            Assert.Single(done.Changes));
        Assert.All(done.Steps, s => Assert.Equal("ok", s.Status));
        Assert.Equal("running", Assert.Single(done.Containers).State);
        var hostName = (await ServerHostAsync(ws, host.ServerId))!;
        Assert.Equal(Compose, api.Docker.Files[hostName][app.ComposeProject]);
        // The compose file (and its password) only ever travels base64-encoded inside the script.
        Assert.All(api.Docker.Calls.Where(c => c.Host == hostName), c => Assert.DoesNotContain(Password, c.Script));
        Assert.Contains(api.Docker.Calls, c => c.Host == hostName && c.Script.Contains(Convert.ToBase64String(Encoding.UTF8.GetBytes(Compose))));
        var logs = await ApiAssert.Success<List<RunLogLine>>(await ws.Client.GetAsync($"{RunUrl(ws, done.Run.Id)}/logs", Ct));
        Assert.Contains(logs, l => l.Text.Contains("web: running", StringComparison.Ordinal));
        Assert.DoesNotContain(logs, l => l.Text.Contains(Password, StringComparison.Ordinal));

        var read = await ApiAssert.Success<DockerAppResponse>(await ws.Client.GetAsync(AppUrl(ws, app.Id), Ct));
        Assert.True(read.Deployed);
        Assert.Equal(1, read.Revision);
        Assert.Single(read.Containers);
    }

    [Fact]
    public async Task Plan_AfterApply_ReportsUnchanged_AndApplyThisPlanRunsItsCompose()
    {
        var (ws, host) = await HostAsync();
        var app = await AppAsync(ws, host.Id);
        await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply);

        var plan = await RunToEndAsync(ws, app.Id, DockerAppRunMode.Plan);

        Assert.Equal(DockerPlannedAction.Unchanged, Assert.Single(plan.Changes).Action);
        Assert.Contains(plan.Steps, s => s.Name == DockerAppRunSteps.Plan && s.Status == "ok");

        var applied = await ApiAssert.Success<DockerAppRunResponse>(await ws.Client.PostAsJsonAsync($"{AppUrl(ws, app.Id)}{DockerAppRunEndpoints.AppRuns}",
            new StartDockerAppRunRequest(DockerAppRunMode.Apply, plan.Run.Id), TestJson.Options, Ct));
        Assert.Equal(DockerAppRunMode.Apply, applied.Mode);
    }

    [Fact]
    public async Task Plan_ValidatesWithoutWriting()
    {
        var (ws, host) = await HostAsync();
        var app = await AppAsync(ws, host.Id);

        var done = await RunToEndAsync(ws, app.Id, DockerAppRunMode.Plan);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Null(done.Run.Revision);
        Assert.Equal(DockerPlannedAction.Create, Assert.Single(done.Changes).Action);
        var hostName = (await ServerHostAsync(ws, host.ServerId))!;
        Assert.DoesNotContain(api.Docker.Calls, c => c.Host == hostName && c.Operation is "write" or "up");
        Assert.False((await ApiAssert.Success<DockerAppResponse>(await ws.Client.GetAsync(AppUrl(ws, app.Id), Ct))).Deployed);
    }

    [Fact]
    public async Task Uninstall_NothingDeployed_ReturnsBadRequest_AfterApply_StopsServices()
    {
        var (ws, host) = await HostAsync();
        var app = await AppAsync(ws, host.Id);
        await ApiAssert.Error(await StartAsync(ws, app.Id, DockerAppRunMode.Uninstall), HttpStatusCode.BadRequest,
            DockerAppErrors.Codes.NothingToUninstall);

        await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply);
        var done = await RunToEndAsync(ws, app.Id, DockerAppRunMode.Uninstall);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Empty(done.Containers);
        var read = await ApiAssert.Success<DockerAppResponse>(await ws.Client.GetAsync(AppUrl(ws, app.Id), Ct));
        Assert.False(read.Deployed);
        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync(AppUrl(ws, app.Id), Ct)).StatusCode);
    }

    [Theory]
    [InlineData("shop", "shop")]
    [InlineData("a-very-long-application-name-that-fills-the-whole-dns-label-abc", "a-very-long-application-name-that-fills-the-whole-dns-la")]
    [InlineData("bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb-cdefghi", "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb")] // cut right after a '-': it is dropped
    public void NewComposeProject_IsTheNameAndASuffix_WithinADnsLabel(string name, string prefix)
    {
        var project = Domains.Entities.DockerApp.NewComposeProject(name);

        Assert.Matches($"^{prefix}-[a-z0-9]{{{Domains.Entities.DockerApp.ComposeProjectSuffixLength}}}$", project);
        Assert.True(project.Length <= Domains.Entities.DockerApp.ComposeProjectMaxLength);
        Assert.True(Domains.Entities.DockerApp.IsValidName(project));
    }

    [Fact]
    public async Task Apply_ProjectStartedFromAnotherFile_Fails()
    {
        var (ws, host) = await HostAsync(FakeDockerDaemon.ForeignPrefix);
        var app = await AppAsync(ws, host.Id);

        var done = await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains("does not take over", done.Run.ErrorMessage);
        Assert.DoesNotContain(done.Steps, s => s.Name == DockerAppRunSteps.Up);
    }

    [Fact]
    public async Task Apply_WhenUpFails_FailsTheRun_AndKeepsTheAppUndeployed()
    {
        var (ws, host) = await HostAsync();
        var app = await AppAsync(ws, host.Id, compose: $"services:\n  web:\n    image: nginx\n{FakeDockerDaemon.FailUpMarker}: true\n");

        var done = await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Equal("failed", done.Steps.Single(s => s.Name == DockerAppRunSteps.Up).Status);
        Assert.False((await ApiAssert.Success<DockerAppResponse>(await ws.Client.GetAsync(AppUrl(ws, app.Id), Ct))).Deployed);
    }

    /// <summary>An SSH command timeout (the server stops answering during up) is a run failure with its reason, not "failed unexpectedly".</summary>
    [Fact]
    public async Task Apply_WhenUpOutlastsTheSshTimeout_FailsTheRun_WithTheConnectionReason()
    {
        var (ws, host) = await HostAsync();
        var app = await AppAsync(ws, host.Id, compose: ComposeWith(FakeDockerDaemon.TimeoutUpMarker));

        var done = await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Equal("failed", done.Steps.Single(s => s.Name == DockerAppRunSteps.Up).Status);
        Assert.Contains("did not finish the command in time", done.Run.ErrorMessage);
        Assert.DoesNotContain("unexpectedly", done.Run.ErrorMessage);
    }

    private static Task<HttpResponseMessage> DeleteAppAsync(TestWorkspace ws, Guid appId, string query = "") =>
        ws.Client.DeleteAsync($"{AppUrl(ws, appId)}?{query}", Ct);

    private static string ComposeWith(string marker) => $"services:\n  web:\n    image: nginx\n{marker}: true\n";

    /// <summary>A failed first apply (one container unhealthy) leaves the others running: the app shows them and can be uninstalled.</summary>
    [Fact]
    public async Task Apply_UpFailsWithContainersLeft_RecordsThem_AndUninstallIsAllowed()
    {
        var (ws, host) = await HostAsync();
        var app = await AppAsync(ws, host.Id, compose: ComposeWith(FakeDockerDaemon.UnhealthyUpMarker));

        Assert.Equal(RunStatus.Failed, (await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply)).Run.Status);
        var failed = await ApiAssert.Success<DockerAppResponse>(await ws.Client.GetAsync(AppUrl(ws, app.Id), Ct));
        Assert.False(failed.Deployed);
        Assert.NotEmpty(failed.Containers);

        Assert.Equal(RunStatus.Succeeded, (await RunToEndAsync(ws, app.Id, DockerAppRunMode.Uninstall)).Run.Status);
        var hostName = (await ServerHostAsync(ws, host.ServerId))!;
        Assert.False(api.Docker.Running.GetValueOrDefault(hostName)?.ContainsKey(app.ComposeProject) ?? false);
    }

    /// <summary>Containers of a failed apply count as deployed: a plain delete would leave them unmanaged.</summary>
    [Fact]
    public async Task Delete_ContainersFromAFailedApply_IsRefused_ThenWithUninstall_StopsThemAndDeletes()
    {
        var (ws, host) = await HostAsync();
        var app = await AppAsync(ws, host.Id, compose: ComposeWith(FakeDockerDaemon.UnhealthyUpMarker));
        await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply);

        await ApiAssert.Error(await DeleteAppAsync(ws, app.Id), HttpStatusCode.Conflict, DockerAppErrors.Codes.Deployed);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAppAsync(ws, app.Id, "uninstall=true")).StatusCode);
        var hostName = (await ServerHostAsync(ws, host.ServerId))!;
        Assert.False(api.Docker.Running.GetValueOrDefault(hostName)?.ContainsKey(app.ComposeProject) ?? false);
        Assert.Equal(HttpStatusCode.NotFound, (await ws.Client.GetAsync(AppUrl(ws, app.Id), Ct)).StatusCode);
        // The uninstall was an ordinary run: its history stays after the delete.
        var history = await ApiAssert.Success<PagedResponse<DockerAppRunResponse>>(
            await ws.Client.GetAsync($"{ws.Url(DockerAppRunEndpoints.Group)}?appId={app.Id}", Ct));
        Assert.Contains(history.Items, r => r is { Mode: DockerAppRunMode.Uninstall, Status: RunStatus.Succeeded });
    }

    [Fact]
    public async Task Delete_WithUninstall_DeployedApp_UninstallsThenDeletes()
    {
        var (ws, host) = await HostAsync();
        var app = await AppAsync(ws, host.Id);
        Assert.Equal(RunStatus.Succeeded, (await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply)).Run.Status);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAppAsync(ws, app.Id, "uninstall=true")).StatusCode);

        var hostName = (await ServerHostAsync(ws, host.ServerId))!;
        Assert.False(api.Docker.Running.GetValueOrDefault(hostName)?.ContainsKey(app.ComposeProject) ?? false);
        Assert.Equal(HttpStatusCode.NotFound, (await ws.Client.GetAsync(AppUrl(ws, app.Id), Ct)).StatusCode);
    }

    [Fact]
    public async Task Delete_WithUninstall_UninstallFails_KeepsTheApp_AndNamesTheRun()
    {
        var (ws, host) = await HostAsync();
        var app = await AppAsync(ws, host.Id, compose: ComposeWith(FakeDockerDaemon.FailDownMarker));
        Assert.Equal(RunStatus.Succeeded, (await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply)).Run.Status);

        var error = await ApiAssert.Error(await DeleteAppAsync(ws, app.Id, "uninstall=true"), HttpStatusCode.Conflict,
            DockerAppErrors.Codes.UninstallFailed);

        var runId = Guid.Parse(Assert.Single(error.Details![DockerAppErrors.RunIdDetail]));
        var run = await ApiAssert.Success<DockerAppRunDetailResponse>(await ws.Client.GetAsync(RunUrl(ws, runId), Ct));
        Assert.Equal((DockerAppRunMode.Uninstall, RunStatus.Failed), (run.Run.Mode, run.Run.Status));
        Assert.True((await ApiAssert.Success<DockerAppResponse>(await ws.Client.GetAsync(AppUrl(ws, app.Id), Ct))).Deployed);
    }

    /// <summary>Nothing on the host: uninstall is skipped (no run), the app is deleted at once.</summary>
    [Fact]
    public async Task Delete_WithUninstall_NothingOnTheHost_DeletesWithoutARun()
    {
        var (ws, host) = await HostAsync();
        var app = await AppAsync(ws, host.Id);

        Assert.Equal(HttpStatusCode.NoContent, (await DeleteAppAsync(ws, app.Id, "uninstall=true")).StatusCode);

        var history = await ApiAssert.Success<PagedResponse<DockerAppRunResponse>>(
            await ws.Client.GetAsync($"{ws.Url(DockerAppRunEndpoints.Group)}?appId={app.Id}", Ct));
        Assert.Empty(history.Items);
    }

    /// <summary>Holds the next command on the host's server (the first step of the next run) until the returned source is set.</summary>
    private async Task<(TaskCompletionSource Release, TaskCompletionSource Executing)> HoldNextRunAsync(TestWorkspace ws, DockerHostResponse host)
    {
        var hostName = (await ServerHostAsync(ws, host.ServerId))!;
        var release = new TaskCompletionSource();
        var executing = new TaskCompletionSource();
        api.Ssh.DuringNextRun(hostName, async () =>
        {
            executing.TrySetResult();
            await release.Task;
        });
        return (release, executing);
    }

    private static async Task<DockerAppRunDetailResponse> WaitRunAsync(TestWorkspace ws, Guid runId)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while (true)
        {
            var detail = await ApiAssert.Success<DockerAppRunDetailResponse>(await ws.Client.GetAsync(RunUrl(ws, runId), Ct));
            if (detail.Run.Status is not (RunStatus.Queued or RunStatus.Running)) return detail;
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Run {runId} still {detail.Run.Status}.");
            await Task.Delay(50, Ct); // polling for completion, not a timing assertion
        }
    }

    private static async Task<RunStatus> StatusAsync(TestWorkspace ws, Guid runId) =>
        (await ApiAssert.Success<DockerAppRunDetailResponse>(await ws.Client.GetAsync(RunUrl(ws, runId), Ct))).Run.Status;

    /// <summary>A busy host queues the run (spec 2026-12-14-docker-run-queue-design): it starts when the run before it ends.</summary>
    [Fact]
    public async Task Start_WhileHostBusy_Queues_ThenRunsAfterTheRunBefore()
    {
        var (ws, host) = await HostAsync();
        var first = await AppAsync(ws, host.Id, "first");
        var second = await AppAsync(ws, host.Id, "second");
        var (release, executing) = await HoldNextRunAsync(ws, host);

        var running = await ApiAssert.Success<DockerAppRunResponse>(await StartAsync(ws, first.Id, DockerAppRunMode.Apply));
        await executing.Task.WaitAsync(WaitLimit, Ct);
        var queued = await ApiAssert.Success<DockerAppRunResponse>(await StartAsync(ws, second.Id, DockerAppRunMode.Plan));
        var queuedApply = await ApiAssert.Success<DockerAppRunResponse>(await StartAsync(ws, second.Id, DockerAppRunMode.Apply));

        Assert.Equal(RunStatus.Queued, queued.Status);
        Assert.Equal(RunStatus.Running, await StatusAsync(ws, running.Id));
        Assert.Equal(RunStatus.Queued, await StatusAsync(ws, queued.Id));
        release.SetResult();

        var firstDone = await WaitRunAsync(ws, running.Id);
        var planDone = await WaitRunAsync(ws, queued.Id);
        var applyDone = await WaitRunAsync(ws, queuedApply.Id);
        Assert.Equal([RunStatus.Succeeded, RunStatus.Succeeded, RunStatus.Succeeded], new[] { firstDone.Run.Status, planDone.Run.Status, applyDone.Run.Status });
        Assert.True(planDone.Run.StartedAt >= firstDone.Run.FinishedAt);
        Assert.True(applyDone.Run.StartedAt >= planDone.Run.FinishedAt); // oldest first, one at a time
    }

    [Fact]
    public async Task Cancel_RunningRun_StartsTheNextQueuedRun()
    {
        var (ws, host) = await HostAsync();
        var first = await AppAsync(ws, host.Id, "first");
        var second = await AppAsync(ws, host.Id, "second");
        var (release, executing) = await HoldNextRunAsync(ws, host);
        var running = await ApiAssert.Success<DockerAppRunResponse>(await StartAsync(ws, first.Id, DockerAppRunMode.Apply));
        await executing.Task.WaitAsync(WaitLimit, Ct);
        var queued = await ApiAssert.Success<DockerAppRunResponse>(await StartAsync(ws, second.Id, DockerAppRunMode.Plan));

        await ApiAssert.Success<DockerAppRunResponse>(await ws.Client.PostAsync($"{RunUrl(ws, running.Id)}/cancel", null, Ct));
        release.SetResult();

        Assert.Equal(RunStatus.Cancelled, (await WaitRunAsync(ws, running.Id)).Run.Status);
        Assert.Equal(RunStatus.Succeeded, (await WaitRunAsync(ws, queued.Id)).Run.Status);
    }

    [Fact]
    public async Task Cancel_QueuedRun_IsSkipped_AndTheOneAfterRuns()
    {
        var (ws, host) = await HostAsync();
        var first = await AppAsync(ws, host.Id, "first");
        var second = await AppAsync(ws, host.Id, "second");
        var (release, executing) = await HoldNextRunAsync(ws, host);
        var running = await ApiAssert.Success<DockerAppRunResponse>(await StartAsync(ws, first.Id, DockerAppRunMode.Apply));
        await executing.Task.WaitAsync(WaitLimit, Ct);
        var skipped = await ApiAssert.Success<DockerAppRunResponse>(await StartAsync(ws, second.Id, DockerAppRunMode.Plan));
        var after = await ApiAssert.Success<DockerAppRunResponse>(await StartAsync(ws, first.Id, DockerAppRunMode.Plan));

        var cancelled = await ApiAssert.Success<DockerAppRunResponse>(await ws.Client.PostAsync($"{RunUrl(ws, skipped.Id)}/cancel", null, Ct));
        Assert.Equal(RunStatus.Cancelled, cancelled.Status);
        release.SetResult();

        Assert.Equal(RunStatus.Succeeded, (await WaitRunAsync(ws, running.Id)).Run.Status);
        Assert.Equal(RunStatus.Succeeded, (await WaitRunAsync(ws, after.Id)).Run.Status);
        var skippedDone = await WaitRunAsync(ws, skipped.Id);
        Assert.Equal(RunStatus.Cancelled, skippedDone.Run.Status);
        Assert.Null(skippedDone.Run.StartedAt); // never ran
    }

    [Fact]
    public async Task FailedRun_DoesNotStopTheQueue()
    {
        var (ws, host) = await HostAsync();
        var broken = await AppAsync(ws, host.Id, "broken", ComposeWith(FakeDockerDaemon.FailUpMarker));
        var next = await AppAsync(ws, host.Id, "next");
        var (release, executing) = await HoldNextRunAsync(ws, host);
        var failing = await ApiAssert.Success<DockerAppRunResponse>(await StartAsync(ws, broken.Id, DockerAppRunMode.Apply));
        await executing.Task.WaitAsync(WaitLimit, Ct);
        var queued = await ApiAssert.Success<DockerAppRunResponse>(await StartAsync(ws, next.Id, DockerAppRunMode.Apply));
        release.SetResult();

        Assert.Equal(RunStatus.Failed, (await WaitRunAsync(ws, failing.Id)).Run.Status);
        Assert.Equal(RunStatus.Succeeded, (await WaitRunAsync(ws, queued.Id)).Run.Status);
    }

    /// <summary>A provisioning run on the host's server holds Docker runs in the queue; they start once it ends.</summary>
    [Fact]
    public async Task Start_WhileProvisioningOnTheServer_Queues_ThenRunsAfterIt()
    {
        var (ws, host) = await HostAsync();
        var app = await AppAsync(ws, host.Id);
        var (release, executing) = await HoldNextRunAsync(ws, host);
        var provisioning = await ApiAssert.Success<RunResponse>(await ws.Client.PostAsJsonAsync(ws.Url($"/servers/{host.ServerId}/runs"),
            new StartRunRequest(HelloProfile, null, false, null, "hello"), TestJson.Options, Ct));
        await executing.Task.WaitAsync(WaitLimit, Ct);

        var queued = await ApiAssert.Success<DockerAppRunResponse>(await StartAsync(ws, app.Id, DockerAppRunMode.Plan));
        Assert.Equal(RunStatus.Queued, await StatusAsync(ws, queued.Id));
        release.SetResult();

        var done = await WaitRunAsync(ws, queued.Id);
        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        var provisioned = await ApiAssert.Success<RunDetailResponse>(await ws.Client.GetAsync(ws.Url($"/runs/{provisioning.Id}"), Ct));
        Assert.True(done.Run.StartedAt >= provisioned.Run.FinishedAt);
    }

    private static readonly string HelloProfile = TimeOps.Provisioning.Profiles.ProfileCatalog.LoadBuiltIns().FindYaml("hello")!;

    [Fact]
    public async Task Delete_DeployedApp_Conflicts_UnlessForgotten_AndHostAndServerDeletesAreGuarded()
    {
        var (ws, host) = await HostAsync();
        var app = await AppAsync(ws, host.Id);
        await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply);

        await ApiAssert.Error(await ws.Client.DeleteAsync(AppUrl(ws, app.Id), Ct), HttpStatusCode.Conflict, DockerAppErrors.Codes.Deployed);
        await ApiAssert.Error(await ws.Client.DeleteAsync($"{HostsUrl(ws)}/{host.Id}", Ct), HttpStatusCode.Conflict,
            DockerHostErrors.Codes.HasApplications);
        await ApiAssert.Error(await ws.Client.DeleteAsync(ServerRequests.ById(ws, host.ServerId), Ct), HttpStatusCode.Conflict,
            ServerErrors.Codes.HasDockerHost);

        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync($"{AppUrl(ws, app.Id)}?forget=true", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync($"{HostsUrl(ws)}/{host.Id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await ws.Client.DeleteAsync(ServerRequests.ById(ws, host.ServerId), Ct)).StatusCode);
    }

    [Fact]
    public async Task Refresh_ReadsContainersFromTheHost()
    {
        var (ws, host) = await HostAsync();
        var app = await AppAsync(ws, host.Id);
        var fresh = await ApiAssert.Success<DockerAppResponse>(await ws.Client.PostAsync($"{AppUrl(ws, app.Id)}/refresh", null, Ct));
        Assert.Empty(fresh.Containers);
        Assert.NotNull(fresh.ContainersAt);

        await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply);
        var hostName = (await ServerHostAsync(ws, host.ServerId))!;
        api.Docker.Running[hostName].Clear(); // stopped outside TimeOps

        var refreshed = await ApiAssert.Success<DockerAppResponse>(await ws.Client.PostAsync($"{AppUrl(ws, app.Id)}/refresh", null, Ct));
        Assert.Empty(refreshed.Containers);
    }

    [Fact]
    public async Task ListRuns_FiltersByApplication()
    {
        var (ws, host) = await HostAsync();
        var app = await AppAsync(ws, host.Id);
        await RunToEndAsync(ws, app.Id, DockerAppRunMode.Plan);
        await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply);

        var page = await ApiAssert.Success<PagedResponse<DockerAppRunResponse>>(
            await ws.Client.GetAsync($"{ws.Url(DockerAppRunEndpoints.Group)}?appId={app.Id}", Ct));

        Assert.Equal(2, page.Total);
        Assert.Equal([DockerAppRunMode.Apply, DockerAppRunMode.Plan], page.Items.Select(r => r.Mode)); // newest first
        await ApiAssert.Error(await ws.Client.GetAsync($"{ws.Url(DockerAppRunEndpoints.Group)}?mode=deploy", Ct), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task ListRuns_FiltersByDockerHost()
    {
        var (ws, host) = await HostAsync();
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(ServerRequests.NewHost("docker")));
        var other = await ApiAssert.Success<DockerHostResponse>(
            await ws.Client.PostAsJsonAsync(HostsUrl(ws), new CreateDockerHostRequest(server.Id, null), TestJson.Options, Ct));
        var app = await AppAsync(ws, host.Id);
        await RunToEndAsync(ws, app.Id, DockerAppRunMode.Plan);
        await RunToEndAsync(ws, (await AppAsync(ws, other.Id, "other")).Id, DockerAppRunMode.Plan);

        var page = await ApiAssert.Success<PagedResponse<DockerAppRunResponse>>(
            await ws.Client.GetAsync($"{ws.Url(DockerAppRunEndpoints.Group)}?dockerHostId={host.Id}", Ct));

        Assert.Equal(app.Id, Assert.Single(page.Items).AppId);
    }

    [Fact]
    public async Task NeedsApply_FollowsSavedChanges_AndLastRunIsReported()
    {
        var (ws, host) = await HostAsync();
        var app = await AppAsync(ws, host.Id);
        Assert.Equal((false, (DockerLastRunResponse?)null), (app.NeedsApply, app.LastRun));

        var first = await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply);
        var applied = await GetAppAsync(ws, app.Id);
        Assert.False(applied.NeedsApply);
        Assert.Equal((first.Run.Id, DockerAppRunMode.Apply, RunStatus.Succeeded), (applied.LastRun!.Id, applied.LastRun.Mode, applied.LastRun.Status));

        await ApiAssert.Success<DockerAppResponse>(await ws.Client.PutAsJsonAsync(AppUrl(ws, app.Id),
            new UpdateDockerAppRequest(Compose.Replace("nginx:1.27", "nginx:1.28"), null), TestJson.Options, Ct));
        Assert.True((await GetAppAsync(ws, app.Id)).NeedsApply);
        var summary = Assert.Single((await ApiAssert.Success<PagedResponse<DockerAppSummaryResponse>>(await ws.Client.GetAsync(AppsUrl(ws), Ct))).Items);
        Assert.True(summary.NeedsApply);
        Assert.Equal(first.Run.Id, summary.LastRun!.Id);

        // A plan changes nothing on the host: still pending, and it is the last run now.
        var plan = await RunToEndAsync(ws, app.Id, DockerAppRunMode.Plan);
        var planned = await GetAppAsync(ws, app.Id);
        Assert.True(planned.NeedsApply);
        Assert.Equal((plan.Run.Id, DockerAppRunMode.Plan), (planned.LastRun!.Id, planned.LastRun.Mode));

        await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply);
        Assert.False((await GetAppAsync(ws, app.Id)).NeedsApply);

        // Applying the first run again puts the old configuration on the host.
        var again = await ApiAssert.Success<DockerAppRunResponse>(await ws.Client.PostAsJsonAsync($"{AppUrl(ws, app.Id)}{DockerAppRunEndpoints.AppRuns}",
            new StartDockerAppRunRequest(DockerAppRunMode.Apply, first.Run.Id), TestJson.Options, Ct));
        await WaitAsync(ws, again.Id);
        Assert.True((await GetAppAsync(ws, app.Id)).NeedsApply);

        await RunToEndAsync(ws, app.Id, DockerAppRunMode.Uninstall);
        Assert.False((await GetAppAsync(ws, app.Id)).NeedsApply);
    }

    private static string LogsUrl(TestWorkspace ws, Guid hostId, string container, string query = "") =>
        ws.Url($"{DockerContainerEndpoints.Group.Replace("{hostId:guid}", hostId.ToString())}/{container}/logs{query}");

    [Fact]
    public async Task ContainerLogs_OfARunningContainer_ReturnsItsLastLines()
    {
        var (ws, host) = await HostAsync();
        var app = await AppAsync(ws, host.Id);
        await RunToEndAsync(ws, app.Id, DockerAppRunMode.Apply);
        var container = Assert.Single((await GetAppAsync(ws, app.Id)).Containers).Name;

        var log = await ApiAssert.Success<DockerContainerLogResponse>(await ws.Client.GetAsync(LogsUrl(ws, host.Id, container, "?tailLines=50"), Ct));

        Assert.False(log.Truncated);
        Assert.Contains($"{container} log line 2", log.Text);
        Assert.Contains("tail=50", log.Text);
    }

    [Fact]
    public async Task ContainerLogs_Errors_NotFound_Invalid_Unreachable()
    {
        var (ws, host) = await HostAsync();
        var (noDockerWs, noDocker) = await HostAsync(FakeDockerDaemon.NoDockerPrefix);

        await ApiAssert.Error(await ws.Client.GetAsync(LogsUrl(ws, host.Id, "nothing-here"), Ct), HttpStatusCode.NotFound,
            DockerContainerErrors.Codes.NotFound);
        await ApiAssert.Error(await ws.Client.GetAsync(LogsUrl(ws, Guid.NewGuid(), "web"), Ct), HttpStatusCode.NotFound,
            DockerHostErrors.Codes.NotFound);
        await ApiAssert.Error(await ws.Client.GetAsync(LogsUrl(ws, host.Id, "-web", "?tailLines=0&sinceSeconds=-1"), Ct), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await noDockerWs.Client.GetAsync(LogsUrl(noDockerWs, noDocker.Id, "web"), Ct), HttpStatusCode.BadGateway,
            DockerHostErrors.Codes.Unreachable);
    }

    private static async Task<DockerAppResponse> GetAppAsync(TestWorkspace ws, Guid appId) =>
        await ApiAssert.Success<DockerAppResponse>(await ws.Client.GetAsync(AppUrl(ws, appId), Ct));

    private static async Task WaitAsync(TestWorkspace ws, Guid runId)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while ((await ApiAssert.Success<DockerAppRunDetailResponse>(await ws.Client.GetAsync(RunUrl(ws, runId), Ct))).Run.Status
               is RunStatus.Queued or RunStatus.Running)
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException();
            await Task.Delay(50, Ct); // polling for completion, not a timing assertion
        }
    }

    private static async Task<string?> ServerHostAsync(TestWorkspace ws, Guid serverId) =>
        (await ApiAssert.Success<TimeOps.Contracts.Servers.ServerDetailResponse>(await ws.Client.GetAsync(ServerRequests.ById(ws, serverId), Ct))).Host;
}
