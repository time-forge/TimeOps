using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using TimeOps.Api.Endpoints;
using TimeOps.Application.Common;
using TimeOps.Application.Features.Apps;
using TimeOps.Application.Features.SourceRepositories;
using TimeOps.Contracts.Apps;
using TimeOps.Contracts.SourceRepositories;
using TimeOps.IntegrationTests.FeatureTests.ClusterTest;
using TimeOps.IntegrationTests.FeatureTests.CredentialTest;
using TimeOps.IntegrationTests.Infrastructure;
using TimeOps.Kubernetes.Rendering;
using Xunit;
using AppRunMode = TimeOps.Contracts.Apps.AppRunMode;
using AppSourceType = TimeOps.Contracts.Apps.AppSourceType;
using RunStatus = TimeOps.Contracts.Runs.RunStatus;

namespace TimeOps.IntegrationTests.FeatureTests.AppTest;

/// <summary>Applications whose source is a connected Git repository (a local fixture over file://).</summary>
public sealed class GitAppRunTests(ClusterApiFactory api) : IClassFixture<ClusterApiFactory>, IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _fixtures = Directory.CreateTempSubdirectory("timeops-git-apps").FullName;

    public void Dispose() => Directory.Delete(_fixtures, recursive: true);

    private sealed record Fixture(string Dir, string Url)
    {
        public string Git(params string[] args)
        {
            var start = new ProcessStartInfo("git") { WorkingDirectory = Dir, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (var a in args) start.ArgumentList.Add(a);
            using var process = Process.Start(start)!;
            var output = process.StandardOutput.ReadToEnd();
            process.WaitForExit();
            return output.Trim();
        }

        public string Commit(IReadOnlyDictionary<string, string> files, string message)
        {
            foreach (var (path, content) in files)
            {
                var full = Path.Combine(Dir, path);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, content);
            }
            Git("add", "-A");
            Git("-c", "user.name=t", "-c", "user.email=t@example.com", "-c", "commit.gpgsign=false", "commit", "-q", "-m", message);
            return Git("rev-parse", "HEAD");
        }
    }

    private Fixture NewRepository(out string sha)
    {
        var dir = Directory.CreateDirectory(Path.Combine(_fixtures, Guid.NewGuid().ToString("N"))).FullName;
        var fixture = new Fixture(dir, new Uri(dir).AbsoluteUri);
        fixture.Git("init", "-q", "-b", "main");
        sha = fixture.Commit(new Dictionary<string, string>
        {
            ["apps/web/Chart.yaml"] = "apiVersion: v2\nname: web\nversion: 0.1.0",
            ["apps/web/values-prod.yaml"] = "replicaCount: 3",
            ["apps/raw/config.yaml"] = "apiVersion: v1\nkind: ConfigMap\nmetadata: { name: from-git }\ndata: { a: \"1\" }",
        }, "Add the chart");
        return fixture;
    }

    private async Task<(TestWorkspace Ws, Guid ClusterId, Guid RepositoryId, Fixture Repo, string Sha)> SeedAsync()
    {
        var ws = await TestWorkspace.CreateAsync(api);
        var cluster = await ClusterRequests.CreateAsync(ws);
        var repo = NewRepository(out var sha);
        var repository = await ApiAssert.Success<SourceRepositoryResponse>(await ws.Client.PostAsJsonAsync(
            ws.Url(SourceRepositoryEndpoints.Group), new CreateSourceRepositoryRequest("gitops", repo.Url, null, null),
            TestJson.Options, Ct));
        return (ws, cluster.Id, repository.Id, repo, sha);
    }

    private static CreateAppRequest GitApp(Guid clusterId, Guid repositoryId, string path, string? revision = "main",
        IReadOnlyList<string>? valueFiles = null, string name = "web") =>
        new(clusterId, name, "ns-" + Guid.NewGuid().ToString("N")[..8], AppSourceType.Git, null, null, null, "image: { tag: \"1\" }", null,
            false, false, null, Git: new AppGitSourceRequest(repositoryId, path, revision, valueFiles));

    private string WorkRoot => Path.Combine(api.SourcesCacheDirectory, "work");

    [Fact]
    public async Task Plan_HelmChartFromGit_FetchesRecordsCommitAndRendersLocalChart()
    {
        var s = await SeedAsync();
        var app = await AppTests.CreateAsync(s.Ws, GitApp(s.ClusterId, s.RepositoryId, "apps/web", valueFiles: ["values-prod.yaml"]));

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Plan);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.Contains(done.Steps, step => step.Name == AppRunSteps.FetchSource);
        Assert.Equal((s.Sha, "refs/heads/main", "Add the chart"), (done.Run.CommitSha, done.Run.CommitRef, done.Run.CommitSubject));
        var request = api.Renderer.Requests.Last(r => r.Namespace == app.Namespace);
        Assert.Equal(ChartSourceType.LocalChart, request.Source);
        Assert.EndsWith(Path.Combine("apps", "web"), request.Chart, StringComparison.Ordinal);
        Assert.EndsWith("values-prod.yaml", Assert.Single(request.ValueFiles!), StringComparison.Ordinal);
        Assert.Equal("image: { tag: \"1\" }", request.ValuesYaml);
        // The snapshot is gone once the run ended.
        Assert.False(Directory.Exists(WorkRoot) && Directory.EnumerateDirectories(WorkRoot).Any(d => d.Contains(done.Run.Id.ToString("N"))));
    }

    [Fact]
    public async Task Plan_YamlDirectoryFromGit_RendersTheFiles()
    {
        var s = await SeedAsync();
        var app = await AppTests.CreateAsync(s.Ws, GitApp(s.ClusterId, s.RepositoryId, "apps/raw", name: "raw"));

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Plan);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        var request = api.Renderer.Requests.Last(r => r.Namespace == app.Namespace);
        Assert.Equal(ChartSourceType.Yaml, request.Source);
        Assert.Contains("name: from-git", request.Yaml, StringComparison.Ordinal);
        Assert.Contains(done.Objects, o => o.Name == "from-git");
    }

    [Fact]
    public async Task RunAgain_AfterTheBranchMoved_DeploysTheRecordedCommit()
    {
        var s = await SeedAsync();
        var app = await AppTests.CreateAsync(s.Ws, GitApp(s.ClusterId, s.RepositoryId, "apps/web"));
        var first = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Plan);
        var newer = s.Repo.Commit(new Dictionary<string, string> { ["apps/web/values-prod.yaml"] = "replicaCount: 5" }, "Scale up");

        var again = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Plan, first.Run.Id);
        var latest = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Plan);

        Assert.Equal(s.Sha, again.Run.CommitSha);
        Assert.Equal(s.Sha, again.Run.SourceRevision);
        Assert.Equal(newer, latest.Run.CommitSha);
    }

    private static async Task<AppResponse> AppAsync(TestWorkspace ws, Guid appId) =>
        await ApiAssert.Success<AppResponse>(await ws.Client.GetAsync(ws.Url($"{AppEndpoints.Group}/{appId}"), Ct));

    /// <summary>Plan, then apply what the plan showed (the UI's flow): the apply pins the planned commit.</summary>
    private static async Task<AppRunDetailResponse> PlanAndApplyAsync(TestWorkspace ws, Guid appId)
    {
        var plan = await AppRunTests.RunAsync(ws, appId, AppRunMode.Plan);
        var apply = await AppRunTests.RunAsync(ws, appId, AppRunMode.Apply, plan.Run.Id);
        Assert.Equal(RunStatus.Succeeded, apply.Run.Status);
        return apply;
    }

    [Theory]
    [InlineData("main")]
    [InlineData(null)]
    public async Task ApplyFromPlan_BranchOrDefaultRevision_SourceUnchanged(string? revision)
    {
        var s = await SeedAsync();
        var app = await AppTests.CreateAsync(s.Ws, GitApp(s.ClusterId, s.RepositoryId, "apps/web", revision));

        var apply = await PlanAndApplyAsync(s.Ws, app.Id);

        Assert.Equal(s.Sha, apply.Run.SourceRevision); // pinned to the planned commit
        Assert.False((await AppAsync(s.Ws, app.Id)).SourceChanged);
    }

    [Fact]
    public async Task RunAgain_CurrentApply_SourceUnchanged()
    {
        var s = await SeedAsync();
        var app = await AppTests.CreateAsync(s.Ws, GitApp(s.ClusterId, s.RepositoryId, "apps/web"));
        var apply = await PlanAndApplyAsync(s.Ws, app.Id);

        // What a secret's "save and apply" does: run the last successful apply again.
        var again = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply, apply.Run.Id);

        Assert.Equal(RunStatus.Succeeded, again.Run.Status);
        Assert.False((await AppAsync(s.Ws, app.Id)).SourceChanged);
    }

    [Fact]
    public async Task Rollback_ToAnOlderApply_SourceChangedUntilTheSourceIsAppliedAgain()
    {
        var s = await SeedAsync();
        var app = await AppTests.CreateAsync(s.Ws, GitApp(s.ClusterId, s.RepositoryId, "apps/web"));
        var older = await PlanAndApplyAsync(s.Ws, app.Id);
        var newer = s.Repo.Commit(new Dictionary<string, string> { ["apps/web/values-prod.yaml"] = "replicaCount: 5" }, "Scale up");
        Assert.Equal(newer, (await PlanAndApplyAsync(s.Ws, app.Id)).Run.CommitSha);

        var rollback = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply, older.Run.Id);

        Assert.Equal(s.Sha, rollback.Run.CommitSha);
        Assert.True((await AppAsync(s.Ws, app.Id)).SourceChanged);

        Assert.Equal(RunStatus.Succeeded, (await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Apply)).Run.Status);
        Assert.False((await AppAsync(s.Ws, app.Id)).SourceChanged);
    }

    [Fact]
    public async Task EditRevision_AfterApply_SourceChanged()
    {
        var s = await SeedAsync();
        var app = await AppTests.CreateAsync(s.Ws, GitApp(s.ClusterId, s.RepositoryId, "apps/web"));
        await PlanAndApplyAsync(s.Ws, app.Id);
        var update = new UpdateAppRequest(AppSourceType.Git, null, null, null, "image: { tag: \"1\" }", null, false, false, null,
            Git: new AppGitSourceRequest(s.RepositoryId, "apps/web", "release", null));

        await ApiAssert.Success<AppResponse>(await s.Ws.Client.PutAsJsonAsync(s.Ws.Url($"{AppEndpoints.Group}/{app.Id}"), update,
            TestJson.Options, Ct));

        Assert.True((await AppAsync(s.Ws, app.Id)).SourceChanged);
    }

    [Fact]
    public async Task Plan_MissingPath_FailsWithClearMessage()
    {
        var s = await SeedAsync();
        var app = await AppTests.CreateAsync(s.Ws, GitApp(s.ClusterId, s.RepositoryId, "apps/nope"));

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Plan);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains("apps/nope", done.Run.ErrorMessage, StringComparison.Ordinal);
        Assert.False(api.Kube.Writes.Any(w => w.PathAndQuery.Contains($"/namespaces/{app.Namespace}", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Plan_UnknownBranch_FailsWithClearMessage()
    {
        var s = await SeedAsync();
        var app = await AppTests.CreateAsync(s.Ws, GitApp(s.ClusterId, s.RepositoryId, "apps/web", revision: "release-9"));

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Plan);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains("release-9", done.Run.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Plan_RepositoryCredentialUnreadable_FailsWithClearMessage()
    {
        var s = await SeedAsync();
        var credential = await CredentialRequests.CreateAsync(s.Ws, CredentialRequests.TokenRequest("git-token"));
        var repository = await ApiAssert.Success<SourceRepositoryResponse>(await s.Ws.Client.PostAsJsonAsync(
            s.Ws.Url(SourceRepositoryEndpoints.Group),
            new CreateSourceRepositoryRequest("private", s.Repo.Url + "-private", null, credential.Id), TestJson.Options, Ct));
        using (var scope = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions.CreateScope(api.Services))
        {
            var db = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
                .GetRequiredService<TimeOps.Infra.Contexts.AppDbContext>(scope.ServiceProvider);
            var row = await db.Set<TimeOps.Domains.Entities.Credential>().FindAsync([credential.Id], Ct);
            // As if the key ring changed: the stored ciphertext no longer decrypts.
            db.Entry(row!).Property(nameof(TimeOps.Domains.Entities.Credential.SecretCiphertext)).CurrentValue = "dp1:not-a-ciphertext";
            await db.SaveChangesAsync(Ct);
        }
        var app = await AppTests.CreateAsync(s.Ws, GitApp(s.ClusterId, repository.Id, "apps/web"));

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Plan);

        Assert.Equal(RunStatus.Failed, done.Run.Status);
        Assert.Contains("credential", done.Run.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("unexpectedly", done.Run.ErrorMessage, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Plan_HelmRepoApplication_HasNoFetchSourceStep()
    {
        var s = await SeedAsync();
        var app = await AppTests.CreateAsync(s.Ws, AppTests.Chart(s.ClusterId, "helm", "ns-" + Guid.NewGuid().ToString("N")[..8]));

        var done = await AppRunTests.RunAsync(s.Ws, app.Id, AppRunMode.Plan);

        Assert.Equal(RunStatus.Succeeded, done.Run.Status);
        Assert.DoesNotContain(done.Steps, step => step.Name == AppRunSteps.FetchSource);
        Assert.Null(done.Run.CommitSha);
    }

    [Fact]
    public async Task Create_GitApp_ReturnsSource()
    {
        var s = await SeedAsync();

        var app = await AppTests.CreateAsync(s.Ws, GitApp(s.ClusterId, s.RepositoryId, "apps/web/", revision: null, valueFiles: ["values-prod.yaml"]));

        Assert.Equal(AppSourceType.Git, app.SourceType);
        var git = app.Git!;
        Assert.Equal((s.RepositoryId, "gitops", s.Repo.Url, "apps/web", "HEAD"), (git.RepositoryId, git.RepositoryName, git.RepositoryUrl, git.Path,
            git.Revision));
        Assert.Equal(["values-prod.yaml"], git.ValueFiles);
    }

    [Fact]
    public async Task Create_UnknownRepository_ReturnsBadRequest()
    {
        var s = await SeedAsync();
        await ApiAssert.Error(await AppTests.PostAsync(s.Ws, GitApp(s.ClusterId, Guid.NewGuid(), "apps/web")), HttpStatusCode.BadRequest,
            AppErrors.Codes.SourceRepositoryUnknown);
    }

    [Theory]
    [InlineData("../apps", null, null)]
    [InlineData("apps/web", "-x", null)]
    [InlineData("apps/web", "main", "../values.yaml")]
    public async Task Create_InvalidGitSource_ReturnsValidationFailed(string path, string? revision, string? valueFile)
    {
        var s = await SeedAsync();
        await ApiAssert.Error(await AppTests.PostAsync(s.Ws, GitApp(s.ClusterId, s.RepositoryId, path, revision,
                valueFile is null ? null : [valueFile])),
            HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task Create_GitFieldsWithHelmSource_ReturnsValidationFailed()
    {
        var s = await SeedAsync();
        var request = AppTests.Chart(s.ClusterId) with { Git = new AppGitSourceRequest(s.RepositoryId, "apps/web", "main", null) };
        await ApiAssert.Error(await AppTests.PostAsync(s.Ws, request), HttpStatusCode.BadRequest, CommonErrors.Codes.ValidationFailed);
    }

    [Fact]
    public async Task DeleteRepository_UsedByAnApplication_ReturnsConflict()
    {
        var s = await SeedAsync();
        await AppTests.CreateAsync(s.Ws, GitApp(s.ClusterId, s.RepositoryId, "apps/web"));

        var error = await ApiAssert.Error(await s.Ws.Client.DeleteAsync(s.Ws.Url($"{SourceRepositoryEndpoints.Group}/{s.RepositoryId}"), Ct),
            HttpStatusCode.Conflict, SourceRepositoryErrors.Codes.InUse);
        Assert.Contains("web", error.Message, StringComparison.Ordinal);
    }
}
