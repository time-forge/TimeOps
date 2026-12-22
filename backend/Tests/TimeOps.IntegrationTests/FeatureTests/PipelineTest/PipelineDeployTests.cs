using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Abstractions;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Environments;
using TimeOps.Application.Features.Pipelines;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Builds;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Docker;
using TimeOps.Contracts.Environments;
using TimeOps.Contracts.Pipelines;
using TimeOps.Contracts.Runs;
using TimeOps.Contracts.SourceRepositories;
using TimeOps.Contracts.VariableGroups;
using TimeOps.Domains.Entities;
using TimeOps.IntegrationTests.FeatureTests.EnvironmentTest;
using TimeOps.IntegrationTests.FeatureTests.SecurityTest.WorkspaceAccess;
using TimeOps.IntegrationTests.FeatureTests.ServerTest;
using TimeOps.IntegrationTests.FeatureTests.VariableTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;
using BuildSourceKind = TimeOps.Contracts.Builds.BuildSourceKind;
using DockerAppRunMode = TimeOps.Contracts.Docker.DockerAppRunMode;
using PipelineStepStatus = TimeOps.Contracts.Pipelines.PipelineStepStatus;
using RunStatus = TimeOps.Contracts.Runs.RunStatus;

namespace TimeOps.IntegrationTests.FeatureTests.PipelineTest;

/// <summary>Deploy steps end to end: real pipeline, build and Docker workers, fake hosts.</summary>
public sealed class PipelineDeployTests(PipelineApiFactory api) : IClassFixture<PipelineApiFactory>, IDisposable
{
    private const string Tag = "SHOP_TAG";
    private const string Prod = "prod";
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(30);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _repositories = Directory.CreateTempSubdirectory("timeops-pipeline-deploy").FullName;

    public void Dispose() => Directory.Delete(_repositories, recursive: true);

    private static string PipelinesUrl(TestWorkspace ws) => ws.Url(PipelineEndpoints.Group);
    private static string RunUrl(TestWorkspace ws, Guid runId) => ws.Url($"{PipelineEndpoints.RunGroup}/{runId}");
    private static string AppUrl(TestWorkspace ws, Guid appId) => ws.Url($"{DockerAppEndpoints.Group}/{appId}");
    private static string Compose(string image, string extra = "") =>
        $"services:\n  web:\n    image: {image}:${{{{ vars.{Tag} }}}}\n{(extra.Length > 0 ? $"{extra}: 1\n" : "")}";

    private sealed record Shop(TestWorkspace Ws, DockerHostResponse Host, string HostName);

