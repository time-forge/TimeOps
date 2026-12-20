using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Api.Hubs;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Pipelines;
using TimeOps.Application.Features.Workspaces;
using TimeOps.Contracts.Builds;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Pipelines;
using TimeOps.Contracts.Runs;
using TimeOps.Contracts.SourceRepositories;
using TimeOps.Domains.Repositories;
using TimeOps.IntegrationTests.FeatureTests.BuildTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;
using Entities = TimeOps.Domains.Entities;

namespace TimeOps.IntegrationTests.FeatureTests.PipelineTest;

/// <summary>Pipelines end to end: real workers (pipeline and build) and source adapter, fake build hosts.</summary>
public sealed class PipelineTests(BuildApiFactory api) : IClassFixture<BuildApiFactory>, IDisposable
{
    private const string HostName = "server-1";
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(30);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _repositories = Directory.CreateTempSubdirectory("timeops-pipeline-repos").FullName;

    public void Dispose() => Directory.Delete(_repositories, recursive: true);

    private static string PipelinesUrl(TestWorkspace ws) => ws.Url(PipelineEndpoints.Group);
    private static string RunsUrl(TestWorkspace ws, Guid pipelineId) => $"{PipelinesUrl(ws)}/{pipelineId}/runs";
    private static string RunUrl(TestWorkspace ws, Guid runId) => ws.Url($"{PipelineEndpoints.RunGroup}/{runId}");

    /// <summary>Two images (api, web) from the repository <c>shop</c>.</summary>
    private const string TwoImages = """
        apiVersion: timeops/v1
        kind: Pipeline
        metadata: { name: shop }
        spec:
          dockerHost: server-1
          tag: 1.4.${{ run.number }}
          sources:
            app: { repository: shop, branch: main }
          steps:
            - { name: Build api, type: build, with: { image: shop/api } }
            - { name: Build web, type: build, with: { image: shop/web } }
        """;

