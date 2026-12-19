using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using TimeOps.Api.Endpoints;
using TimeOps.Api.Hubs;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Builds;
using TimeOps.Contracts.Builds;
using TimeOps.Contracts.Common;
using TimeOps.Contracts.Runs;
using TimeOps.Contracts.SourceRepositories;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.IntegrationTests.Infrastructure.Fakes;
using Xunit;

namespace TimeOps.IntegrationTests.FeatureTests.BuildTest;

/// <summary>Builds end to end: real worker and source adapter, fake build hosts.</summary>
public sealed class BuildTests(BuildApiFactory api) : IClassFixture<BuildApiFactory>, IDisposable
{
    private const string Dockerfile = "FROM alpine:3.20\nRUN echo hello\n";
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(20);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _outside = Directory.CreateTempSubdirectory("timeops-build-outside").FullName;

    public void Dispose() => Directory.Delete(_outside, recursive: true);

    private static string BuildsUrl(TestWorkspace ws) => ws.Url(BuildEndpoints.Group);
    private static string BuildUrl(TestWorkspace ws, Guid id) => ws.Url($"{BuildEndpoints.Group}/{id}");

    /// <summary>A directory under the allowed root with a Dockerfile.</summary>
    private string NewDirectory(string name = "web-app", string? root = null)
    {
        var dir = Directory.CreateDirectory(Path.Combine(root ?? api.PathRoot, Guid.NewGuid().ToString("N"), name)).FullName;
        File.WriteAllText(Path.Combine(dir, "Dockerfile"), Dockerfile);
        return dir;
    }

    private static Task<HttpResponseMessage> PostAsync(TestWorkspace ws, StartBuildRequest request) =>
        ws.Client.PostAsJsonAsync(BuildsUrl(ws), request, TestJson.Options, Ct);

    private static StartBuildRequest PathBuild(Guid hostId, string dir, string? imageName = null, string? contextPath = null) =>
        new(BuildSourceKind.Path, hostId, SourcePath: dir, ImageName: imageName, ContextPath: contextPath);

    private static async Task<BuildRunDetailResponse> WaitAsync(TestWorkspace ws, Guid id)
    {
        var deadline = DateTime.UtcNow + WaitLimit;
        while (true)
        {
            var detail = await ApiAssert.Success<BuildRunDetailResponse>(await ws.Client.GetAsync(BuildUrl(ws, id), Ct));
            if (detail.Run.Status is not (RunStatus.Queued or RunStatus.Running)) return detail;
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Build {id} still {detail.Run.Status}.");
            await Task.Delay(50, Ct); // polling for completion, not a timing assertion
        }
    }

    private static async Task<BuildRunDetailResponse> BuildToEndAsync(TestWorkspace ws, StartBuildRequest request) =>
        await WaitAsync(ws, (await ApiAssert.Success<BuildRunResponse>(await PostAsync(ws, request))).Id);

    private static async Task<List<RunLogLine>> LogsAsync(TestWorkspace ws, Guid id) =>
        await ApiAssert.Success<List<RunLogLine>>(await ws.Client.GetAsync($"{BuildUrl(ws, id)}/logs", Ct));