    private static void Git(string dir, params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) start.ArgumentList.Add(a);
        using var process = Process.Start(start)!;
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
    }

    /// <summary>A workspace with a Docker host, the repository <c>shop</c> and the variable SHOP_TAG = 0 in the default group.</summary>
    private async Task<Shop> NewShopAsync(PipelineApiFactory? factory = null)
    {
        factory ??= api;
        var ws = await TestWorkspace.CreateAsync(factory);
        var hostName = ServerRequests.NewHost("docker");
        var server = await ServerRequests.CreateAsync(ws, ServerRequests.Create(hostName));
        var host = await ApiAssert.Success<DockerHostResponse>(
            await ws.Client.PostAsJsonAsync(ws.Url(DockerHostEndpoints.Group), new CreateDockerHostRequest(server.Id, "server-1"), TestJson.Options, Ct));
        factory.Hosts.Set(host.Id, host.Name, FakeBuildHosts.Behavior.Succeed);
        var dir = Directory.CreateDirectory(Path.Combine(_repositories, Guid.NewGuid().ToString("N"))).FullName;
        Git(dir, "init", "-q", "-b", "main");
        await File.WriteAllTextAsync(Path.Combine(dir, "Dockerfile"), "FROM alpine:3.20\n", Ct);
        Git(dir, "add", "-A");
        Git(dir, "-c", "user.name=t", "-c", "user.email=t@example.com", "-c", "commit.gpgsign=false", "commit", "-q", "-m", "one");
        await ApiAssert.Success<SourceRepositoryResponse>(await ws.Client.PostAsJsonAsync(ws.Url(SourceRepositoryEndpoints.Group),
            new CreateSourceRepositoryRequest("shop", new Uri(dir).AbsoluteUri, null, null), TestJson.Options, Ct));
        await VariableRequests.CreateAsync(ws, Tag, "0");
        return new Shop(ws, host, hostName);
    }

    private static async Task<DockerAppResponse> AppAsync(Shop shop, string name, string? compose = null, IReadOnlyList<Guid>? groups = null,
        Guid? environmentId = null) =>
        await ApiAssert.Success<DockerAppResponse>(await shop.Ws.Client.PostAsJsonAsync(shop.Ws.Url(DockerAppEndpoints.Group),
            new CreateDockerAppRequest(shop.Host.Id, name, compose ?? Compose("shop/" + name), null, groups, EnvironmentId: environmentId),
            TestJson.Options, Ct));

    private static async Task<DockerAppResponse> GetAppAsync(TestWorkspace ws, Guid appId) =>
        await ApiAssert.Success<DockerAppResponse>(await ws.Client.GetAsync(AppUrl(ws, appId), Ct));

    private static string Yaml(string apps, string variable = "variable: { group: default, name: SHOP_TAG }, ") => $$$"""
        apiVersion: timeops/v1
        kind: Pipeline
        metadata: { name: shop }
        spec:
          dockerHost: server-1
          tag: 1.4.${{ run.number }}
          sources:
            app: { repository: shop }
          steps:
            - { name: Build api, type: build, with: { image: shop/api } }
            - { name: Deploy, type: deploy, with: { {{{variable}}}apps: [{{{apps}}}] } }
        """;

    private static Task<HttpResponseMessage> PostAsync(TestWorkspace ws, string yaml) =>
        ws.Client.PostAsJsonAsync(PipelinesUrl(ws), new CreatePipelineRequest(yaml), TestJson.Options, Ct);

    private static async Task<Guid> CreateAsync(TestWorkspace ws, string yaml) =>
        (await ApiAssert.Success<PipelineDetailResponse>(await PostAsync(ws, yaml))).Pipeline.Id;

    private static Task<HttpResponseMessage> PostRunAsync(TestWorkspace ws, Guid pipelineId, params string[] confirm) =>
        ws.Client.PostAsJsonAsync($"{PipelinesUrl(ws)}/{pipelineId}/runs", new StartPipelineRunRequest(null, confirm), TestJson.Options, Ct);

    private static Task<HttpResponseMessage> DeployAsync(TestWorkspace ws, Guid runId, params string[] confirm) =>
        ws.Client.PostAsJsonAsync($"{RunUrl(ws, runId)}/deploy", new DeployPipelineRunRequest(confirm), TestJson.Options, Ct);

    private static async Task<PipelineRunDetailResponse> WaitAsync(TestWorkspace ws, Guid runId, Func<PipelineRunDetailResponse, bool>? until = null)
    {
        until ??= d => d.Run.Status is not (RunStatus.Queued or RunStatus.Running);
        var deadline = DateTime.UtcNow + WaitLimit;
        while (true)
        {
            var detail = await ApiAssert.Success<PipelineRunDetailResponse>(await ws.Client.GetAsync(RunUrl(ws, runId), Ct));
            if (until(detail)) return detail;
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Run {runId} is {detail.Run.Status}: {detail.Run.ErrorMessage}");
            await Task.Delay(50, Ct); // polling for a state, not a timing assertion
        }
    }

    private static async Task<PipelineRunDetailResponse> EndAsync(TestWorkspace ws, HttpResponseMessage started) =>
        await WaitAsync(ws, (await ApiAssert.Success<PipelineRunResponse>(started)).Id);

    private static async Task<DockerAppRunDetailResponse> ApplyOfAsync(TestWorkspace ws, PipelineStepChildResponse child) =>
        await ApiAssert.Success<DockerAppRunDetailResponse>(await ws.Client.GetAsync(ws.Url($"{DockerAppRunEndpoints.Group}/{child.RunId}"), Ct));

    private static async Task<string> TagAsync(TestWorkspace ws) => Assert.Single(await VariableRequests.ListAsync(ws), v => v.Name == Tag).Value;

    private static async Task<int> CountBuildsAsync(TestWorkspace ws) =>
        (await ApiAssert.Success<PagedResponse<BuildRunResponse>>(await ws.Client.GetAsync(ws.Url(BuildEndpoints.Group), Ct))).Total;

    private static async Task NeedsAsync(HttpResponseMessage response, string permission) =>
        Assert.Contains(permission, (await ApiAssert.Error(response, HttpStatusCode.Forbidden, WorkspaceErrors.Codes.PermissionRequired)).Message,
            StringComparison.Ordinal);

    /// <summary>Waits until a cancel reached the run executing in the Api (the in-process token, not the table).</summary>
    private async Task CancelRequestedAsync(Guid runId)
    {
        var cancellation = api.Services.GetRequiredService<IRunCancellation>();
        var deadline = DateTime.UtcNow + WaitLimit;
        while (!cancellation.WasCancelledByUser(runId))
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Run {runId} was not cancelled.");
            await Task.Delay(20, Ct); // polling for a state, not a timing assertion
        }
    }

    /// <summary>The next command on the host waits for <c>Release</c>.</summary>
    private (TaskCompletionSource Release, TaskCompletionSource Executing) HoldNextCommand(Shop shop)
    {
        var (release, executing) = (new TaskCompletionSource(), new TaskCompletionSource());
        api.Ssh.DuringNextRun(shop.HostName, async () =>
        {
            executing.TrySetResult();
            await release.Task;
        });
        return (release, executing);
    }

    [Fact]
    public async Task Run_BuildsSetsTheVariable_AndAppliesInOrder()
    {
        var shop = await NewShopAsync();
        var (web, apiApp) = (await AppAsync(shop, "web"), await AppAsync(shop, "api"));
        var id = await CreateAsync(shop.Ws, Yaml("web, api"));

        var done = await EndAsync(shop.Ws, await PostRunAsync(shop.Ws, id));

        Assert.Equal((RunStatus.Succeeded, null), (done.Run.Status, done.Run.ErrorMessage));
        Assert.Equal(["build", "deploy"], done.Steps.Select(s => s.Type));
        Assert.Equal("1.4.1", await TagAsync(shop.Ws));
        var children = done.Steps[1].Children;
        Assert.Equal([(PipelineStepChildKind.DockerApp, "web"), (PipelineStepChildKind.DockerApp, "api")], children.Select(c => (c.Kind, c.Label)));
        var (first, second) = (await ApplyOfAsync(shop.Ws, children[0]), await ApplyOfAsync(shop.Ws, children[1]));
        Assert.True(first.Run.FinishedAt <= second.Run.StartedAt);
        Assert.All([first, second], r => Assert.Equal((RunStatus.Succeeded, DockerAppRunMode.Apply, "1.4.1"),
            (r.Run.Status, r.Run.Mode, Assert.Single(r.Variables).Value)));
        Assert.EndsWith("(pipeline shop #1)", first.Run.TriggeredBy, StringComparison.Ordinal);
        foreach (var app in new[] { web, apiApp })
        {
            var now = await GetAppAsync(shop.Ws, app.Id);
            Assert.Equal((true, 1, false), (now.Deployed, now.Revision, now.NeedsApply));
            Assert.Contains("1.4.1", api.Docker.EnvFiles[shop.HostName][app.ComposeProject], StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task DeployAgain_UsesTheOldTagAndFile_AndBuildsNothing()
    {
        var shop = await NewShopAsync();
        var (apiApp, web) = (await AppAsync(shop, "api"), await AppAsync(shop, "web"));
        var id = await CreateAsync(shop.Ws, Yaml("api"));
        var first = await EndAsync(shop.Ws, await PostRunAsync(shop.Ws, id));
        await ApiAssert.Success<PipelineDetailResponse>(await shop.Ws.Client.PutAsJsonAsync($"{PipelinesUrl(shop.Ws)}/{id}",
            new UpdatePipelineRequest(Yaml("api, web")), TestJson.Options, Ct));
        var second = await EndAsync(shop.Ws, await PostRunAsync(shop.Ws, id));
        Assert.Equal("1.4.2", await TagAsync(shop.Ws));
        // The repository is not needed to go back.
        var repository = Assert.Single(second.Run.Sources).RepositoryId;
        Assert.Equal(HttpStatusCode.NoContent,
            (await shop.Ws.Client.DeleteAsync(shop.Ws.Url($"{SourceRepositoryEndpoints.Group}/{repository}"), Ct)).StatusCode);

        var back = await EndAsync(shop.Ws, await DeployAsync(shop.Ws, first.Run.Id));

        Assert.Equal((RunStatus.Succeeded, 3, "1.4.1", first.Run.Id), (back.Run.Status, back.Run.Number, back.Run.Tag, back.Run.DeployOfRunId));
        Assert.Equal((1, "deploy"), (Assert.Single(back.Steps).Sequence, back.Steps[0].Type));
        Assert.Equal(first.Run.Sources[0].Commit, back.Run.Sources[0].Commit);
        Assert.Equal("api", Assert.Single(back.Steps[0].Children).Label);
        Assert.Equal("1.4.1", await TagAsync(shop.Ws));
        Assert.Equal(2, await CountBuildsAsync(shop.Ws));
        Assert.Equal((3, 1), ((await GetAppAsync(shop.Ws, apiApp.Id)).Revision, (await GetAppAsync(shop.Ws, web.Id)).Revision));

        // Again from the deploy itself: still the run that built it.
        var again = await EndAsync(shop.Ws, await DeployAsync(shop.Ws, back.Run.Id));
        Assert.Equal((RunStatus.Succeeded, 4, first.Run.Id), (again.Run.Status, again.Run.Number, again.Run.DeployOfRunId));
    }

    [Fact]
    public async Task DeployAgain_OnlyASuccessfulRunWithADeployStep()
    {
        var shop = await NewShopAsync();
        await AppAsync(shop, "api", Compose("shop/api", FakeDockerDaemon.FailUpMarker));
        var failed = await EndAsync(shop.Ws, await PostRunAsync(shop.Ws, await CreateAsync(shop.Ws, Yaml("api"))));
        var buildOnly = Yaml("api")[..Yaml("api").LastIndexOf("\n", StringComparison.Ordinal)].Replace("name: shop }", "name: images }", StringComparison.Ordinal);
        var built = await EndAsync(shop.Ws, await PostRunAsync(shop.Ws, await CreateAsync(shop.Ws, buildOnly)));

        Assert.Equal((RunStatus.Failed, RunStatus.Succeeded), (failed.Run.Status, built.Run.Status));
        await ApiAssert.Error(await DeployAsync(shop.Ws, failed.Run.Id), HttpStatusCode.Conflict, PipelineErrors.Codes.RunNotDeployable);
        await ApiAssert.Error(await DeployAsync(shop.Ws, built.Run.Id), HttpStatusCode.Conflict, PipelineErrors.Codes.RunNotDeployable);
        await ApiAssert.Error(await DeployAsync(shop.Ws, Guid.NewGuid()), HttpStatusCode.NotFound, PipelineErrors.Codes.RunNotFound);
    }

    [Fact]
    public async Task Run_SecondApplicationFails_SaysWhatIsAlreadyApplied()
    {
        var shop = await NewShopAsync();
        var (good, next) = (await AppAsync(shop, "good"), await AppAsync(shop, "next"));
        await AppAsync(shop, "bad", Compose("shop/bad", FakeDockerDaemon.FailUpMarker));
        var id = await CreateAsync(shop.Ws, Yaml("good, bad, next"));

        var done = await EndAsync(shop.Ws, await PostRunAsync(shop.Ws, id));

        Assert.Equal((RunStatus.Failed, PipelineStepStatus.Failed), (done.Run.Status, done.Steps[1].Status));
        Assert.StartsWith("Application 'bad': ", done.Steps[1].Message, StringComparison.Ordinal);
        Assert.EndsWith("Already applied by this step: good.", done.Steps[1].Message, StringComparison.Ordinal);
        Assert.Equal(["good", "bad"], done.Steps[1].Children.Select(c => c.Label));
        Assert.Equal((true, false), ((await GetAppAsync(shop.Ws, good.Id)).Deployed, (await GetAppAsync(shop.Ws, next.Id)).Deployed));
    }

    /// <summary>No build step: no sources, a tag somebody else built.</summary>
    [Fact]
    public async Task Run_DeployOnly_SetsAFixedTag()
    {
        var shop = await NewShopAsync();
        var app = await AppAsync(shop, "api");
        var id = await CreateAsync(shop.Ws, """
            apiVersion: timeops/v1
            kind: Pipeline
            metadata: { name: release }
            spec:
              dockerHost: server-1
              tag: 2.5.0
              steps:
                - { name: Deploy, type: deploy, with: { variable: { group: default, name: SHOP_TAG }, apps: [api] } }
            """);

        var done = await EndAsync(shop.Ws, await PostRunAsync(shop.Ws, id));

        Assert.Equal((RunStatus.Succeeded, "2.5.0"), (done.Run.Status, await TagAsync(shop.Ws)));
        Assert.True((await GetAppAsync(shop.Ws, app.Id)).Deployed);
        Assert.Equal(0, await CountBuildsAsync(shop.Ws));
    }

    [Fact]
    public async Task Run_WithoutAVariable_OnlyAppliesAgain()
    {
        var shop = await NewShopAsync();
        var app = await AppAsync(shop, "plain", "services:\n  web:\n    image: nginx:1.27\n");
        var id = await CreateAsync(shop.Ws, Yaml("plain", variable: ""));

        Assert.Equal(RunStatus.Succeeded, (await EndAsync(shop.Ws, await PostRunAsync(shop.Ws, id))).Run.Status);

        Assert.Equal((1, "0"), ((await GetAppAsync(shop.Ws, app.Id)).Revision, await TagAsync(shop.Ws)));
    }

    [Fact]
    public async Task Save_ChecksApplicationsAndTheirVariable()
    {
        var shop = await NewShopAsync();
        var other = await VariableRequests.GroupAsync(shop.Ws, "staging");
        await VariableRequests.CreateAsync(shop.Ws, Tag, "0", other.Id);
        await AppAsync(shop, "api");
        await AppAsync(shop, "plain", "services:\n  web:\n    image: nginx:1.27\n");
        await AppAsync(shop, "both", groups: [shop.Ws.Id, other.Id]);
        await ApiAssert.Success<VariableGroupResponse>(await shop.Ws.Client.PostAsJsonAsync(shop.Ws.Url(VariableGroupEndpoints.Group),
            new CreateVariableGroupRequest("scoped", null, [new VariableGroupScopeRequest(null, "*")]), TestJson.Options, Ct));
        const string staging = "variable: { group: staging, name: SHOP_TAG }, ";

        foreach (var (yaml, message) in new[]
                 {
                     (Yaml("api, nope"), "has no application named 'nope'"),
                     (Yaml("api", "variable: { group: nope, name: SHOP_TAG }, "), "no variable group named 'nope'"),
                     (Yaml("api", "variable: { group: scoped, name: SHOP_TAG }, "), "variable group 'scoped' has scopes"),
                     (Yaml("plain"), "'plain' does not use ${{ vars.SHOP_TAG }}"),
                     (Yaml("api", staging), "'api' does not have variable group 'staging' attached"),
                     (Yaml("both"), "'both' reads SHOP_TAG from group 'staging', which comes after 'default'"),
                 })
            Assert.Contains(message, (await ApiAssert.Error(await PostAsync(shop.Ws, yaml), HttpStatusCode.BadRequest, PipelineErrors.Codes.Invalid)).Message,
                StringComparison.Ordinal);
        await CreateAsync(shop.Ws, Yaml("both", staging));
    }

    [Fact]
    public async Task Cancel_StopsTheApply_AndTheNextApplicationIsNotTouched()
    {
        var shop = await NewShopAsync();
        var (first, next) = (await AppAsync(shop, "first"), await AppAsync(shop, "next"));
        var id = await CreateAsync(shop.Ws, Yaml("first, next"));
        var (release, executing) = HoldNextCommand(shop);
        var started = await ApiAssert.Success<PipelineRunResponse>(await PostRunAsync(shop.Ws, id));
        await executing.Task.WaitAsync(WaitLimit, Ct);
        var apply = (await WaitAsync(shop.Ws, started.Id, d => d.Steps[1].Children.Count == 1)).Steps[1].Children[0].RunId;

        await ApiAssert.Success<PipelineRunResponse>(await shop.Ws.Client.PostAsync($"{RunUrl(shop.Ws, started.Id)}/cancel", null, Ct));
        // The pipeline worker passes the cancel on to the apply after the request returns: release the command only then.
        await CancelRequestedAsync(apply);
        release.SetResult();
        var done = await WaitAsync(shop.Ws, started.Id);

        Assert.Equal((RunStatus.Cancelled, PipelineStepStatus.Cancelled), (done.Run.Status, done.Steps[1].Status));
        Assert.Equal(RunStatus.Cancelled, (await ApplyOfAsync(shop.Ws, Assert.Single(done.Steps[1].Children))).Run.Status);
        Assert.False((await GetAppAsync(shop.Ws, first.Id)).Deployed);
        Assert.Null((await GetAppAsync(shop.Ws, next.Id)).LastRunId);
    }

    [Fact]
    public async Task Run_SomebodyCancelsTheApply_Fails_AndSaysSo()
    {
        var shop = await NewShopAsync();
        var (_, next) = (await AppAsync(shop, "first"), await AppAsync(shop, "next"));
        var id = await CreateAsync(shop.Ws, Yaml("first, next"));
        var (release, executing) = HoldNextCommand(shop);
        var started = await ApiAssert.Success<PipelineRunResponse>(await PostRunAsync(shop.Ws, id));
        await executing.Task.WaitAsync(WaitLimit, Ct);
        var running = await WaitAsync(shop.Ws, started.Id, d => d.Steps[1].Children.Count == 1);

        await ApiAssert.Success<DockerAppRunResponse>(await shop.Ws.Client.PostAsync(
            shop.Ws.Url($"{DockerAppRunEndpoints.Group}/{running.Steps[1].Children[0].RunId}/cancel"), null, Ct));
        release.SetResult();
        var done = await WaitAsync(shop.Ws, started.Id);

        Assert.Equal((RunStatus.Failed, PipelineStepStatus.Cancelled), (done.Run.Status, done.Steps[1].Status));
        Assert.Contains("Application 'first': its apply was cancelled.", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.Null((await GetAppAsync(shop.Ws, next.Id)).LastRunId);
    }

    /// <summary>The application reads the name from an earlier group so far; the step's own group gets it on the first run.</summary>
    [Fact]
    public async Task Run_CreatesTheVariableInItsGroup()
    {
        var shop = await NewShopAsync();
        var staging = await VariableRequests.GroupAsync(shop.Ws, "staging");
        var app = await AppAsync(shop, "api", groups: [shop.Ws.Id, staging.Id]);
        var id = await CreateAsync(shop.Ws, Yaml("api", "variable: { group: staging, name: SHOP_TAG }, "));

        Assert.Equal(RunStatus.Succeeded, (await EndAsync(shop.Ws, await PostRunAsync(shop.Ws, id))).Run.Status);

        Assert.Equal(["0", "1.4.1"], (await VariableRequests.ListAsync(shop.Ws)).Where(v => v.Name == Tag).Select(v => v.Value).Order());
        Assert.Contains("1.4.1", api.Docker.EnvFiles[shop.HostName][app.ComposeProject], StringComparison.Ordinal);
    }

    /// <summary>Another application's run holds the host: the apply waits in its queue, and a cancel takes it out.</summary>
    [Fact]
    public async Task Cancel_WhileTheApplyIsQueued_ItNeverStarts()
    {
        var shop = await NewShopAsync();
        var (busy, app) = (await AppAsync(shop, "busy"), await AppAsync(shop, "api"));
        var id = await CreateAsync(shop.Ws, Yaml("api"));
        var (release, executing) = HoldNextCommand(shop);
        await ApiAssert.Success<DockerAppRunResponse>(await shop.Ws.Client.PostAsJsonAsync($"{AppUrl(shop.Ws, busy.Id)}{DockerAppRunEndpoints.AppRuns}",
            new StartDockerAppRunRequest(DockerAppRunMode.Apply), TestJson.Options, Ct));
        await executing.Task.WaitAsync(WaitLimit, Ct);
        var started = await ApiAssert.Success<PipelineRunResponse>(await PostRunAsync(shop.Ws, id));

        var waiting = await WaitAsync(shop.Ws, started.Id, d => d.Steps[1].Message is not null);
        Assert.Equal("Waiting: the Docker host is busy with another run.", waiting.Steps[1].Message);
        await ApiAssert.Success<PipelineRunResponse>(await shop.Ws.Client.PostAsync($"{RunUrl(shop.Ws, started.Id)}/cancel", null, Ct));
        var done = await WaitAsync(shop.Ws, started.Id);
        release.SetResult();

        Assert.Equal(RunStatus.Cancelled, done.Run.Status);
        var apply = await ApplyOfAsync(shop.Ws, Assert.Single(done.Steps[1].Children));
        Assert.Equal((RunStatus.Cancelled, null), (apply.Run.Status, apply.Run.StartedAt));
        Assert.False((await GetAppAsync(shop.Ws, app.Id)).Deployed);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task ProtectedEnvironment_NeedsItsName_ForAStartAndForAnOldVersion()
    {
        var shop = await NewShopAsync();
        var prod = await EnvironmentRequests.CreateAsync(shop.Ws, EnvironmentRequests.Create(Prod, isProtected: true));
        await AppAsync(shop, "api", environmentId: prod.Id);
        var id = await CreateAsync(shop.Ws, Yaml("api"));

        foreach (var wrong in new[] { Array.Empty<string>(), ["staging"] })
        {
            var error = await ApiAssert.Error(await PostRunAsync(shop.Ws, id, wrong), HttpStatusCode.BadRequest, EnvironmentErrors.Codes.ConfirmationRequired);
            Assert.Contains("'prod'", error.Message, StringComparison.Ordinal);
        }
        Assert.Equal(0, await CountBuildsAsync(shop.Ws));

        var done = await EndAsync(shop.Ws, await PostRunAsync(shop.Ws, id, "PROD"));
        Assert.Equal((RunStatus.Succeeded, 1), (done.Run.Status, done.Run.Number));
        await ApiAssert.Error(await DeployAsync(shop.Ws, done.Run.Id), HttpStatusCode.BadRequest, EnvironmentErrors.Codes.ConfirmationRequired);
        Assert.Equal(RunStatus.Succeeded, (await EndAsync(shop.Ws, await DeployAsync(shop.Ws, done.Run.Id, Prod))).Run.Status);
    }

    /// <summary>The environment becomes protected while the image builds: nobody confirmed it, so nothing is changed.</summary>
    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task ProtectedAfterTheStart_IsNotDeployed()
    {
        var shop = await NewShopAsync();
        var environment = await EnvironmentRequests.CreateAsync(shop.Ws, EnvironmentRequests.Create(Prod));
        var app = await AppAsync(shop, "api", environmentId: environment.Id);
        var id = await CreateAsync(shop.Ws, Yaml("api"));
        api.Hosts.Set(shop.Host.Id, shop.Host.Name, FakeBuildHosts.Behavior.Hang);
        var other = await BlockBuildsAsync(shop);
        var started = await ApiAssert.Success<PipelineRunResponse>(await PostRunAsync(shop.Ws, id));
        await WaitAsync(shop.Ws, started.Id, d => d.Steps[0].Message is not null);

        await ApiAssert.Success<EnvironmentResponse>(await shop.Ws.Client.PutAsJsonAsync(EnvironmentRequests.Url(shop.Ws, $"/{environment.Id}"),
            new UpdateEnvironmentRequest(Prod, null, null, true, []), TestJson.Options, Ct));
        api.Hosts.Set(shop.Host.Id, shop.Host.Name, FakeBuildHosts.Behavior.Succeed);
        await ApiAssert.Success<BuildRunResponse>(await shop.Ws.Client.PostAsync(shop.Ws.Url($"{BuildEndpoints.Group}/{other}/cancel"), null, Ct));
        var done = await WaitAsync(shop.Ws, started.Id);

        Assert.Equal([PipelineStepStatus.Succeeded, PipelineStepStatus.Failed], done.Steps.Select(s => s.Status));
        Assert.Contains("protected environment 'prod', which nobody confirmed", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.Equal(("0", null), (await TagAsync(shop.Ws), (await GetAppAsync(shop.Ws, app.Id)).LastRunId));
    }

    /// <summary>A build of something else that holds the host until it is cancelled.</summary>
    private async Task<Guid> BlockBuildsAsync(Shop shop)
    {
        var repository = Assert.Single((await ApiAssert.Success<IReadOnlyList<SourceRepositoryResponse>>(
            await shop.Ws.Client.GetAsync(shop.Ws.Url(SourceRepositoryEndpoints.Group), Ct))));
        var other = await ApiAssert.Success<BuildRunResponse>(await shop.Ws.Client.PostAsJsonAsync(shop.Ws.Url(BuildEndpoints.Group),
            new StartBuildRequest(BuildSourceKind.Repository, shop.Host.Id, repository.Id, ImageName: "other"), TestJson.Options, Ct));
        await api.Hosts.Building.Task.WaitAsync(WaitLimit, Ct);
        return other.Id;
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Start_NeedsEveryPermissionOfItsDeploySteps_BeforeAnythingIsBuilt()
    {
        await using var own = new PipelineApiFactory(); // grants are installation-wide
        var shop = await NewShopAsync(own);
        var prod = await EnvironmentRequests.CreateAsync(shop.Ws, EnvironmentRequests.Create(Prod, isProtected: true));
        await AppAsync(shop, "api");
        await AppAsync(shop, "live", environmentId: prod.Id);
        var id = await CreateAsync(shop.Ws, Yaml("api"));
        var live = await CreateAsync(shop.Ws, Yaml("live").Replace("name: shop }", "name: live }", StringComparison.Ordinal));
        var user = shop.Ws.As((await TestMember.CreateAsync(own, shop.Ws, WorkspaceRoles.User)).Client);

        await NeedsAsync(await PostRunAsync(user, id), Permissions.Variables.Edit);
        await Grants.AddAsync(own, Permissions.Variables.Edit);
        await NeedsAsync(await PostRunAsync(user, live, Prod), Permissions.Apps.DeployProtected);
        Assert.Equal(0, await CountBuildsAsync(shop.Ws));
        Assert.Equal(RunStatus.Succeeded, (await EndAsync(user, await PostRunAsync(user, id))).Run.Status);

        var admins = await EndAsync(shop.Ws, await PostRunAsync(shop.Ws, live, Prod));
        await NeedsAsync(await DeployAsync(user, admins.Run.Id, Prod), Permissions.Apps.DeployProtected);
        await NeedsAsync(await user.Client.PostAsync($"{RunUrl(user, admins.Run.Id)}/cancel", null, Ct), Permissions.Apps.DeployProtected);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task OtherWorkspace_CannotDeployARun_AndLongNamesAreRefused()
    {
        var shop = await NewShopAsync();
        await AppAsync(shop, "api");
        var done = await EndAsync(shop.Ws, await PostRunAsync(shop.Ws, await CreateAsync(shop.Ws, Yaml("api"))));
        var other = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await DeployAsync(other, done.Run.Id), HttpStatusCode.NotFound, PipelineErrors.Codes.RunNotFound);
        await ApiAssert.Error(await DeployAsync(shop.Ws, done.Run.Id, new string('x', 101)), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }
}