    private static string Git(string dir, params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) start.ArgumentList.Add(a);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output.Trim();
    }

    /// <summary>Commits everything; returns the SHA.</summary>
    private static string Commit(string dir, string content)
    {
        File.WriteAllText(Path.Combine(dir, "Dockerfile"), $"FROM alpine:3.20\nRUN echo {content}\n");
        Git(dir, "add", "-A");
        Git(dir, "-c", "user.name=t", "-c", "user.email=t@example.com", "-c", "commit.gpgsign=false", "commit", "-q", "-m", content);
        return Git(dir, "rev-parse", "HEAD");
    }

    private sealed record Shop(TestWorkspace Ws, Guid HostId, string Directory, string Sha, Guid RepositoryId);

    private async Task<(Guid Id, string Directory, string Sha)> AddRepositoryAsync(TestWorkspace ws, string name)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_repositories, Guid.NewGuid().ToString("N"))).FullName;
        Git(dir, "init", "-q", "-b", "main");
        var sha = Commit(dir, "one");
        var repository = await ApiAssert.Success<SourceRepositoryResponse>(await ws.Client.PostAsJsonAsync(ws.Url(SourceRepositoryEndpoints.Group),
            new CreateSourceRepositoryRequest(name, new Uri(dir).AbsoluteUri, null, null), TestJson.Options, Ct));
        return (repository.Id, dir, sha);
    }

    /// <summary>A workspace with the Docker host <c>server-1</c> and the repository <c>shop</c>.</summary>
    private async Task<Shop> NewShopAsync(FakeBuildHosts.Behavior behavior = FakeBuildHosts.Behavior.Succeed)
    {
        var ws = await TestWorkspace.CreateAsync(api);
        Guid hostId;
        using (var scope = api.Services.CreateScope())
        {
            var now = DateTime.UtcNow;
            var credential = new Entities.Credential(ws.Id, null, Entities.CredentialType.UsernamePassword, "dp1:never-read", null, null, now);
            var server = new Entities.Server(ws.Id, HostName, "192.0.2.10", 22, "deploy", credential.Id, "ssh-ed25519", "SHA256:never-read", now);
            var host = new Entities.DockerHost(ws.Id, HostName, server.Id, "tester", now);
            await scope.ServiceProvider.GetRequiredService<ICredentialRepository>().AddAsync(credential, Ct);
            await scope.ServiceProvider.GetRequiredService<IServerRepository>().AddAsync(server, Ct);
            var hosts = scope.ServiceProvider.GetRequiredService<IDockerHostRepository>();
            await hosts.AddAsync(host, Ct);
            await hosts.SaveChangesAsync(Ct);
            hostId = host.Id;
        }
        api.Hosts.Set(hostId, HostName, behavior);
        var (repositoryId, directory, sha) = await AddRepositoryAsync(ws, "shop");
        return new Shop(ws, hostId, directory, sha, repositoryId);
    }

    private static Task<HttpResponseMessage> PostAsync(TestWorkspace ws, string yaml) =>
        ws.Client.PostAsJsonAsync(PipelinesUrl(ws), new CreatePipelineRequest(yaml), TestJson.Options, Ct);

    private static async Task<Guid> CreateAsync(TestWorkspace ws, string yaml = TwoImages) =>
        (await ApiAssert.Success<PipelineDetailResponse>(await PostAsync(ws, yaml))).Pipeline.Id;

    private static Task<HttpResponseMessage> PostRunAsync(TestWorkspace ws, Guid pipelineId, Dictionary<string, string>? commits = null) =>
        ws.Client.PostAsJsonAsync(RunsUrl(ws, pipelineId), new StartPipelineRunRequest(commits), TestJson.Options, Ct);

    private static async Task<PipelineRunResponse> StartAsync(TestWorkspace ws, Guid pipelineId, Dictionary<string, string>? commits = null) =>
        await ApiAssert.Success<PipelineRunResponse>(await PostRunAsync(ws, pipelineId, commits));

    private static async Task<PipelineRunDetailResponse> WaitAsync(TestWorkspace ws, Guid runId, Func<PipelineRunDetailResponse, bool>? until = null)
    {
        until ??= d => d.Run.Status is not (RunStatus.Queued or RunStatus.Running);
        var deadline = DateTime.UtcNow + WaitLimit;
        while (true)
        {
            var detail = await ApiAssert.Success<PipelineRunDetailResponse>(await ws.Client.GetAsync(RunUrl(ws, runId), Ct));
            if (until(detail)) return detail;
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Run {runId} is still {detail.Run.Status}: {detail.Steps[0].Message}");
            await Task.Delay(50, Ct); // polling for a state, not a timing assertion
        }
    }

    private static async Task<BuildRunResponse> BuildAsync(TestWorkspace ws, PipelineRunStepResponse step) =>
        (await ApiAssert.Success<BuildRunDetailResponse>(
            await ws.Client.GetAsync(ws.Url($"{BuildEndpoints.Group}/{Assert.Single(step.Children).RunId}"), Ct))).Run;

    private static async Task<int> CountBuildsAsync(TestWorkspace ws) =>
        (await ApiAssert.Success<PagedResponse<BuildRunResponse>>(await ws.Client.GetAsync(ws.Url(BuildEndpoints.Group), Ct))).Total;

    [Fact]
    public async Task Run_BuildsEveryImageUnderOneTag_AndNumbersGoUp()
    {
        var shop = await NewShopAsync();
        var id = await CreateAsync(shop.Ws);

        var first = await WaitAsync(shop.Ws, (await StartAsync(shop.Ws, id)).Id);
        var second = await WaitAsync(shop.Ws, (await StartAsync(shop.Ws, id)).Id);

        Assert.Equal((RunStatus.Succeeded, 1, "1.4.1", null), (first.Run.Status, first.Run.Number, first.Run.Tag, first.Run.ErrorMessage));
        Assert.Equal((RunStatus.Succeeded, 2, "1.4.2"), (second.Run.Status, second.Run.Number, second.Run.Tag));
        Assert.Equal(["shop/api:1.4.1", "shop/web:1.4.1", "shop/api:1.4.2", "shop/web:1.4.2"], api.Hosts.ImageReferences(shop.HostId));
        Assert.Equal(shop.Sha, Assert.Single(first.Run.Sources).Commit);
        Assert.Equal(["Build api", "Build web"], first.Steps.Select(s => s.Name));
        Assert.All(first.Steps, s => Assert.Equal((PipelineStepStatus.Succeeded, true, true), (s.Status, s.StartedAt is not null, s.FinishedAt is not null)));
        var build = await BuildAsync(shop.Ws, first.Steps[1]);
        Assert.Equal(("shop/web:1.4.1", shop.Sha), (build.Image, build.CommitSha));
        Assert.EndsWith("(pipeline shop #1)", build.TriggeredBy, StringComparison.Ordinal);

        var runs = await ApiAssert.Success<PagedResponse<PipelineRunResponse>>(await shop.Ws.Client.GetAsync(RunsUrl(shop.Ws, id), Ct));
        Assert.Equal([2, 1], runs.Items.Select(r => r.Number));
        var listed = Assert.Single(await ApiAssert.Success<List<PipelineResponse>>(await shop.Ws.Client.GetAsync(PipelinesUrl(shop.Ws), Ct)));
        Assert.Equal(second.Run.Id, listed.LastRun?.Id);
    }

    [Fact]
    public async Task Run_SeveralRepositories_BuildsEachFromItsOwn()
    {
        var shop = await NewShopAsync();
        var (_, _, webSha) = await AddRepositoryAsync(shop.Ws, "shop-web");
        var id = await CreateAsync(shop.Ws, """
            apiVersion: timeops/v1
            kind: Pipeline
            metadata: { name: two }
            spec:
              dockerHost: server-1
              sources:
                api: { repository: shop }
                web: { repository: shop-web }
              steps:
                - { name: Build web, type: build, source: web, with: { image: shop/web } }
                - { name: Build api, type: build, source: api, with: { image: shop/api } }
            """);

        var done = await WaitAsync(shop.Ws, (await StartAsync(shop.Ws, id)).Id);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal((webSha, "shop-web"), ((await BuildAsync(shop.Ws, done.Steps[0])).CommitSha, (await BuildAsync(shop.Ws, done.Steps[0])).RepositoryName));
        Assert.Equal((shop.Sha, "shop"), ((await BuildAsync(shop.Ws, done.Steps[1])).CommitSha, (await BuildAsync(shop.Ws, done.Steps[1])).RepositoryName));
    }

    [Fact]
    public async Task Run_StepFails_SkipsTheRest_AndSaysWhy()
    {
        var shop = await NewShopAsync(FakeBuildHosts.Behavior.Fail);
        var id = await CreateAsync(shop.Ws);

        var done = await WaitAsync(shop.Ws, (await StartAsync(shop.Ws, id)).Id);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.StartsWith("Step 'Build api' failed: ", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.Contains(FakeBuildHosts.FailureLine, done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.Equal([PipelineStepStatus.Failed, PipelineStepStatus.Skipped], done.Steps.Select(s => s.Status));
        Assert.Empty(done.Steps[1].Children);
        Assert.Null(done.Steps[1].StartedAt);
        Assert.Equal(1, await CountBuildsAsync(shop.Ws));
    }

    [Fact]
    public async Task Run_BranchIsGone_FailsBeforeAnyBuild()
    {
        var shop = await NewShopAsync();
        var id = await CreateAsync(shop.Ws, TwoImages.Replace("branch: main", "branch: nope", StringComparison.Ordinal));

        var done = await WaitAsync(shop.Ws, (await StartAsync(shop.Ws, id)).Id);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.StartsWith("Source 'app': ", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.All(done.Steps, s => Assert.Equal(PipelineStepStatus.Skipped, s.Status));
        Assert.Equal(0, await CountBuildsAsync(shop.Ws));
    }

    /// <summary>The host builds something else: the step waits. A push meanwhile does not change what the run builds.</summary>
    [Fact]
    public async Task Run_HostBusy_WaitsItsTurn_AndBuildsTheCommitOfTheStart()
    {
        var shop = await NewShopAsync(FakeBuildHosts.Behavior.Hang);
        var other = await ApiAssert.Success<BuildRunResponse>(await shop.Ws.Client.PostAsJsonAsync(shop.Ws.Url(BuildEndpoints.Group),
            new StartBuildRequest(BuildSourceKind.Repository, shop.HostId, shop.RepositoryId, ImageName: "other"), TestJson.Options, Ct));
        await api.Hosts.Building.Task.WaitAsync(WaitLimit, Ct);
        var id = await CreateAsync(shop.Ws);

        var started = await StartAsync(shop.Ws, id);
        var waiting = await WaitAsync(shop.Ws, started.Id, d => d.Steps[0].Message is not null);
        Assert.StartsWith("Waiting: ", waiting.Steps[0].Message, StringComparison.Ordinal);
        Assert.Equal((PipelineStepStatus.Running, PipelineStepStatus.Pending), (waiting.Steps[0].Status, waiting.Steps[1].Status));
        Assert.NotEqual(shop.Sha, Commit(shop.Directory, "two"));
        api.Hosts.Set(shop.HostId, HostName, FakeBuildHosts.Behavior.Succeed);
        await ApiAssert.Success<BuildRunResponse>(await shop.Ws.Client.PostAsync(shop.Ws.Url($"{BuildEndpoints.Group}/{other.Id}/cancel"), null, Ct));
        var done = await WaitAsync(shop.Ws, started.Id);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Null(done.Steps[0].Message);
        foreach (var step in done.Steps) Assert.Equal(shop.Sha, (await BuildAsync(shop.Ws, step)).CommitSha);
    }

    [Fact]
    public async Task Cancel_WhileWaitingForTheHost_StartsNoBuild()
    {
        var shop = await NewShopAsync(FakeBuildHosts.Behavior.Hang);
        var other = await ApiAssert.Success<BuildRunResponse>(await shop.Ws.Client.PostAsJsonAsync(shop.Ws.Url(BuildEndpoints.Group),
            new StartBuildRequest(BuildSourceKind.Repository, shop.HostId, shop.RepositoryId, ImageName: "other"), TestJson.Options, Ct));
        await api.Hosts.Building.Task.WaitAsync(WaitLimit, Ct);
        var started = await StartAsync(shop.Ws, await CreateAsync(shop.Ws));
        await WaitAsync(shop.Ws, started.Id, d => d.Steps[0].Message is not null);

        await ApiAssert.Success<PipelineRunResponse>(await shop.Ws.Client.PostAsync($"{RunUrl(shop.Ws, started.Id)}/cancel", null, Ct));
        var done = await WaitAsync(shop.Ws, started.Id);

        Assert.Equal(RunStatus.Cancelled, done.Run.Status);
        Assert.Equal([PipelineStepStatus.Cancelled, PipelineStepStatus.Skipped], done.Steps.Select(s => s.Status));
        Assert.Equal(1, await CountBuildsAsync(shop.Ws)); // only the other one, still running
        await shop.Ws.Client.PostAsync(shop.Ws.Url($"{BuildEndpoints.Group}/{other.Id}/cancel"), null, Ct);
    }

    [Fact]
    public async Task Cancel_StopsTheBuildToo_AndOneRunIsActiveAtATime()
    {
        var shop = await NewShopAsync(FakeBuildHosts.Behavior.Hang);
        var id = await CreateAsync(shop.Ws);
        var started = await StartAsync(shop.Ws, id);
        await api.Hosts.Building.Task.WaitAsync(WaitLimit, Ct);

        await ApiAssert.Error(await PostRunAsync(shop.Ws, id), HttpStatusCode.Conflict, PipelineErrors.Codes.RunActive);
        await ApiAssert.Error(await shop.Ws.Client.DeleteAsync($"{PipelinesUrl(shop.Ws)}/{id}", Ct), HttpStatusCode.Conflict, PipelineErrors.Codes.RunActive);
        await ApiAssert.Success<PipelineRunResponse>(await shop.Ws.Client.PostAsync($"{RunUrl(shop.Ws, started.Id)}/cancel", null, Ct));
        var done = await WaitAsync(shop.Ws, started.Id);

        Assert.Equal((RunStatus.Cancelled, null), (done.Run.Status, done.Run.ErrorMessage));
        Assert.Equal([PipelineStepStatus.Cancelled, PipelineStepStatus.Skipped], done.Steps.Select(s => s.Status));
        Assert.Equal(RunStatus.Cancelled, (await BuildAsync(shop.Ws, done.Steps[0])).Status);
        await ApiAssert.Error(await shop.Ws.Client.PostAsync($"{RunUrl(shop.Ws, started.Id)}/cancel", null, Ct), HttpStatusCode.Conflict,
            PipelineErrors.Codes.RunNotCancellable);

        // Its runs go with the pipeline; the build stays.
        Assert.Equal(HttpStatusCode.NoContent, (await shop.Ws.Client.DeleteAsync($"{PipelinesUrl(shop.Ws)}/{id}", Ct)).StatusCode);
        await ApiAssert.Error(await shop.Ws.Client.GetAsync(RunUrl(shop.Ws, started.Id), Ct), HttpStatusCode.NotFound, PipelineErrors.Codes.RunNotFound);
        Assert.Equal(1, await CountBuildsAsync(shop.Ws));
    }

    /// <summary>Someone cancels the build on the Builds page: the pipeline did not get its image, so it fails.</summary>
    [Fact]
    public async Task Run_ItsBuildIsCancelled_Fails()
    {
        var shop = await NewShopAsync(FakeBuildHosts.Behavior.Hang);
        var started = await StartAsync(shop.Ws, await CreateAsync(shop.Ws));
        await api.Hosts.Building.Task.WaitAsync(WaitLimit, Ct);
        var running = await WaitAsync(shop.Ws, started.Id, d => d.Steps[0].Children.Count > 0);

        await ApiAssert.Success<BuildRunResponse>(await shop.Ws.Client.PostAsync(
            shop.Ws.Url($"{BuildEndpoints.Group}/{running.Steps[0].Children[0].RunId}/cancel"), null, Ct));
        var done = await WaitAsync(shop.Ws, started.Id);

        Assert.Equal((RunStatus.Failed, "The build of step 'Build api' was cancelled."), (done.Run.Status, done.Run.ErrorMessage));
        Assert.Equal([PipelineStepStatus.Cancelled, PipelineStepStatus.Skipped], done.Steps.Select(s => s.Status));
    }

    [Fact]
    public async Task Start_AtTheSameTime_GivesOneRun_AndNoNumberIsLost()
    {
        var shop = await NewShopAsync(FakeBuildHosts.Behavior.Hang);
        var id = await CreateAsync(shop.Ws);

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => PostRunAsync(shop.Ws, id)));

        var started = await ApiAssert.Success<PipelineRunResponse>(Assert.Single(responses, r => r.IsSuccessStatusCode));
        Assert.Equal(1, started.Number);
        foreach (var refused in responses.Where(r => !r.IsSuccessStatusCode))
            await ApiAssert.Error(refused, HttpStatusCode.Conflict, PipelineErrors.Codes.RunActive);
        await WaitAsync(shop.Ws, started.Id, d => d.Run.Status == RunStatus.Running);
        await ApiAssert.Success<PipelineRunResponse>(await shop.Ws.Client.PostAsync($"{RunUrl(shop.Ws, started.Id)}/cancel", null, Ct));
        await WaitAsync(shop.Ws, started.Id);
        api.Hosts.Set(shop.HostId, HostName, FakeBuildHosts.Behavior.Succeed);
        var next = await StartAsync(shop.Ws, id);
        Assert.Equal(2, next.Number);
        await WaitAsync(shop.Ws, next.Id);
    }

    [Fact]
    public async Task Start_WithACommit_BuildsThatOne()
    {
        var shop = await NewShopAsync();
        var newer = Commit(shop.Directory, "two");
        var id = await CreateAsync(shop.Ws);

        var old = await WaitAsync(shop.Ws, (await StartAsync(shop.Ws, id, new() { ["app"] = shop.Sha })).Id);
        var head = await WaitAsync(shop.Ws, (await StartAsync(shop.Ws, id)).Id);

        Assert.Equal((shop.Sha, shop.Sha), (old.Run.Sources[0].Commit, (await BuildAsync(shop.Ws, old.Steps[0])).CommitSha));
        Assert.Equal((newer, newer), (head.Run.Sources[0].Commit, (await BuildAsync(shop.Ws, head.Steps[0])).CommitSha));
        await ApiAssert.Error(await PostRunAsync(shop.Ws, id, new() { ["nope"] = shop.Sha }), HttpStatusCode.BadRequest, PipelineErrors.Codes.SourceUnknown);
    }

    [Theory]
    [Trait(TestTraits.Category, TestTraits.Security)]
    [InlineData("--upload-pack=touch /tmp/x")]
    [InlineData("abcdef1\n")]
    [InlineData("main")]
    [InlineData("")]
    public async Task Start_CommitThatIsNoSha_IsRefused(string commit)
    {
        var ws = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await PostRunAsync(ws, Guid.NewGuid(), new() { ["app"] = commit }), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
    }

    /// <summary>Names are looked up again at the start: a missing one refuses it, and no number is used.</summary>
    [Fact]
    public async Task Start_RepositoryIsGone_IsRefusedWithItsName()
    {
        var shop = await NewShopAsync();
        var id = await CreateAsync(shop.Ws);
        Assert.Equal(HttpStatusCode.NoContent,
            (await shop.Ws.Client.DeleteAsync(shop.Ws.Url($"{SourceRepositoryEndpoints.Group}/{shop.RepositoryId}"), Ct)).StatusCode);

        var error = await ApiAssert.Error(await PostRunAsync(shop.Ws, id), HttpStatusCode.BadRequest, PipelineErrors.Codes.Invalid);
        Assert.Contains("no repository named 'shop'", error.Message, StringComparison.Ordinal);

        await AddRepositoryAsync(shop.Ws, "shop");
        Assert.Equal(1, (await WaitAsync(shop.Ws, (await StartAsync(shop.Ws, id)).Id)).Run.Number);
    }

    [Fact]
    public async Task Save_ChecksTheFileAndItsNames()
    {
        var shop = await NewShopAsync();
        var id = await CreateAsync(shop.Ws);

        await ApiAssert.Error(await PostAsync(shop.Ws, TwoImages), HttpStatusCode.Conflict, PipelineErrors.Codes.NameTaken);
        await ApiAssert.Error(await PostAsync(shop.Ws, ""), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        foreach (var (yaml, message) in new[]
                 {
                     (TwoImages.Replace("server-1", "server-9", StringComparison.Ordinal), "no Docker host named 'server-9'"),
                     (TwoImages.Replace("repository: shop", "repository: nope", StringComparison.Ordinal), "no repository named 'nope'"),
                     (TwoImages.Replace("type: build, with: { image: shop/api", "type: run, with: { image: shop/api", StringComparison.Ordinal), "'run' is not a step type"),
                     ("a: &a [*a]", ""),
                 })
        {
            var error = await ApiAssert.Error(await PostAsync(shop.Ws, yaml), HttpStatusCode.BadRequest, PipelineErrors.Codes.Invalid);
            Assert.Contains(message, error.Message, StringComparison.Ordinal);
            var checkedFile = await ApiAssert.Success<PipelineValidationResponse>(await shop.Ws.Client.PostAsJsonAsync(
                $"{PipelinesUrl(shop.Ws)}/validate", new ValidatePipelineRequest(yaml), TestJson.Options, Ct));
            Assert.Equal((false, error.Message), (checkedFile.Valid, checkedFile.Error));
        }

        var renamed = await ApiAssert.Success<PipelineDetailResponse>(await shop.Ws.Client.PutAsJsonAsync($"{PipelinesUrl(shop.Ws)}/{id}",
            new UpdatePipelineRequest(TwoImages.Replace("name: shop }", "name: shop-2 }", StringComparison.Ordinal)), TestJson.Options, Ct));
        Assert.Equal("shop-2", renamed.Pipeline.Name);
        await ApiAssert.Success<PipelineDetailResponse>(await PostAsync(shop.Ws, TwoImages)); // the old name is free again
    }

    /// <summary>A change of the file does not touch a run that was already started.</summary>
    [Fact]
    public async Task Run_KeepsTheFileItStartedWith()
    {
        var shop = await NewShopAsync(FakeBuildHosts.Behavior.Hang);
        var id = await CreateAsync(shop.Ws);
        var started = await StartAsync(shop.Ws, id);
        await api.Hosts.Building.Task.WaitAsync(WaitLimit, Ct);

        await ApiAssert.Success<PipelineDetailResponse>(await shop.Ws.Client.PutAsJsonAsync($"{PipelinesUrl(shop.Ws)}/{id}",
            new UpdatePipelineRequest(TwoImages.Replace("shop/web", "shop/other", StringComparison.Ordinal)), TestJson.Options, Ct));
        var detail = await ApiAssert.Success<PipelineRunDetailResponse>(await shop.Ws.Client.GetAsync(RunUrl(shop.Ws, started.Id), Ct));

        Assert.Equal(TwoImages, detail.Yaml);
        await ApiAssert.Success<PipelineRunResponse>(await shop.Ws.Client.PostAsync($"{RunUrl(shop.Ws, started.Id)}/cancel", null, Ct));
        await WaitAsync(shop.Ws, started.Id);
    }

    /// <summary>The worker died: the sweep ends the run, and its steps are shown as what that means.</summary>
    [Fact]
    public async Task ExpiredLease_IsInterrupted_AndItsStepsToo()
    {
        var shop = await NewShopAsync();
        var id = await CreateAsync(shop.Ws);
        Guid runId;
        using (var scope = api.Services.CreateScope())
        {
            var pipeline = (await scope.ServiceProvider.GetRequiredService<IPipelineRepository>().FindAsync(shop.Ws.Id, id, Ct))!;
            pipeline.TakeRunNumber();
            var now = DateTime.UtcNow;
            var run = new Entities.PipelineRun(pipeline, "1.4.1", shop.HostId, HostName, "[]", "tester", now);
            var building = new Entities.PipelineRunStep(run, 1, "Build api", "build");
            building.Start(now);
            var runs = scope.ServiceProvider.GetRequiredService<IPipelineRunRepository>();
            Assert.True(await runs.TryAddAsync(run, [building, new Entities.PipelineRunStep(run, 2, "Build web", "build")], Ct));
            Assert.True(await runs.TryClaimAsync(run.Id, "dead-process", now.AddMinutes(-1), now.AddMinutes(-2), Ct));
            await runs.InterruptExpiredAsync(now, Ct);
            runId = run.Id;
        }

        var detail = await ApiAssert.Success<PipelineRunDetailResponse>(await shop.Ws.Client.GetAsync(RunUrl(shop.Ws, runId), Ct));

        Assert.Equal(RunStatus.Interrupted, detail.Run.Status);
        Assert.Equal([PipelineStepStatus.Interrupted, PipelineStepStatus.Skipped], detail.Steps.Select(s => s.Status));
        Assert.Equal(0, await CountBuildsAsync(shop.Ws));
        Assert.Equal(2, (await WaitAsync(shop.Ws, (await StartAsync(shop.Ws, id)).Id)).Run.Number); // a new run is not blocked
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task RoleUser_MayRun_NotEdit()
    {
        var shop = await NewShopAsync();
        var id = await CreateAsync(shop.Ws);
        var user = shop.Ws.As((await TestMember.CreateAsync(api, shop.Ws, Entities.WorkspaceRoles.User)).Client);

        await ApiAssert.Error(await PostAsync(user, TwoImages), HttpStatusCode.Forbidden, WorkspaceErrors.Codes.PermissionRequired);
        await ApiAssert.Error(await user.Client.PutAsJsonAsync($"{PipelinesUrl(user)}/{id}", new UpdatePipelineRequest(TwoImages), TestJson.Options, Ct),
            HttpStatusCode.Forbidden, WorkspaceErrors.Codes.PermissionRequired);
        await ApiAssert.Error(await user.Client.DeleteAsync($"{PipelinesUrl(user)}/{id}", Ct), HttpStatusCode.Forbidden, WorkspaceErrors.Codes.PermissionRequired);
        Assert.Equal(RunStatus.Succeeded, (await WaitAsync(user, (await StartAsync(user, id)).Id)).Run.Status);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task OtherWorkspace_CannotReachAPipelineOrItsRun()
    {
        var shop = await NewShopAsync();
        var id = await CreateAsync(shop.Ws);
        var run = await WaitAsync(shop.Ws, (await StartAsync(shop.Ws, id)).Id);
        var other = await TestWorkspace.CreateAsync(api);

        await ApiAssert.Error(await other.Client.GetAsync($"{PipelinesUrl(other)}/{id}", Ct), HttpStatusCode.NotFound, PipelineErrors.Codes.NotFound);
        await ApiAssert.Error(await other.Client.GetAsync(RunsUrl(other, id), Ct), HttpStatusCode.NotFound, PipelineErrors.Codes.NotFound);
        await ApiAssert.Error(await PostRunAsync(other, id), HttpStatusCode.NotFound, PipelineErrors.Codes.NotFound);
        await ApiAssert.Error(await other.Client.DeleteAsync($"{PipelinesUrl(other)}/{id}", Ct), HttpStatusCode.NotFound, PipelineErrors.Codes.NotFound);
        await ApiAssert.Error(await other.Client.GetAsync(RunUrl(other, run.Run.Id), Ct), HttpStatusCode.NotFound, PipelineErrors.Codes.RunNotFound);
        await ApiAssert.Error(await other.Client.PostAsync($"{RunUrl(other, run.Run.Id)}/cancel", null, Ct), HttpStatusCode.NotFound,
            PipelineErrors.Codes.RunNotFound);
        // The other workspace has neither the host nor the repository: names never reach across.
        await ApiAssert.Error(await PostAsync(other, TwoImages), HttpStatusCode.BadRequest, PipelineErrors.Codes.Invalid);
    }

    [Fact]
    public async Task Hub_SendsStepsAndTheFinalStatus()
    {
        var shop = await NewShopAsync(FakeBuildHosts.Behavior.Hang);
        var started = await StartAsync(shop.Ws, await CreateAsync(shop.Ws));
        await api.Hosts.Building.Task.WaitAsync(WaitLimit, Ct);
        var cookie = await api.GetAuthCookieAsync();
        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(api.Server.BaseAddress, PipelinesHub.Route.TrimStart('/')), options =>
            {
                options.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.Headers["Cookie"] = cookie;
            })
            .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower)))
            .Build();
        var steps = new ConcurrentQueue<PipelineRunStepResponse>();
        var ended = new TaskCompletionSource<PipelineRunResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
        hub.On<Guid, PipelineRunStepResponse>(PipelinesHub.Events.Step, (_, step) => steps.Enqueue(step));
        hub.On<Guid, PipelineRunResponse>(PipelinesHub.Events.Status, (_, run) =>
        {
            if (run.Status is not (RunStatus.Queued or RunStatus.Running)) ended.TrySetResult(run);
        });
        await hub.StartAsync(Ct);

        var now = await hub.InvokeAsync<PipelineRunDetailResponse>(nameof(PipelinesHub.Subscribe), shop.Ws.Id, started.Id, Ct);
        await ApiAssert.Success<PipelineRunResponse>(await shop.Ws.Client.PostAsync($"{RunUrl(shop.Ws, started.Id)}/cancel", null, Ct));
        var final = await ended.Task.WaitAsync(WaitLimit, Ct);

        Assert.Equal((RunStatus.Running, PipelineStepStatus.Running), (now.Run.Status, now.Steps[0].Status));
        Assert.Equal(RunStatus.Cancelled, final.Status);
        Assert.Contains(steps, s => s is { Sequence: 1, Status: PipelineStepStatus.Cancelled });
        Assert.Contains(steps, s => s is { Sequence: 2, Status: PipelineStepStatus.Skipped });
    }
}