    private static string Git(string dir, params string[] args)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) start.ArgumentList.Add(a);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return output.Trim();
    }

    [Fact]
    public async Task Options_WithRoot_EnablesPathBuilds()
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var options = await ApiAssert.Success<BuildOptionsResponse>(await ws.Client.GetAsync($"{BuildsUrl(ws)}{BuildEndpoints.Options}", Ct));

        Assert.True(options.PathBuildsEnabled);
        Assert.Equal([api.PathRoot], options.PathRoots);
    }

    /// <summary>The role user may build saved repositories; a directory of the TimeOps machine is a source only an editor adds.</summary>
    [Fact]
    public async Task Start_PathBuild_NeedsRepositoryEdit()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var user = ws.As((await TestMember.CreateAsync(api, ws, TimeOps.Domains.Entities.WorkspaceRoles.User)).Client);

        await ApiAssert.Error(await PostAsync(user, PathBuild(Guid.NewGuid(), NewDirectory())), HttpStatusCode.Forbidden,
            TimeOps.Application.Features.Workspaces.WorkspaceErrors.Codes.PermissionRequired);
    }

    [Fact]
    public async Task Start_PathBuild_SucceedsWithImageStepsAndLog()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var hostId = api.Hosts.Add("builder-1");

        var done = await BuildToEndAsync(ws, PathBuild(hostId, NewDirectory()));

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal("web-app:latest", done.Run.Image);
        Assert.Equal(FakeBuildHosts.ImageId, done.Run.ImageId);
        Assert.Equal("builder-1", done.Run.DockerHostName);
        Assert.Null(done.Run.CommitSha);
        Assert.False(api.Hosts.Labels[hostId].ContainsKey(BuildLabels.Revision)); // a directory has no commit
        Assert.Equal(done.Run.SourcePath, api.Hosts.Labels[hostId][BuildLabels.Source]);
        Assert.True(done.Run.ContextBytes > 0);
        Assert.True(api.Hosts.ContextBytes[hostId] > 0);
        Assert.Equal([BuildRunSteps.FetchSource, BuildRunSteps.Connect, BuildRunSteps.BuildImage, BuildRunSteps.CleanUpImages], done.Steps.Select(s => s.Name));
        Assert.All(done.Steps, s => Assert.Equal("ok", s.Status));
        var logs = await LogsAsync(ws, done.Run.Id);
        Assert.Contains(logs, l => l.Text == FakeBuildHosts.BuildLine);
        Assert.Contains(logs, l => l.Text.Contains(FakeBuildHosts.DockerVersion, StringComparison.Ordinal));
        Assert.Equal(done.Run.LastSeq, logs[^1].Seq);
    }

    [Theory]
    [InlineData("My  Web.App (v2)", "my-web-app-v2:latest")]
    [InlineData("___", "build:latest")]
    public async Task Start_PathBuild_WithoutImageName_MakesOneFromTheDirectory(string directory, string image)
    {
        var ws = await TestWorkspace.CreateAsync(api);

        var done = await BuildToEndAsync(ws, PathBuild(api.Hosts.Add("builder-name"), NewDirectory(directory)));

        Assert.Equal((RunStatus.Succeeded, image), (done.Run.Status, done.Run.Image));
    }

    [Fact]
    public async Task Start_RepositoryBuild_RecordsCommitAndShortShaTag_AndRemovesSnapshot()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var repoDir = Directory.CreateDirectory(Path.Combine(_outside, Guid.NewGuid().ToString("N"))).FullName;
        Git(repoDir, "init", "-q", "-b", "main");
        Directory.CreateDirectory(Path.Combine(repoDir, "src"));
        File.WriteAllText(Path.Combine(repoDir, "src", "Dockerfile"), Dockerfile);
        Git(repoDir, "add", "-A");
        Git(repoDir, "-c", "user.name=t", "-c", "user.email=t@example.com", "-c", "commit.gpgsign=false", "commit", "-q", "-m", "Add Dockerfile");
        var sha = Git(repoDir, "rev-parse", "HEAD");
        var repository = await ApiAssert.Success<SourceRepositoryResponse>(await ws.Client.PostAsJsonAsync(
            ws.Url(SourceRepositoryEndpoints.Group), new CreateSourceRepositoryRequest("shop-web", new Uri(repoDir).AbsoluteUri, null, null),
            TestJson.Options, Ct));
        var hostId = api.Hosts.Add("builder-2");

        var done = await BuildToEndAsync(ws, new StartBuildRequest(BuildSourceKind.Repository, hostId, repository.Id, "main", ContextPath: "src"));

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal(sha, done.Run.CommitSha);
        Assert.Equal($"shop-web:{sha[..12]}", done.Run.Image);
        Assert.Equal("shop-web", done.Run.RepositoryName);
        Assert.Equal(new Dictionary<string, string>
        {
            [BuildLabels.Build] = done.Run.Id.ToString(),
            [BuildLabels.Workspace] = ws.Id.ToString(),
            [BuildLabels.Source] = "shop-web",
            [BuildLabels.Revision] = sha,
        }, api.Hosts.Labels[hostId]);
        var work = Path.Combine(api.SourcesCacheDirectory, "work");
        Assert.False(Directory.Exists(work) && Directory.EnumerateDirectories(work).Any(d => d.Contains(done.Run.Id.ToString("N"))));
    }

    [Fact]
    public async Task Start_InvalidOrUnknownInput_ReturnsErrors()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var hostId = api.Hosts.Add("builder-3");
        var dir = NewDirectory();

        await ApiAssert.Error(await PostAsync(ws, PathBuild(hostId, dir, imageName: "Bad Name")), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await PostAsync(ws, PathBuild(hostId, dir, contextPath: "../up")), HttpStatusCode.BadRequest,
            CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await PostAsync(ws, new StartBuildRequest(BuildSourceKind.Repository, hostId, Guid.NewGuid(), SourcePath: dir)),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await PostAsync(ws, new StartBuildRequest(BuildSourceKind.Repository, hostId, Guid.NewGuid())), HttpStatusCode.NotFound,
            BuildErrors.Codes.RepositoryNotFound);
        await ApiAssert.Error(await PostAsync(ws, PathBuild(Guid.NewGuid(), dir)), HttpStatusCode.NotFound, BuildErrors.Codes.HostNotFound);
        await ApiAssert.Error(await ws.Client.GetAsync(BuildUrl(ws, Guid.NewGuid()), Ct), HttpStatusCode.NotFound, BuildErrors.Codes.NotFound);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Start_PathOutsideRoots_OrLinkedOut_ReturnsPathNotAllowed()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var hostId = api.Hosts.Add("builder-4");
        var outside = NewDirectory(root: _outside);
        var link = Path.Combine(api.PathRoot, "link-" + Guid.NewGuid().ToString("N"));
        Directory.CreateSymbolicLink(link, outside);

        await ApiAssert.Error(await PostAsync(ws, PathBuild(hostId, outside)), HttpStatusCode.BadRequest, BuildErrors.Codes.PathNotAllowed);
        await ApiAssert.Error(await PostAsync(ws, PathBuild(hostId, link)), HttpStatusCode.BadRequest, BuildErrors.Codes.PathNotAllowed);
        await ApiAssert.Error(await PostAsync(ws, PathBuild(hostId, Path.Combine(api.PathRoot, "missing"))), HttpStatusCode.BadRequest,
            BuildErrors.Codes.PathNotAllowed);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task Build_ContextLinkedOutOfSource_Fails()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var hostId = api.Hosts.Add("builder-5");
        var dir = NewDirectory();
        Directory.CreateSymbolicLink(Path.Combine(dir, "ctx"), NewDirectory(root: _outside));

        var done = await BuildToEndAsync(ws, PathBuild(hostId, dir, contextPath: "ctx"));

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains("inside the source", done.Run.ErrorMessage);
        Assert.False(api.Hosts.ContextBytes.ContainsKey(hostId));
    }

    [Fact]
    public async Task Build_DockerfileStepFails_RecordsTheErrorLine()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var hostId = api.Hosts.Add("builder-6", FakeBuildHosts.Behavior.Fail);

        var done = await BuildToEndAsync(ws, PathBuild(hostId, NewDirectory()));

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains(FakeBuildHosts.FailureLine, done.Run.ErrorMessage);
        Assert.Null(done.Run.ImageId);
        Assert.Equal("failed", done.Steps[^1].Status);
    }

    [Fact]
    public async Task Start_HostBusy_ReturnsConflict_ThenCancelStopsTheBuild()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var hostId = api.Hosts.Add("builder-7", FakeBuildHosts.Behavior.Hang);
        var dir = NewDirectory();
        var first = await ApiAssert.Success<BuildRunResponse>(await PostAsync(ws, PathBuild(hostId, dir)));
        await api.Hosts.Building.Task.WaitAsync(WaitLimit, Ct);

        await ApiAssert.Error(await PostAsync(ws, PathBuild(hostId, dir)), HttpStatusCode.Conflict, BuildErrors.Codes.HostBusy);
        await ApiAssert.Success<BuildRunResponse>(await ws.Client.PostAsync($"{BuildUrl(ws, first.Id)}/cancel", null, Ct));
        var done = await WaitAsync(ws, first.Id);

        Assert.Equal(RunStatus.Cancelled, done.Run.Status);
        Assert.Null(done.Run.ErrorMessage);
        await ApiAssert.Error(await ws.Client.PostAsync($"{BuildUrl(ws, first.Id)}/cancel", null, Ct), HttpStatusCode.Conflict,
            BuildErrors.Codes.NotCancellable);
    }

    [Fact]
    public async Task Rebuild_QueuesTheSameInputs_AndListFilters()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var hostId = api.Hosts.Add("builder-8");
        var first = await BuildToEndAsync(ws, PathBuild(hostId, NewDirectory(), imageName: "shop/web"));

        var again = await ApiAssert.Success<BuildRunResponse>(await ws.Client.PostAsync($"{BuildUrl(ws, first.Run.Id)}/rebuild", null, Ct));
        var done = await WaitAsync(ws, again.Id);

        Assert.Equal(first.Run.Id, done.Run.RebuildOfId);
        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Equal("shop/web:latest", done.Run.Image);
        var list = await ApiAssert.Success<PagedResponse<BuildRunResponse>>(
            await ws.Client.GetAsync($"{BuildsUrl(ws)}?dockerHostId={hostId}&status=succeeded", Ct));
        Assert.Equal([again.Id, first.Run.Id], list.Items.Select(r => r.Id));
        await ApiAssert.Error(await ws.Client.GetAsync($"{BuildsUrl(ws)}?status=nope", Ct), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
        await ApiAssert.Error(await ws.Client.PostAsync($"{BuildUrl(ws, Guid.NewGuid())}/rebuild", null, Ct), HttpStatusCode.NotFound,
            BuildErrors.Codes.NotFound);
    }

    [Fact]
    public async Task Build_KeepsTheThreeNewestImagesOfItsName_AndNeverOthers()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var hostId = api.Hosts.Add("builder-11");
        var dir = NewDirectory();
        // Not TimeOps' (no labels), another workspace's, and another image name: never candidates.
        api.Hosts.AddImage(hostId, new FakeBuildHosts.FakeImage("shop/web:by-hand", DateTime.UnixEpoch, new Dictionary<string, string>()));
        api.Hosts.AddImage(hostId, new FakeBuildHosts.FakeImage("shop/web:elsewhere", DateTime.UnixEpoch, new Dictionary<string, string>
        {
            [BuildLabels.Build] = Guid.NewGuid().ToString(), [BuildLabels.Workspace] = Guid.NewGuid().ToString(),
        }));
        await BuildToEndAsync(ws, PathBuild(hostId, dir, imageName: "shop/api") with { ImageTag = "1" });
        var first = await BuildToEndAsync(ws, PathBuild(hostId, dir, imageName: "shop/web") with { ImageTag = "1" });
        // A person tagged the first build ":prod" (same labels: they belong to the image): never removed.
        api.Hosts.AddImage(hostId, new FakeBuildHosts.FakeImage("shop/web:prod", DateTime.UnixEpoch, api.Hosts.Labels[hostId]));
        BuildRunDetailResponse last = first;
        foreach (var tag in new[] { "2", "3", "4", "5" })
            last = await BuildToEndAsync(ws, PathBuild(hostId, dir, imageName: "shop/web") with { ImageTag = tag });

        Assert.Equal(RunStatus.Succeeded, last.Run.Status);
        Assert.Equal(BuildRunSteps.CleanUpImages, last.Steps[^1].Name);
        Assert.Equal(["shop/web:by-hand", "shop/web:elsewhere", "shop/api:1", "shop/web:prod", "shop/web:3", "shop/web:4", "shop/web:5"],
            api.Hosts.ImageReferences(hostId));
        var logs = await LogsAsync(ws, last.Run.Id);
        Assert.Contains(logs, l => l.Text == "Removed shop/web:2");
    }

    [Fact]
    public async Task Build_ImageInUse_IsKept_AndTheBuildSucceeds()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var hostId = api.Hosts.Add("builder-12");
        var dir = NewDirectory();
        foreach (var tag in new[] { "1", "2", "3" })
            await BuildToEndAsync(ws, PathBuild(hostId, dir, imageName: "shop/used") with { ImageTag = tag });
        api.Hosts.InUse["shop/used:1"] = true;

        var done = await BuildToEndAsync(ws, PathBuild(hostId, dir, imageName: "shop/used") with { ImageTag = "4" });

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Contains("shop/used:1", api.Hosts.ImageReferences(hostId));
        Assert.Contains("\nKept shop/used:1: ", "\n" + string.Join("\n", (await LogsAsync(ws, done.Run.Id)).Select(l => l.Text)), StringComparison.Ordinal);
    }

    [Fact]
    [Trait(TestTraits.Category, TestTraits.Security)]
    public async Task OtherWorkspace_CannotReadCancelOrRebuildABuild()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var other = await TestWorkspace.CreateAsync(api);
        var done = await BuildToEndAsync(ws, PathBuild(api.Hosts.Add("builder-10"), NewDirectory()));

        await ApiAssert.Error(await other.Client.GetAsync(BuildUrl(other, done.Run.Id), Ct), HttpStatusCode.NotFound, BuildErrors.Codes.NotFound);
        await ApiAssert.Error(await other.Client.GetAsync($"{BuildUrl(other, done.Run.Id)}/logs", Ct), HttpStatusCode.NotFound,
            BuildErrors.Codes.NotFound);
        await ApiAssert.Error(await other.Client.PostAsync($"{BuildUrl(other, done.Run.Id)}/cancel", null, Ct), HttpStatusCode.NotFound,
            BuildErrors.Codes.NotFound);
        await ApiAssert.Error(await other.Client.PostAsync($"{BuildUrl(other, done.Run.Id)}/rebuild", null, Ct), HttpStatusCode.NotFound,
            BuildErrors.Codes.NotFound);
        var list = await ApiAssert.Success<PagedResponse<BuildRunResponse>>(await other.Client.GetAsync(BuildsUrl(other), Ct));
        Assert.Empty(list.Items);
    }

    [Fact]
    public async Task Hub_Subscribe_ReceivesLinesOnce_AndFinalStatus()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var hostId = api.Hosts.Add("builder-9", FakeBuildHosts.Behavior.Hang);
        var started = await ApiAssert.Success<BuildRunResponse>(await PostAsync(ws, PathBuild(hostId, NewDirectory())));
        await api.Hosts.Building.Task.WaitAsync(WaitLimit, Ct);

        var cookie = await api.GetAuthCookieAsync();
        await using var hub = new HubConnectionBuilder()
            .WithUrl(new Uri(api.Server.BaseAddress, BuildsHub.Route.TrimStart('/')), options =>
            {
                options.HttpMessageHandlerFactory = _ => api.Server.CreateHandler();
                options.Transports = HttpTransportType.LongPolling;
                options.Headers["Cookie"] = cookie;
            })
            .AddJsonProtocol(o => o.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower)))
            .Build();
        var lines = new ConcurrentDictionary<long, RunLogLine>();
        var finished = new TaskCompletionSource<BuildRunResponse>();
        hub.On<Guid, RunLogLine>(BuildsHub.Events.Log, (_, line) => lines.TryAdd(line.Seq, line));
        hub.On<Guid, BuildRunResponse>(BuildsHub.Events.Status, (_, run) =>
        {
            if (run.Status is not (RunStatus.Queued or RunStatus.Running)) finished.TrySetResult(run);
        });
        await hub.StartAsync(Ct);
        // As the page does: stored lines over REST first, then subscribe from the last one held.
        foreach (var line in await LogsAsync(ws, started.Id)) lines.TryAdd(line.Seq, line);
        var held = lines.IsEmpty ? 0 : lines.Keys.Max();
        var buffered = await hub.InvokeAsync<List<RunLogLine>>("Subscribe", ws.Id, started.Id, held, Ct);
        foreach (var line in buffered) lines.TryAdd(line.Seq, line);

        await ws.Client.PostAsync($"{BuildUrl(ws, started.Id)}/cancel", null, Ct);
        var final = await finished.Task.WaitAsync(WaitLimit, Ct);

        Assert.Equal(RunStatus.Cancelled, final.Status);
        var stored = await LogsAsync(ws, started.Id);
        Assert.Equal(stored.Select(l => l.Seq), lines.Keys.Order());
        await Assert.ThrowsAsync<HubException>(() => hub.InvokeAsync<List<RunLogLine>>("Subscribe", ws.Id, Guid.NewGuid(), 0L, Ct));
        var other = await TestWorkspace.CreateAsync(api);
        await Assert.ThrowsAsync<HubException>(() => hub.InvokeAsync<List<RunLogLine>>("Subscribe", other.Id, started.Id, 0L, Ct));
    }
}
